using System.Security.Cryptography;
using System.Text;

namespace RoomToRentRadar.Application.Options;

public sealed class TermsOptions
{
    public const string SectionName = "Terms";

    public string TermsVersion { get; set; } = string.Empty;
    public DateTimeOffset TermsEffectiveAtUtc { get; set; }
    public string TermsTitle { get; set; } = string.Empty;
    public string TermsSummary { get; set; } = string.Empty;
    public string TermsContent { get; set; } = string.Empty;
    public string? TermsUrl { get; set; }

    public string PrivacyVersion { get; set; } = string.Empty;
    public DateTimeOffset PrivacyEffectiveAtUtc { get; set; }
    public string PrivacyTitle { get; set; } = string.Empty;
    public string PrivacySummary { get; set; } = string.Empty;
    public string PrivacyContent { get; set; } = string.Empty;
    public string? PrivacyUrl { get; set; }

    public static string ComputeDocumentHash(string version, string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentNullException.ThrowIfNull(content);

        var normalizedContent = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        var payload = $"{version.Trim().ToLowerInvariant()}\n{normalizedContent}";
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexStringLower(hashBytes);
    }
}
