namespace RoomToRentRadar.Infrastructure.Adapters.Payments;

public sealed class PaymentSettings
{
    public const string SectionName = "Payments";

    private const string ApprovedCheckoutHost = "pay-sandbox.sepay.vn";
    private const string ApprovedOrderApiHost = "pgapi-sandbox.sepay.vn";

    public bool UseMockProvider { get; set; }

    public string MerchantId { get; set; } = string.Empty;

    public string CheckoutSecretKey { get; set; } = string.Empty;

    public string IpnSecretKey { get; set; } = string.Empty;

    public string CheckoutInitUrl { get; set; } = string.Empty;

    public string OrderApiBaseUrl { get; set; } = string.Empty;

    public string PublicBaseUrl { get; set; } = string.Empty;

    public int RateLimitPerMinute { get; set; } = 60;

    public int WebhookRateLimitPerMinute { get; set; } = 60;

    public bool IsConfigured => !GetMissingRequiredKeys().Any();

    public void ValidateForEnvironment(bool isDevelopment)
    {
        if (UseMockProvider && !isDevelopment)
        {
            throw new InvalidOperationException(
                "CRITICAL: Mock payment provider is strictly prohibited outside the Development environment.");
        }

        if (RateLimitPerMinute <= 0)
        {
            throw new InvalidOperationException("Payments:RateLimitPerMinute must be positive.");
        }

        if (WebhookRateLimitPerMinute <= 0)
        {
            throw new InvalidOperationException("Payments:WebhookRateLimitPerMinute must be positive.");
        }

        if (!isDevelopment)
        {
            var missingKeys = GetMissingRequiredKeys().ToList();
            if (missingKeys.Count > 0)
            {
                throw new InvalidOperationException(
                    $"CRITICAL: Payment provider configuration is incomplete. Missing required configuration keys: {string.Join(", ", missingKeys)}.");
            }
        }

        if (!UseMockProvider && IsConfigured)
        {
            ValidateApprovedSandboxUrl(CheckoutInitUrl, ApprovedCheckoutHost, "Payments:CheckoutInitUrl");
            ValidateApprovedSandboxUrl(OrderApiBaseUrl, ApprovedOrderApiHost, "Payments:OrderApiBaseUrl");
            ValidatePublicBaseUrl(PublicBaseUrl);
        }
    }

    private static void ValidateApprovedSandboxUrl(string value, string approvedHost, string keyName)
    {
        if (!TryParseAbsoluteHttpsUri(value, out var uri) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !uri.IsDefaultPort ||
            !string.Equals(uri.Host, approvedHost, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"{keyName} must be an absolute HTTPS URL on the approved SePay sandbox host.");
        }
    }

    private static void ValidatePublicBaseUrl(string value)
    {
        if (!TryParseAbsoluteHttpsUri(value, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new InvalidOperationException("Payments:PublicBaseUrl must be an absolute HTTPS URL.");
        }
    }

    private static bool TryParseAbsoluteHttpsUri(string? value, out Uri uri)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var parsed) ||
            !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            uri = null!;
            return false;
        }

        uri = parsed;
        return true;
    }

    private IEnumerable<string> GetMissingRequiredKeys()
    {
        if (string.IsNullOrWhiteSpace(MerchantId))
        {
            yield return "Payments:MerchantId";
        }

        if (string.IsNullOrWhiteSpace(CheckoutSecretKey))
        {
            yield return "Payments:CheckoutSecretKey";
        }

        if (string.IsNullOrWhiteSpace(IpnSecretKey))
        {
            yield return "Payments:IpnSecretKey";
        }

        if (string.IsNullOrWhiteSpace(CheckoutInitUrl))
        {
            yield return "Payments:CheckoutInitUrl";
        }

        if (string.IsNullOrWhiteSpace(OrderApiBaseUrl))
        {
            yield return "Payments:OrderApiBaseUrl";
        }

        if (string.IsNullOrWhiteSpace(PublicBaseUrl))
        {
            yield return "Payments:PublicBaseUrl";
        }
    }
}
