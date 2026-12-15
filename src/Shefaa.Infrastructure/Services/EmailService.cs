using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shefaa.Application.Interfaces;

namespace Shefaa.Infrastructure.Services;

public class SmtpSettings
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromAddress { get; set; } = "no-reply@shefaa.local";
    public string FromName { get; set; } = "Shefaa Clinic";
    public bool Enabled { get; set; } = false; // disabled by default in dev; set to true with real SMTP credentials
}

public class EmailService : IEmailService
{
    private readonly SmtpSettings _settings;
    private readonly ILogger<EmailService> _logger;

    public EmailService(IOptions<SmtpSettings> settings, ILogger<EmailService> logger)
    {
        _settings = settings.Value;
        _logger = logger;
    }

    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        if (!_settings.Enabled)
        {
            // Dev mode: log metadata only (never log HTML body containing sensitive reset tokens).
            _logger.LogInformation("[Email DISABLED] To: {To} Subject: {Subject}", to, subject);
            return;
        }

        using var client = new SmtpClient(_settings.Host, _settings.Port)
        {
            EnableSsl = _settings.UseSsl,
            Credentials = string.IsNullOrEmpty(_settings.Username)
                ? CredentialCache.DefaultNetworkCredentials
                : new NetworkCredential(_settings.Username, _settings.Password)
        };
        using var message = new MailMessage
        {
            From = new MailAddress(_settings.FromAddress, _settings.FromName),
            Subject = subject,
            Body = htmlBody,
            IsBodyHtml = true
        };
        message.To.Add(to);
        await client.SendMailAsync(message, ct);
    }

    public Task SendPasswordResetAsync(string to, string resetLink, CancellationToken ct = default)
    {
        var subject = "Reset your Shefaa password";
        var encodedLink = WebUtility.HtmlEncode(resetLink);
        var body = $@"<p>We received a request to reset your password.</p>
                      <p>Click the link below to set a new password (valid for 1 hour):</p>
                      <p><a href=""{encodedLink}"">Reset password</a></p>
                      <p>If you did not request this, you can safely ignore this email.</p>";
        return SendAsync(to, subject, body, ct);
    }

    public Task SendEmailVerificationAsync(string to, string verificationLink, CancellationToken ct = default)
    {
        var subject = "Verify your Shefaa email address";
        var encodedLink = WebUtility.HtmlEncode(verificationLink);
        var body = $@"<p>Welcome to Shefaa!</p>
                      <p>Please confirm your email address by clicking the link below:</p>
                      <p><a href=""{encodedLink}"">Verify Email Address</a></p>";
        return SendAsync(to, subject, body, ct);
    }

    public Task SendTwoFactorCodeAsync(string to, string code, CancellationToken ct = default)
    {
        var subject = "Your Shefaa verification code";
        var body = $@"<p>Your two-factor authentication (2FA) code is:</p>
                      <h2 style=""letter-spacing:4px;font-family:monospace;"">{WebUtility.HtmlEncode(code)}</h2>
                      <p>This code expires in 10 minutes. Do not share it with anyone.</p>";
        return SendAsync(to, subject, body, ct);
    }

    public Task SendAppointmentConfirmationAsync(string to, string patientName, string doctorName, DateTime scheduledStart, string clinicName, string confirmationCode, CancellationToken ct = default)
    {
        var subject = $"Appointment confirmation #{confirmationCode}";
        var body = $@"<p>Dear {WebUtility.HtmlEncode(patientName)},</p>
                      <p>Your appointment is confirmed:</p>
                      <ul>
                        <li><b>Doctor:</b> Dr. {WebUtility.HtmlEncode(doctorName)}</li>
                        <li><b>Clinic:</b> {WebUtility.HtmlEncode(clinicName)}</li>
                        <li><b>When:</b> {scheduledStart:dddd, dd MMM yyyy HH:mm}</li>
                        <li><b>Confirmation code:</b> {WebUtility.HtmlEncode(confirmationCode)}</li>
                      </ul>
                      <p>Please arrive 10 minutes early.</p>";
        return SendAsync(to, subject, body, ct);
    }

    public Task SendAppointmentReminderAsync(string to, string patientName, string doctorName, DateTime scheduledStart, string clinicName, int hoursBefore, CancellationToken ct = default)
    {
        var subject = $"Reminder: Appointment in {hoursBefore} hour(s)";
        var body = $@"<p>Dear {WebUtility.HtmlEncode(patientName)},</p>
                      <p>This is a friendly reminder of your upcoming appointment in approximately <b>{hoursBefore} hour(s)</b>:</p>
                      <ul>
                        <li><b>Doctor:</b> Dr. {WebUtility.HtmlEncode(doctorName)}</li>
                        <li><b>Clinic:</b> {WebUtility.HtmlEncode(clinicName)}</li>
                        <li><b>When:</b> {scheduledStart:dddd, dd MMM yyyy HH:mm} UTC</li>
                      </ul>";
        return SendAsync(to, subject, body, ct);
    }
}