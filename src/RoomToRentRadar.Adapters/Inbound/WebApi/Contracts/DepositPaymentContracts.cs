using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public static class DepositRateLimitingPolicies
{
    public const string CreateDeposit = "DepositCreateRateLimit";
    public const string ReconcileDeposit = "DepositReconcileRateLimit";
    public const string PaymentWebhook = "DepositWebhookRateLimit";
}

/// <summary>
/// Strictly scoped create deposit payload. Never accepts client-supplied studentId,
/// landlordId, amount, currency, provider, environment, or status.
/// </summary>
public sealed record CreateDepositTransactionRequest(string RoomId);

public sealed record SandboxBankDetailsResponse(
    string BankName,
    string AccountNumber,
    string AccountHolder,
    bool IsSimulated = true);

public sealed record DepositPaymentDetailsResponse(
    Guid TransactionId,
    string TransactionCode,
    decimal AmountVnd,
    string Currency,
    string Environment,
    DateTimeOffset ExpiresAtUtc,
    string? PaymentUrl,
    string? PaymentQrPayload,
    SandboxBankDetailsResponse? BankDetails);

public sealed record DepositSummaryResponse(
    Guid TransactionId,
    string TransactionCode,
    string RoomId,
    string RoomTitle,
    decimal AmountVnd,
    string Currency,
    string Status,
    string? FailureCode,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? PaidAtUtc)
{
    public static DepositSummaryResponse FromDto(DepositTransactionDto transaction) =>
        new(transaction.TransactionId, transaction.TransactionCode, transaction.RoomId, transaction.RoomTitle,
            transaction.AmountVnd, transaction.Currency, transaction.Status, transaction.FailureCode,
            transaction.CreatedAtUtc, transaction.ExpiresAtUtc, transaction.PaidAtUtc);
}

public sealed record DepositNotificationResponse(
    Guid TransactionId, string TransactionCode, string RoomTitle, string Status, DateTimeOffset CreatedAtUtc);

public sealed record DepositNotificationsResponse(
    IReadOnlyList<DepositNotificationResponse> Items, string? NextCursor);

public sealed record DepositHistoryResponse(
    IReadOnlyList<DepositSummaryResponse> Items,
    DepositHistoryCursor? NextCursor);

public sealed record DepositTransactionResponse(
    Guid TransactionId,
    string TransactionCode,
    Guid StudentId,
    Guid LandlordId,
    string RoomId,
    string RoomTitle,
    decimal AmountVnd,
    string Currency,
    string Provider,
    string Environment,
    string ProviderOrderId,
    string? ProviderTransactionId,
    string? PaymentUrl,
    string Status,
    string? FailureCode,
    string? FailureReason,
    string? ManualReviewReason,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? PaidAtUtc,
    DateTimeOffset? LastReconciledAtUtc,
    int ReconciliationAttempts)
{
    public static DepositTransactionResponse FromDto(DepositTransactionDto dto) =>
        new(
            TransactionId: dto.TransactionId,
            TransactionCode: dto.TransactionCode,
            StudentId: dto.StudentId,
            LandlordId: dto.LandlordId,
            RoomId: dto.RoomId,
            RoomTitle: dto.RoomTitle,
            AmountVnd: dto.AmountVnd,
            Currency: dto.Currency,
            Provider: dto.Provider,
            Environment: dto.Environment,
            ProviderOrderId: dto.ProviderOrderId,
            ProviderTransactionId: dto.ProviderTransactionId,
            PaymentUrl: dto.PaymentUrl,
            Status: dto.Status,
            FailureCode: dto.FailureCode,
            FailureReason: dto.FailureReason,
            ManualReviewReason: dto.ManualReviewReason,
            CreatedAtUtc: dto.CreatedAtUtc,
            UpdatedAtUtc: dto.UpdatedAtUtc,
            ExpiresAtUtc: dto.ExpiresAtUtc,
            PaidAtUtc: dto.PaidAtUtc,
            LastReconciledAtUtc: dto.LastReconciledAtUtc,
            ReconciliationAttempts: dto.ReconciliationAttempts);
}
