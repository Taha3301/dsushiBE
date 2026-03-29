using Microsoft.AspNetCore.Mvc;
using SushiBE.Services;
using System.Threading.Tasks;

namespace SushiBE.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class ContactController : ControllerBase
    {
        private readonly IEmailService _emailService;
        public ContactController(IEmailService emailService)
        {
            _emailService = emailService;
        }
        [HttpPost]
        public async Task<IActionResult> SendContactEmail([FromBody] ContactRequest request)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);
            // Format the email body
            var body = $@"
                <h2>Nouveau message de contact</h2>
                <p><strong>Nom:</strong> {request.FromName}</p>
                <p><strong>Email:</strong> {request.FromEmail}</p>
                <p><strong>Téléphone:</strong> {request.Phone}</p>
                <p><strong>Sujet:</strong> {request.Subject}</p>
                <p><strong>Message:</strong></p>
                <p>{request.Message}</p>
                <p><em>Envoyé le: {System.DateTime.Now}</em></p>
            ";
            // The destination email is hardcoded here for security, 
            // or you can load it from _config["AdminEmail"] if you prefer.
            var destinationEmail = "d.sushiftw@gmail.com";
            await _emailService.SendEmailAsync(destinationEmail, $"[Contact] {request.Subject}", body);
            return Ok(new { message = "Email sent successfully" });
        }
    }
    public class ContactRequest
    {
        public string FromName { get; set; }
        public string FromEmail { get; set; }
        public string Phone { get; set; }
        public string Subject { get; set; }
        public string Message { get; set; }
    }
}
