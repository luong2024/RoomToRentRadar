using System.Net;

namespace RoomToRentRadar.Models.Deposits;

/// <summary>
/// Strictly scoped create deposit payload matching Backend T21.1 <c>POST /api/v1/deposits</c>.
/// Never transmits client-supplied amounts, landlord IDs, student IDs, or target statuses.
/// </summary>
public sealed record CreateDepositTransactionRequest(string RoomId);

/// <summary>
/// Authoritative deposit transaction contract returned by Backend T21.1 deposit endpoints.
/// </summary>
public sealed record DepositTransactionDto(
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
    public const string MoMoUserCancelledFailureCode = "momo_1006";
    public const string StudentCancelledFailureCode = "deposit_cancelled_by_student";
    public const string SandboxEnvironmentValue = "Sandbox";

    public DepositTransactionStatus ParsedStatus =>
        DepositTransactionStatusExtensions.ParseStatus(Status);

    public bool IsConfirmedCancelled => IsCancelled(ParsedStatus, FailureCode);

    internal static bool IsCancelled(DepositTransactionStatus status, string? failureCode) =>
        status == DepositTransactionStatus.Failed &&
        (string.Equals(failureCode, MoMoUserCancelledFailureCode, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(failureCode, StudentCancelledFailureCode, StringComparison.OrdinalIgnoreCase));

    public bool IsSandboxEnvironment =>
        string.Equals(Environment, SandboxEnvironmentValue, StringComparison.OrdinalIgnoreCase);
}

public sealed record DepositSummaryDto(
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
    public DepositTransactionStatus ParsedStatus => DepositTransactionStatusExtensions.ParseStatus(Status);

    public bool IsConfirmedCancelled => DepositTransactionDto.IsCancelled(ParsedStatus, FailureCode);
}

public sealed record DepositNotificationDto(
    Guid TransactionId, string TransactionCode, string RoomTitle, string Status, DateTimeOffset CreatedAtUtc);

public sealed record DepositNotificationsPageDto(IReadOnlyList<DepositNotificationDto> Items, string? NextCursor);

public sealed record DepositHistoryCursor(DateTimeOffset CreatedAtUtc, Guid TransactionId);

public sealed record DepositHistoryPageDto(IReadOnlyList<DepositSummaryDto> Items, DepositHistoryCursor? NextCursor);

public sealed record SandboxBankDetailsDto(
    string BankName, string AccountNumber, string AccountHolder, bool IsSimulated);

public sealed record DepositPaymentDetailsDto(
    Guid TransactionId,
    string TransactionCode,
    decimal AmountVnd,
    string Currency,
    string Environment,
    DateTimeOffset ExpiresAtUtc,
    string? PaymentUrl,
    string? PaymentQrPayload,
    SandboxBankDetailsDto? BankDetails);

/// <summary>
/// Result wrapper for <c>POST /api/v1/deposits</c>, preserving HTTP 201 Created, 200 OK replay,
/// and 202 Accepted uncertain creation semantics.
/// </summary>
public sealed record CreateDepositResponse(
    DepositTransactionDto Transaction,
    bool IsIdempotentReplay,
    bool IsUncertainAccepted);

/// <summary>
/// Structured HTTP error exception parsed from Backend T21.1 RFC 7807 ProblemDetails responses.
/// </summary>
public sealed class DepositApiException : HttpRequestException
{
    public string? ErrorCode { get; }

    public TimeSpan? RetryAfter { get; }

    public Guid? TransactionId { get; }

    public string? TransactionCode { get; }

    public IReadOnlyDictionary<string, string[]>? ValidationErrors { get; }

    public DepositApiException(
        HttpStatusCode statusCode,
        string? errorCode = null,
        TimeSpan? retryAfter = null,
        Guid? transactionId = null,
        string? transactionCode = null,
        IReadOnlyDictionary<string, string[]>? validationErrors = null)
        : base($"Deposit API request failed with HTTP {(int)statusCode}.", null, statusCode)
    {
        ErrorCode = errorCode;
        RetryAfter = retryAfter;
        TransactionId = transactionId;
        TransactionCode = transactionCode;
        ValidationErrors = validationErrors;
    }
}
