using System.Diagnostics;
using System.Net;
using System.Net.Mail;
using System.Text;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Mail;

/// <summary>
/// Real SMTP adapter for sending email verification OTPs (BR-AUTH-09, T13.10).
/// Never falls back to a mock; missing configuration or SMTP errors surface as <see cref="EmailDeliveryException"/>.
/// </summary>
public sealed class SmtpEmailSenderAdapter : IEmailSenderPort
{
    private readonly MailSettings _settings;

    public SmtpEmailSenderAdapter(MailSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public async Task SendEmailVerificationOtpAsync(
        string recipientEmail,
        string recipientFullName,
        string otpCode,
        int expiresInMinutes,
        string preferredLanguage,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientEmail);
        ArgumentException.ThrowIfNullOrWhiteSpace(otpCode);

        if (!_settings.IsConfigured)
        {
            Trace.WriteLine(
                $"[MAIL_ERROR] SMTP mail settings are incomplete (Host='{_settings.SmtpHost}', Port={_settings.SmtpPort}, HasUser={!string.IsNullOrWhiteSpace(_settings.Username)}, HasPassword={!string.IsNullOrWhiteSpace(_settings.Password)}, HasFrom={!string.IsNullOrWhiteSpace(_settings.FromAddress)}).");
            throw new EmailDeliveryException("SMTP mail delivery is not configured.");
        }

        var (subject, body) = BuildVerificationMessage(
            recipientFullName,
            otpCode,
            expiresInMinutes,
            preferredLanguage);

        try
        {
            var fromName = string.IsNullOrWhiteSpace(_settings.FromName) ? "RoomToRentRadar" : _settings.FromName.Trim();
            using var message = new MailMessage
            {
                From = new MailAddress(_settings.FromAddress.Trim(), fromName, Encoding.UTF8),
                Subject = subject,
                SubjectEncoding = Encoding.UTF8,
                Body = body,
                BodyEncoding = Encoding.UTF8,
                IsBodyHtml = false
            };
            message.To.Add(new MailAddress(recipientEmail.Trim()));

            var timeoutMs = (_settings.TimeoutSeconds > 0 ? _settings.TimeoutSeconds : MailSettings.DefaultTimeoutSeconds) * 1000;
            using var client = new SmtpClient(_settings.SmtpHost.Trim(), _settings.SmtpPort)
            {
                EnableSsl = _settings.EnableSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                UseDefaultCredentials = false,
                Credentials = new NetworkCredential(_settings.Username.Trim(), _settings.Password),
                Timeout = timeoutMs
            };

            await client.SendMailAsync(message, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is SmtpException or FormatException or InvalidOperationException or TimeoutException)
        {
            Trace.WriteLine($"[MAIL_ERROR] SMTP delivery failed for verification email to {recipientEmail}: {ex.Message}");
            throw new EmailDeliveryException("Failed to send verification email via SMTP.", ex);
        }
    }

    internal static (string Subject, string Body) BuildVerificationMessage(
        string recipientFullName,
        string otpCode,
        int expiresInMinutes,
        string preferredLanguage)
    {
        var displayName = string.IsNullOrWhiteSpace(recipientFullName) ? "bạn" : recipientFullName.Trim();
        var isVietnamese = string.Equals(preferredLanguage?.Trim(), "vi", StringComparison.OrdinalIgnoreCase);

        if (isVietnamese)
        {
            var subject = "RoomToRentRadar — Mã xác thực email của bạn";
            var body =
                $"Xin chào {displayName},\n\n" +
                $"Mã xác thực email (OTP) của bạn là: {otpCode}\n\n" +
                $"Mã có hiệu lực trong {expiresInMinutes} phút. Không chia sẻ mã này với bất kỳ ai.\n" +
                "Nếu bạn không thực hiện yêu cầu đăng ký này, hãy bỏ qua email này.\n\n" +
                "— Đội ngũ RoomToRentRadar";
            return (subject, body);
        }

        var enName = string.IsNullOrWhiteSpace(recipientFullName) ? "there" : recipientFullName.Trim();
        var enSubject = "RoomToRentRadar — Your email verification code";
        var enBody =
            $"Hello {enName},\n\n" +
            $"Your email verification code (OTP) is: {otpCode}\n\n" +
            $"This code expires in {expiresInMinutes} minutes. Do not share it with anyone.\n" +
            "If you did not request this registration, you can safely ignore this email.\n\n" +
            "— RoomToRentRadar Team";
        return (enSubject, enBody);
    }
}
