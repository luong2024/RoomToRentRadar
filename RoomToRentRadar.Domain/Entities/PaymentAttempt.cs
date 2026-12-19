using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// One checkout attempt owned by a <c>PaymentOrder</c> (<c>docs/erd.md</c> §4.25, BR-PAY-07).
/// State changes only through the <c>internal</c> transition methods called by the aggregate.
/// </summary>
public sealed class PaymentAttempt
{
    private const string ValidationFailed = "VALIDATION_FAILED";

    public string Id { get; private set; }
    public string PaymentOrderId { get; private set; }
    public int AttemptNumber { get; private set; }
    public PaymentProvider Provider { get; private set; }
    public string ProviderOrderRef { get; private set; }
    public string? ProviderInternalOrderId { get; private set; }
    public string? ProviderTransactionRef { get; private set; }
    public PaymentAttemptStatus Status { get; private set; }
    public string? LaunchTokenHash { get; private set; }
    public DateTime? LaunchTokenExpiresAtUtc { get; private set; }
    public DateTime? LaunchedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public string? FailureCode { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private PaymentAttempt(
        string id,
        string paymentOrderId,
        int attemptNumber,
        PaymentProvider provider,
        string providerOrderRef,
        string? providerInternalOrderId,
        string? providerTransactionRef,
        PaymentAttemptStatus status,
        string? launchTokenHash,
        DateTime? launchTokenExpiresAtUtc,
        DateTime? launchedAtUtc,
        DateTime? completedAtUtc,
        string? failureCode,
        DateTime createdAtUtc)
    {
        Id = id;
        PaymentOrderId = paymentOrderId;
        AttemptNumber = attemptNumber;
        Provider = provider;
        ProviderOrderRef = providerOrderRef;
        ProviderInternalOrderId = providerInternalOrderId;
        ProviderTransactionRef = providerTransactionRef;
        Status = status;
        LaunchTokenHash = launchTokenHash;
        LaunchTokenExpiresAtUtc = launchTokenExpiresAtUtc;
        LaunchedAtUtc = launchedAtUtc;
        CompletedAtUtc = completedAtUtc;
        FailureCode = failureCode;
        CreatedAtUtc = createdAtUtc;
    }

    public static PaymentAttempt CreateInitiated(
        string id,
        string paymentOrderId,
        int attemptNumber,
        PaymentProvider provider,
        string launchTokenHash,
        DateTime launchTokenExpiresAtUtc,
        DateTime createdAtUtc)
    {
        var validatedId = RequireHex(id, 32, "PaymentAttempt Id");
        var validatedOrderId = RequireHex(paymentOrderId, 32, "PaymentOrderId");
        ValidateAttemptNumber(attemptNumber);
        ValidateProvider(provider);

        return new PaymentAttempt(
            validatedId,
            validatedOrderId,
            attemptNumber,
            provider,
            BuildProviderOrderRef(validatedOrderId, attemptNumber),
            providerInternalOrderId: null,
            providerTransactionRef: null,
            PaymentAttemptStatus.Initiated,
            RequireHex(launchTokenHash, 64, "LaunchTokenHash"),
            EnsureUtc(launchTokenExpiresAtUtc),
            launchedAtUtc: null,
            completedAtUtc: null,
            failureCode: null,
            EnsureUtc(createdAtUtc));
    }

    public static PaymentAttempt Rehydrate(
        string id,
        string paymentOrderId,
        int attemptNumber,
        PaymentProvider provider,
        string providerOrderRef,
        string? providerInternalOrderId,
        string? providerTransactionRef,
        PaymentAttemptStatus status,
        string? launchTokenHash,
        DateTime? launchTokenExpiresAtUtc,
        DateTime? launchedAtUtc,
        DateTime? completedAtUtc,
        string? failureCode,
        DateTime createdAtUtc)
    {
        var validatedId = RequireHex(id, 32, "PaymentAttempt Id");
        var validatedOrderId = RequireHex(paymentOrderId, 32, "PaymentOrderId");
        ValidateAttemptNumber(attemptNumber);
        ValidateProvider(provider);
        ValidateStatus(status);

        var expectedProviderOrderRef = BuildProviderOrderRef(validatedOrderId, attemptNumber);
        if (!string.Equals(providerOrderRef, expectedProviderOrderRef, StringComparison.Ordinal))
        {
            throw new DomainValidationException(
                $"ProviderOrderRef must be '{expectedProviderOrderRef}' for payment order '{validatedOrderId}' attempt {attemptNumber}.",
                ValidationFailed);
        }

        return new PaymentAttempt(
            validatedId,
            validatedOrderId,
            attemptNumber,
            provider,
            providerOrderRef,
            NormalizeOptional(providerInternalOrderId),
            NormalizeOptional(providerTransactionRef),
            status,
            launchTokenHash is null ? null : RequireHex(launchTokenHash, 64, "LaunchTokenHash"),
            EnsureUtc(launchTokenExpiresAtUtc),
            EnsureUtc(launchedAtUtc),
            EnsureUtc(completedAtUtc),
            NormalizeOptional(failureCode),
            EnsureUtc(createdAtUtc));
    }

    internal void MarkLaunched(DateTime utcNow)
    {
        if (Status != PaymentAttemptStatus.Initiated)
        {
            throw new PaymentConflictException(
                $"Payment attempt '{Id}' cannot transition from {Status} to {PaymentAttemptStatus.Launched}.");
        }

        Status = PaymentAttemptStatus.Launched;
        LaunchedAtUtc = EnsureUtc(utcNow);
    }

    internal void MarkSucceeded(string providerTransactionRef, string? providerInternalOrderId, DateTime utcNow)
    {
        EnsureCanComplete(PaymentAttemptStatus.Succeeded);
        Status = PaymentAttemptStatus.Succeeded;
        ProviderTransactionRef = NormalizeOptional(providerTransactionRef);
        ProviderInternalOrderId = NormalizeOptional(providerInternalOrderId);
        CompletedAtUtc = EnsureUtc(utcNow);
    }

    // BR-PAY-14: Admin ConfirmSucceeded may complete an Expired/Failed attempt from late/contradictory review evidence.
    internal void MarkSucceededFromReview(string? providerTransactionRef, string? providerInternalOrderId, DateTime utcNow)
    {
        if (Status is not (PaymentAttemptStatus.Initiated
            or PaymentAttemptStatus.Launched
            or PaymentAttemptStatus.Expired
            or PaymentAttemptStatus.Failed))
        {
            throw new PaymentConflictException(
                $"Payment attempt '{Id}' cannot transition from {Status} to {PaymentAttemptStatus.Succeeded}.");
        }

        Status = PaymentAttemptStatus.Succeeded;
        ProviderTransactionRef = NormalizeOptional(providerTransactionRef);
        ProviderInternalOrderId = NormalizeOptional(providerInternalOrderId);
        FailureCode = null;
        CompletedAtUtc = EnsureUtc(utcNow);
    }

    internal void MarkFailed(string? normalizedFailureCode, DateTime utcNow)
    {
        EnsureCanComplete(PaymentAttemptStatus.Failed);
        Status = PaymentAttemptStatus.Failed;
        FailureCode = NormalizeOptional(normalizedFailureCode);
        CompletedAtUtc = EnsureUtc(utcNow);
    }

    internal void MarkExpired(DateTime utcNow)
    {
        EnsureCanComplete(PaymentAttemptStatus.Expired);
        Status = PaymentAttemptStatus.Expired;
        CompletedAtUtc = EnsureUtc(utcNow);
    }

    private void EnsureCanComplete(PaymentAttemptStatus target)
    {
        if (Status is not (PaymentAttemptStatus.Initiated or PaymentAttemptStatus.Launched))
        {
            throw new PaymentConflictException(
                $"Payment attempt '{Id}' cannot transition from {Status} to {target}.");
        }
    }

    // BR-PAY-07: provider order_invoice_number format RTR-{PaymentOrder.Id[..12]}-A{attemptNumber}.
    private static string BuildProviderOrderRef(string paymentOrderId, int attemptNumber) =>
        $"RTR-{paymentOrderId[..12]}-A{attemptNumber}";

    private static void ValidateAttemptNumber(int attemptNumber)
    {
        if (attemptNumber is < 1 or > 3)
        {
            throw new DomainValidationException("AttemptNumber must be between 1 and 3.", ValidationFailed);
        }
    }

    private static void ValidateProvider(PaymentProvider provider)
    {
        if (!Enum.IsDefined(provider))
        {
            throw new DomainValidationException("Unsupported payment provider.", ValidationFailed);
        }
    }

    private static void ValidateStatus(PaymentAttemptStatus status)
    {
        if (!Enum.IsDefined(status))
        {
            throw new DomainValidationException("Unsupported payment attempt status.", ValidationFailed);
        }
    }

    private static string RequireHex(string? value, int length, string fieldName)
    {
        if (value is null || value.Length != length || !value.All(IsLowerHex))
        {
            throw new DomainValidationException($"{fieldName} must be {length} lowercase hex characters.", ValidationFailed);
        }

        return value;
    }

    private static bool IsLowerHex(char character) =>
        character is >= '0' and <= '9' or >= 'a' and <= 'f';

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

    private static DateTime? EnsureUtc(DateTime? value) =>
        value.HasValue ? EnsureUtc(value.Value) : null;
}
