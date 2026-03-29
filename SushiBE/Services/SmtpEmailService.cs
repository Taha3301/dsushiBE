using System;
using System.Net;
using System.Net.Mail;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace SushiBE.Services
{
    public class SmtpEmailService : IEmailService
    {
        private readonly string _host;
        private readonly int _port;
        private readonly string _username;
        private readonly string _password;
        private readonly string _from;
        private readonly ILogger<SmtpEmailService> _logger;

        public SmtpEmailService(IConfiguration config, ILogger<SmtpEmailService> logger)
        {
            _logger = logger;
            _host = config["Smtp:Host"] ?? throw new InvalidOperationException("Smtp:Host not configured");
            if (!int.TryParse(config["Smtp:Port"], out _port))
                _port = 587;
            _username = config["Smtp:Username"] ?? string.Empty;
            _password = config["Smtp:Password"] ?? string.Empty;
            _from = config["Smtp:From"] ?? _username;

            if (string.IsNullOrWhiteSpace(_from))
                throw new InvalidOperationException("Smtp:From or Smtp:Username must be configured");
        }

        public async Task SendEmailAsync(string to, string subject, string body)
        {
            if (string.IsNullOrWhiteSpace(to)) throw new ArgumentException("Recipient 'to' required", nameof(to));
            subject ??= string.Empty;
            body ??= string.Empty;

            try
            {
                using var message = new MailMessage(_from, to, subject, body) { IsBodyHtml = true };
                using var client = new SmtpClient(_host, _port)
                {
                    Credentials = new NetworkCredential(_username, _password),
                    EnableSsl = true,
                };

                await client.SendMailAsync(message);
                _logger.LogInformation("Email sent via SMTP to {To}", to);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error sending email via SMTP to {To}", to);
                throw;
            }
        }
    }
}