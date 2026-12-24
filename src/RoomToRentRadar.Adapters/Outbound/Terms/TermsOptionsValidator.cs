using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Application.Options;

namespace RoomToRentRadar.Adapters.Outbound.Terms;

public sealed partial class TermsOptionsValidator : IValidateOptions<TermsOptions>
{
    public const int MaxVersionLength = 32;
    public const int MaxTitleLength = 120;
    public const int MaxSummaryLength = 500;
    public const int MaxContentLength = 20000;

    private readonly bool _allowHttpLocalhost;

    public TermsOptionsValidator(bool allowHttpLocalhost = false)
    {
        _allowHttpLocalhost = allowHttpLocalhost;
    }

    public ValidateOptionsResult Validate(string? name, TermsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = new List<string>();

        ValidateDocumentSection(
            "Terms",
            options.TermsVersion,
            options.TermsEffectiveAtUtc,
            options.TermsTitle,
            options.TermsSummary,
            options.TermsContent,
            options.TermsUrl,
            failures);

        ValidateDocumentSection(
            "Privacy",
            options.PrivacyVersion,
            options.PrivacyEffectiveAtUtc,
            options.PrivacyTitle,
            options.PrivacySummary,
            options.PrivacyContent,
            options.PrivacyUrl,
            failures);

        return failures.Count > 0
            ? ValidateOptionsResult.Fail(failures)
            : ValidateOptionsResult.Success;
    }

    private void ValidateDocumentSection(
        string prefix,
        string version,
        DateTimeOffset effectiveAtUtc,
        string title,
        string summary,
        string content,
        string? url,
        List<string> failures)
    {
        var trimmedVersion = version?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedVersion) ||
            trimmedVersion.Length > MaxVersionLength ||
            trimmedVersion is "." or ".." ||
            trimmedVersion.StartsWith('.') ||
            trimmedVersion.EndsWith('.') ||
            !VersionPattern().IsMatch(trimmedVersion))
        {
            failures.Add($"Terms:{prefix}Version is required, cannot be '.' or '..' or start/end with '.', and must match ^[A-Za-z0-9._-]{{1,{MaxVersionLength}}}$.");
        }

        if (effectiveAtUtc == default || effectiveAtUtc.Offset != TimeSpan.Zero)
        {
            failures.Add($"Terms:{prefix}EffectiveAtUtc must be a valid UTC timestamp (offset +00:00).");
        }

        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > MaxTitleLength)
        {
            failures.Add($"Terms:{prefix}Title is required and must not exceed {MaxTitleLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(summary) || summary.Trim().Length > MaxSummaryLength)
        {
            failures.Add($"Terms:{prefix}Summary is required and must not exceed {MaxSummaryLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(content) || content.Length > MaxContentLength)
        {
            failures.Add($"Terms:{prefix}Content is required and must not exceed {MaxContentLength} characters.");
        }

        if (!string.IsNullOrWhiteSpace(url))
        {
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            {
                failures.Add($"Terms:{prefix}Url must be an absolute URL.");
            }
            else if (uri.Scheme == Uri.UriSchemeHttps)
            {
                // Always allowed.
            }
            else if (_allowHttpLocalhost && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)
            {
                // Allowed only for Development localhost.
            }
            else
            {
                failures.Add($"Terms:{prefix}Url must use HTTPS.");
            }
        }
    }

    [GeneratedRegex("^[A-Za-z0-9._-]+$")]
    private static partial Regex VersionPattern();
}
