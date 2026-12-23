using Microsoft.Extensions.Options;

namespace RoomToRentRadar.Adapters.Outbound.Payments;

/// <summary>
/// Enforces fail-fast Sandbox-only configuration invariants at application startup so Production
/// payment endpoints or live environments can never be invoked accidentally in US21 / T21.1.
/// </summary>
public sealed class DepositPaymentOptionsValidator : IValidateOptions<DepositPaymentOptions>
{
    public static readonly IReadOnlySet<string> AllowedMoMoSandboxHosts =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "test-payment.momo.vn"
        };

    public ValidateOptionsResult Validate(string? name, DepositPaymentOptions options)
    {
        if (options is null)
        {
            return ValidateOptionsResult.Fail("DepositPayment configuration section is required.");
        }

        var errors = new List<string>();

        if (!string.Equals(options.Environment?.Trim(), DepositPaymentOptions.SandboxEnvironment, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("DepositPayment:Environment must be strictly 'Sandbox'. Live/Production environments are prohibited.");
        }

        if (!string.Equals(options.Provider?.Trim(), DepositPaymentOptions.MoMoProvider, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"DepositPayment:Provider '{options.Provider}' is not supported. Only '{DepositPaymentOptions.MoMoProvider}' is enabled.");
        }

        ValidateSandboxEndpoint(options.CreatePaymentUrl, "DepositPayment:CreatePaymentUrl", errors);
        ValidateSandboxEndpoint(options.QueryTransactionUrl, "DepositPayment:QueryTransactionUrl", errors);

        if (options.MinAmountVnd < 1_000m || decimal.Truncate(options.MinAmountVnd) != options.MinAmountVnd)
        {
            errors.Add("DepositPayment:MinAmountVnd must be a whole VND amount of at least 1,000.");
        }

        if (options.MaxAmountVnd < options.MinAmountVnd || decimal.Truncate(options.MaxAmountVnd) != options.MaxAmountVnd)
        {
            errors.Add("DepositPayment:MaxAmountVnd must be a whole VND amount greater than or equal to MinAmountVnd.");
        }

        if (options.TransactionTtlMinutes is < 1 or > 120)
        {
            errors.Add("DepositPayment:TransactionTtlMinutes must be between 1 and 120.");
        }

        if (options.GatewayTimeoutSeconds is < 1 or > 60)
        {
            errors.Add("DepositPayment:GatewayTimeoutSeconds must be between 1 and 60.");
        }

        if (options.ReconciliationIntervalSeconds is < 5 or > 3600)
        {
            errors.Add("DepositPayment:ReconciliationIntervalSeconds must be between 5 and 3600.");
        }

        if (options.ReconciliationBatchSize is < 1 or > 200)
        {
            errors.Add("DepositPayment:ReconciliationBatchSize must be between 1 and 200.");
        }

        if (options.CancelledReconciliationWindowHours is < 1 or > 168)
        {
            errors.Add("DepositPayment:CancelledReconciliationWindowHours must be between 1 and 168.");
        }

        if (options.Enabled && options.Mode != "Demo")
        {
            if (string.IsNullOrWhiteSpace(options.PartnerCode))
            {
                errors.Add("DepositPayment:PartnerCode is required when DepositPayment:Enabled is true.");
            }

            if (string.IsNullOrWhiteSpace(options.AccessKey))
            {
                errors.Add("DepositPayment:AccessKey is required when DepositPayment:Enabled is true.");
            }

            if (string.IsNullOrWhiteSpace(options.SecretKey))
            {
                errors.Add("DepositPayment:SecretKey is required when DepositPayment:Enabled is true.");
            }

            ValidateCallbackUrl(options.RedirectUrl, "DepositPayment:RedirectUrl", errors);
            ValidateCallbackUrl(options.IpnUrl, "DepositPayment:IpnUrl", errors);
        }

        return errors.Count > 0
            ? ValidateOptionsResult.Fail(errors)
            : ValidateOptionsResult.Success;
    }

    public static bool IsAllowedSandboxEndpoint(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
               AllowedMoMoSandboxHosts.Contains(uri.Host);
    }

    private static void ValidateSandboxEndpoint(string? url, string settingName, List<string> errors)
    {
        if (!IsAllowedSandboxEndpoint(url))
        {
            errors.Add(
                $"{settingName} must be an absolute HTTPS URL targeting an approved MoMo Sandbox host ({string.Join(", ", AllowedMoMoSandboxHosts)}). Production hosts are strictly blocked.");
        }
    }

    private static void ValidateCallbackUrl(string? url, string settingName, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            errors.Add($"{settingName} must be a valid absolute URL.");
            return;
        }

        var isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var isLocalHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                          (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase));
        if (!isHttps && !isLocalHttp)
        {
            errors.Add($"{settingName} must use HTTPS (or loopback HTTP for local development only).");
        }
    }
}
