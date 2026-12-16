namespace RoomToRentRadar.Services.Deposits;

/// <summary>
/// Validates payment redirect URLs returned by the Backend before launching any external browser,
/// strictly blocking non-HTTPS schemes, arbitrary domains, and Production payment hosts.
/// </summary>
public interface ISandboxPaymentUrlValidator
{
    bool TryValidate(string? rawUrl, out Uri? validatedUri, out string? rejectionReason);
}

public sealed class SandboxPaymentUrlValidator : ISandboxPaymentUrlValidator
{
    public static readonly IReadOnlySet<string> DefaultAllowedSandboxHosts =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "test-payment.momo.vn"
        };

    private readonly IReadOnlySet<string> _allowedHosts;

    public SandboxPaymentUrlValidator(IEnumerable<string>? allowedHosts = null)
    {
        if (allowedHosts is null)
        {
            _allowedHosts = DefaultAllowedSandboxHosts;
            return;
        }

        var normalized = new HashSet<string>(
            allowedHosts.Where(host => !string.IsNullOrWhiteSpace(host)).Select(host => host.Trim()),
            StringComparer.OrdinalIgnoreCase);

        _allowedHosts = normalized.Count > 0 ? normalized : DefaultAllowedSandboxHosts;
    }

    public bool TryValidate(string? rawUrl, out Uri? validatedUri, out string? rejectionReason)
    {
        validatedUri = null;

        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            rejectionReason = "Payment URL is missing.";
            return false;
        }

        var trimmed = rawUrl.Trim();
        if (trimmed.Any(char.IsControl))
        {
            rejectionReason = "Payment URL contains invalid control characters.";
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            rejectionReason = "Payment URL is not a valid absolute URI.";
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            rejectionReason = "Payment URL must use HTTPS.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            rejectionReason = "Payment URL must not contain embedded credentials.";
            return false;
        }

        if (!uri.IsDefaultPort && uri.Port != 443)
        {
            rejectionReason = "Payment URL must target standard HTTPS port 443.";
            return false;
        }

        if (!_allowedHosts.Contains(uri.Host))
        {
            rejectionReason = "Payment URL host is not an approved Sandbox payment provider.";
            return false;
        }

        validatedUri = uri;
        rejectionReason = null;
        return true;
    }
}
