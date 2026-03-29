using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SushiBE.Data;
using SushiBE.Models;
using Microsoft.OpenApi.Models;
using Microsoft.Extensions.FileProviders;
using System.IO;
using SushiBE.Services;
using QuestPDF; // required for license
using QuestPDF.Infrastructure; // required for LicenseType
using Npgsql.EntityFrameworkCore.PostgreSQL; // Add this using directive at the top of the file
using System.Linq;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

// Configure QuestPDF license for development / community usage
// If you need a commercial license, set accordingly per QuestPDF documentation.
QuestPDF.Settings.License = LicenseType.Community;

// --- CORS: allow frontend origin(s) from configuration (or fallback to your GitHub Pages site) ---
var configuredOrigins = builder.Configuration["FrontendUrl"]; // e.g. "https://taha3301.github.io" or a semicolon list
if (string.IsNullOrWhiteSpace(configuredOrigins))
{
    configuredOrigins = "https://taha3301.github.io";
}

// Normalize configured frontend origins (accept full URLs like https://host/path or bare origins)
var configuredOriginsRaw = builder.Configuration["FrontendUrl"];
if (string.IsNullOrWhiteSpace(configuredOriginsRaw))
{
    configuredOriginsRaw = "https://taha3301.github.io";
}

var originsList = configuredOriginsRaw
    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(s =>
    {
        try
        {
            var u = new Uri(s);
            return u.GetLeftPart(UriPartial.Authority); // scheme + host(+port)
        }
        catch
        {
            // fallback: return trimmed value (assume it's already an origin)
            return s.Trim().TrimEnd('/');
        }
    })
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToList();

// add localhost in Development
if (builder.Environment.IsDevelopment())
{
    var devOrigin = "http://localhost:5173";
    if (!originsList.Contains(devOrigin, StringComparer.OrdinalIgnoreCase))
        originsList.Add(devOrigin);
}

var origins = originsList.ToArray();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowConfiguredFrontends", policy =>
    {
        policy.WithOrigins(origins)
              .AllowAnyHeader()
              .AllowAnyMethod();
        // If your frontend needs to send credentials (cookies), uncomment the next line
        // and ensure the client uses `fetch(..., { credentials: 'include' })`.
        // policy.AllowCredentials();
    });
});
// ---------------------------------------------------------------------------

// Add services to the container.
builder.Services.AddControllers();

// Add JWT Authentication
var jwtSettings = builder.Configuration.GetSection("Jwt");
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtSettings["Issuer"],
        ValidAudience = jwtSettings["Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings["Key"]))
    };
});

// Ensure you have: using System.Text;      
var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey))
{
    throw new InvalidOperationException("Configuration value 'Jwt:Key' is missing or empty. Set Jwt:Key in configuration or environment.");
}
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));

// Enable EF detailed errors / sensitive data logging in Development so we can see the real exception when reproducing.
builder.Services.AddDbContext<SushiDbContext>(options =>
{
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection"));

    // Only enable sensitive logging / detailed errors in Development
    if (builder.Environment.IsDevelopment())
    {
        options.EnableSensitiveDataLogging();   
        options.EnableDetailedErrors();
    }   
});

// Register password hasher.
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();

        // Register SMTP email implementation (uses SmtpEmailService)
builder.Services.AddScoped<IEmailService, SushiBE.Services.SmtpEmailService>();

// Invoice PDF service
builder.Services.AddScoped<SushiBE.Services.IInvoicePdfService, SushiBE.Services.InvoicePdfService>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "SushiBE API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT Authorization header using the Bearer scheme. Example: \"Bearer {token}\"",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            new string[] {}
        }
    });
});

var app = builder.Build();

// If the app is behind a proxy (Render, Heroku, etc.) forward original scheme so redirects/URL generation work.
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

// Use a single, explicit images folder: <ContentRoot>/wwwroot/Images
var webrootImages = Path.Combine(builder.Environment.ContentRootPath, "wwwroot", "Images");
var imagesPath = webrootImages;
if (!Directory.Exists(imagesPath))
    Directory.CreateDirectory(imagesPath);

// Ensure the invoices folder exists
var invoicesPath = Path.Combine(builder.Environment.ContentRootPath, "invoices");
if (!Directory.Exists(invoicesPath))
    Directory.CreateDirectory(invoicesPath);

// Global exception handler to ensure CORS header is returned on error responses
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var loggerFactory = context.RequestServices.GetService(typeof(Microsoft.Extensions.Logging.ILoggerFactory)) as Microsoft.Extensions.Logging.ILoggerFactory;
        var logger = loggerFactory?.CreateLogger("GlobalExceptionHandler");

        var feature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
        var ex = feature?.Error;
        if (ex != null)
            logger?.LogError(ex, "Unhandled exception");

        var origin = context.Request.Headers["Origin"].ToString();
        if (!string.IsNullOrEmpty(origin) && origins.Contains(origin, System.StringComparer.OrdinalIgnoreCase))
        {
            context.Response.Headers["Access-Control-Allow-Origin"] = origin;
            context.Response.Headers["Vary"] = "Origin";
        }

        context.Response.StatusCode = 500;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync("{\"message\":\"An unexpected server error occurred.\"}");
    });
});

if (app.Environment.IsDevelopment())
{
    // Show full error pages in Development so you get the exception stacktrace in the browser
    app.UseDeveloperExceptionPage();

    app.UseSwagger();
    app.UseSwaggerUI();
}

// Keep HTTPS redirection (Render terminates TLS); forwarded headers above make this safe for redirect detection.
app.UseHttpsRedirection();

// Apply CORS before authentication/authorization and before routing to controllers
app.UseCors("AllowConfiguredFrontends");

app.UseAuthentication();
app.UseAuthorization();

// Serve default static files from wwwroot (if present)
app.UseStaticFiles();

// Serve images folder at /images (maps to wwwroot/Images)  
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(imagesPath),
    RequestPath = "/images"
});

// Also map the capitalized path so legacy frontend requests to /Images work
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(imagesPath),
    RequestPath = "/Images"
});

// Serve invoices folder at /invoices
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(invoicesPath),
    RequestPath = "/invoices"
});

// Root + health endpoints so the service responds at "/" and Render health checks can use "/health"
app.MapGet("/", () => Results.Text("SushiBE API is running. Use /api endpoints.", "text/plain"));
app.MapGet("/health", () => Results.Ok(new { status = "ok", now = DateTime.UtcNow }));

app.MapControllers();
app.Run();