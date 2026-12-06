using Microsoft.Extensions.Configuration;

namespace RoomToRentRadar.Infrastructure.Payments;

public sealed class SePayOptions
{
    public const string SectionName = "Payments:SePay";

    public const string SandboxEnvironment = "sandbox";
    public const string ProductionEnvironment = "production";

    public const string SandboxCheckoutUrl = "https://pay-sandbox.sepay.vn/v1/checkout/init";
    public const string ProductionCheckoutUrl = "https://pay.sepay.vn/v1/checkout/init";

    public const string SandboxApiBaseUrl = "https://pgapi-sandbox.sepay.vn";
    public const string ProductionApiBaseUrl = "https://pgapi.sepay.vn";

    private const string DefaultAppReturnUrl = "roomtoradar://payment/return";

    private static readonly IReadOnlySet<string> AllowedPaymentMethods =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "BANK_TRANSFER",
            "CARD",
            "NAPAS_BANK_TRANSFER"
        };

    public string Environment { get; init; } = SandboxEnvironment;

    public string MerchantId { get; init; } = string.Empty;

    public string SecretKey { get; init; } = string.Empty;

    public string IpnSecretKey { get; init; } = string.Empty;

    public string PaymentMethod { get; init; } = string.Empty;

    public string ReturnBaseUrl { get; init; } = string.Empty;

    public string AppReturnUrl { get; init; } = DefaultAppReturnUrl;

    public bool IsProduction =>
        string.Equals(Environment, ProductionEnvironment, StringComparison.OrdinalIgnoreCase);

    public string CheckoutUrl => IsProduction ? ProductionCheckoutUrl : SandboxCheckoutUrl;

    public string ApiBaseUrl => IsProduction ? ProductionApiBaseUrl : SandboxApiBaseUrl;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(MerchantId)
        && !string.IsNullOrWhiteSpace(SecretKey)
        && !string.IsNullOrWhiteSpace(ReturnBaseUrl);

    public bool IsIpnConfigured => !string.IsNullOrWhiteSpace(IpnSecretKey);

    /// <summary>
    /// Reads <c>Payments:SePay</c> settings. Outside development missing merchant
    /// credentials fail fast; development keeps them empty and checkout reports
    /// the provider as unavailable.
    /// </summary>
    public static SePayOptions Resolve(IConfiguration configuration, bool isDevelopment)
    {
        var rawEnvironment = configuration[$"{SectionName}:Environment"]?.Trim();
        var environment = string.IsNullOrWhiteSpace(rawEnvironment)
            ? SandboxEnvironment
            : rawEnvironment.ToLowerInvariant();
        if (environment is not (SandboxEnvironment or ProductionEnvironment))
        {
            throw new InvalidOperationException(
                $"{SectionName}:Environment must be '{SandboxEnvironment}' or '{ProductionEnvironment}'.");
        }

        var merchantId = configuration[$"{SectionName}:MerchantId"]?.Trim() ?? string.Empty;
        var secretKey = configuration[$"{SectionName}:SecretKey"]?.Trim() ?? string.Empty;
        var ipnSecretKey = configuration[$"{SectionName}:IpnSecretKey"]?.Trim() ?? string.Empty;
        var rawPaymentMethod = configuration[$"{SectionName}:PaymentMethod"]?.Trim() ?? string.Empty;
        var paymentMethod = string.IsNullOrWhiteSpace(rawPaymentMethod)
            ? string.Empty
            : rawPaymentMethod.ToUpperInvariant();
        if (paymentMethod.Length > 0 && !AllowedPaymentMethods.Contains(paymentMethod))
        {
            throw new InvalidOperationException(
                $"{SectionName}:PaymentMethod must be empty or one of: BANK_TRANSFER, CARD, NAPAS_BANK_TRANSFER.");
        }

        var returnBaseUrl = (configuration[$"{SectionName}:ReturnBaseUrl"]?.Trim() ?? string.Empty).TrimEnd('/');
        var appReturnUrl = configuration[$"{SectionName}:AppReturnUrl"]?.Trim();

        var options = new SePayOptions
        {
            Environment = environment,
            MerchantId = merchantId,
            SecretKey = secretKey,
            IpnSecretKey = ipnSecretKey,
            PaymentMethod = paymentMethod,
            ReturnBaseUrl = returnBaseUrl,
            AppReturnUrl = string.IsNullOrWhiteSpace(appReturnUrl) ? DefaultAppReturnUrl : appReturnUrl
        };

        if (!Uri.TryCreate(options.AppReturnUrl, UriKind.Absolute, out _))
        {
            throw new InvalidOperationException($"{SectionName}:AppReturnUrl must be an absolute URL.");
        }

        if (!options.IsConfigured || (!isDevelopment && !options.IsIpnConfigured))
        {
            if (!isDevelopment)
            {
                throw new InvalidOperationException(
                    $"{SectionName}:MerchantId, {SectionName}:SecretKey, {SectionName}:IpnSecretKey and {SectionName}:ReturnBaseUrl are required. "
                    + $"Configure them with 'dotnet user-secrets set \"{SectionName}:MerchantId\" \"<merchant>\" "
                    + "--project backend/RoomToRentRadar.Api' (and SecretKey/IpnSecretKey/ReturnBaseUrl) or the "
                    + "Payments__SePay__MerchantId / Payments__SePay__SecretKey / Payments__SePay__IpnSecretKey / Payments__SePay__ReturnBaseUrl "
                    + "environment variables.");
            }

            return options;
        }

        var validReturnScheme = Uri.TryCreate(options.ReturnBaseUrl, UriKind.Absolute, out var returnUri)
            && (returnUri.Scheme == Uri.UriSchemeHttps
                || (isDevelopment && returnUri.Scheme == Uri.UriSchemeHttp));
        if (!validReturnScheme)
        {
            throw new InvalidOperationException(
                isDevelopment
                    ? $"{SectionName}:ReturnBaseUrl must be an absolute HTTP or HTTPS URL."
                    : $"{SectionName}:ReturnBaseUrl must be an absolute HTTPS URL.");
        }

        return options;
    }
}
