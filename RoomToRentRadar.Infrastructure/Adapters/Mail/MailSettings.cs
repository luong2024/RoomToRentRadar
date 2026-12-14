namespace RoomToRentRadar.Infrastructure.Adapters.Mail;

/// <summary>
/// Real SMTP configuration for transactional emails (BR-AUTH-09, T13.10).
/// Secrets live in appsettings.{Environment}.local.json (git-ignored), user-secrets, or env vars.
/// </summary>
public sealed class MailSettings
{
    public const string SectionName = "Mail";
    public const int DefaultPort = 587;
    public const int DefaultTimeoutSeconds = 15;

    public string SmtpHost { get; set; } = "smtp.gmail.com";
    public int SmtpPort { get; set; } = DefaultPort;
    public bool EnableSsl { get; set; } = true;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "RoomToRentRadar";
    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(SmtpHost)
        && SmtpPort is > 0 and <= 65535
        && !string.IsNullOrWhiteSpace(Username)
        && !string.IsNullOrWhiteSpace(Password)
        && !string.IsNullOrWhiteSpace(FromAddress);
}
