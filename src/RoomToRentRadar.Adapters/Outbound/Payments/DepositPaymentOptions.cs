using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Adapters.Outbound.Payments;

/// <summary>
/// Configuration options for the Sandbox deposit payment gateway and reconciliation subsystem (US21 / T21.1).
/// Secrets (PartnerCode, AccessKey, SecretKey) must be supplied via User Secrets or Environment Variables
/// and must never be hardcoded in source control.
/// </summary>
public sealed class DepositPaymentOptions
{
    public const string SectionName = "DepositPayment";
    public const string MoMoProvider = "MoMo";
    public const string SandboxEnvironment = "Sandbox";
    public const string DefaultMoMoSandboxCreateUrl = "https://test-payment.momo.vn/v2/gateway/api/create";
    public const string DefaultMoMoSandboxQueryUrl = "https://test-payment.momo.vn/v2/gateway/api/query";

    public bool Enabled { get; set; } = false;
    public string Mode { get; set; } = "Gateway";

    public string Provider { get; set; } = MoMoProvider;

    public string Environment { get; set; } = SandboxEnvironment;

    public string ContainerName { get; set; } = "DepositTransactions";

    public string PartnerCode { get; set; } = string.Empty;

    public string AccessKey { get; set; } = string.Empty;

    public string SecretKey { get; set; } = string.Empty;

    public string CreatePaymentUrl { get; set; } = DefaultMoMoSandboxCreateUrl;

    public string QueryTransactionUrl { get; set; } = DefaultMoMoSandboxQueryUrl;

    public string RedirectUrl { get; set; } = "https://localhost/payments/momo/return";

    public string IpnUrl { get; set; } = "https://localhost/api/v1/payments/momo/webhook";

    public string? SandboxBankName { get; set; }

    public string? SandboxBankAccountNumber { get; set; }

    public string? SandboxBankAccountHolder { get; set; }

    public string Language { get; set; } = "en";

    public decimal MinAmountVnd { get; set; } = 1_000m;

    public decimal MaxAmountVnd { get; set; } = 50_000_000m;

    public int TransactionTtlMinutes { get; set; } = 15;

    public int GatewayTimeoutSeconds { get; set; } = 15;

    public bool EnableBackgroundReconciliation { get; set; } = true;

    public int ReconciliationIntervalSeconds { get; set; } = 60;

    public int ReconciliationMinAgeSeconds { get; set; } = 30;

    public int ReconciliationBatchSize { get; set; } = 25;

    public int CancelledReconciliationWindowHours { get; set; } = DepositCancellationReconciliationPolicy.DefaultWindowHours;

    public int CreatePermitLimit { get; set; } = 10;

    public int CreateWindowSeconds { get; set; } = 60;

    public int ReconcilePermitLimit { get; set; } = 10;

    public int ReconcileWindowSeconds { get; set; } = 60;

    public int WebhookPermitLimit { get; set; } = 60;

    public int WebhookWindowSeconds { get; set; } = 60;
}
