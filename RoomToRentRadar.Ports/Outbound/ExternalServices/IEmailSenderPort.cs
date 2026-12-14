namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>
/// Outbound port for sending transactional verification emails (BR-AUTH-09, T13.10).
/// Implemented by real SMTP delivery; never mocked in runtime environments.
/// </summary>
public interface IEmailSenderPort
{
    Task SendEmailVerificationOtpAsync(
        string recipientEmail,
        string recipientFullName,
        string otpCode,
        int expiresInMinutes,
        string preferredLanguage,
        CancellationToken ct = default);
}
