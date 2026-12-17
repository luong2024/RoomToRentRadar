namespace RoomToRentRadar.Infrastructure.Adapters.Payments;

/// <summary>
/// Configuration for the SePay Payment Gateway provider (ADR-016 §1/§8, BR-PAY-08).
/// Secrets come only from user-secrets or environment variables, never from git or the MAUI client.
/// </summary>
public sealed class PaymentSettings
{
    public const string SectionName = "Payments";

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
