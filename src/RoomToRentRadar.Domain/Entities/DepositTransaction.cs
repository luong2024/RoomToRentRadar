using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Entities;

public enum DepositSuccessTransitionOutcome
{
    TransitionedToSucceeded = 0,
    AlreadySucceededIdempotent = 1,
    FlaggedLateSuccessForManualReview = 2
}

public enum DepositFailureTransitionOutcome
{
    TransitionedToFailed = 0,
    AlreadyTerminalIdempotent = 1,
    IgnoredBecauseAlreadySucceeded = 2
}

public enum DepositExpirationTransitionOutcome
{
    TransitionedToExpired = 0,
    AlreadyTerminalIdempotent = 1,
    IgnoredBecauseAlreadySucceeded = 2
}

/// <summary>
/// Aggregate Root representing a student's sandbox room deposit transaction (US21 / T21.1).
/// Enforces immutable amount snapshots, sandbox-only execution, and monotonic financial state transitions.
/// </summary>
public sealed class DepositTransaction
{
    public const string SandboxEnvironment = "Sandbox";
    public const string DefaultCurrency = "VND";
    public const string StudentCancelledFailureCode = "deposit_cancelled_by_student";
    public const int MaxRoomIdLength = 128;
    public const int MaxRoomTitleLength = 200;
    public const int MaxTransactionCodeLength = 64;
    public const int MaxProviderNameLength = 32;
    public const int MaxFailureReasonLength = 500;
    public const int MaxUrlLength = 2048;

    private static readonly char[] ForbiddenRoomIdChars = ['/', '\\', '?', '#'];

    public Guid Id { get; }
    public string TransactionCode { get; }
    public Guid StudentId { get; }
    public Guid LandlordId { get; }
    public string RoomId { get; }
    public string RoomTitleSnapshot { get; }
    public Money DepositAmount { get; }
    public string Provider { get; }
    public string Environment { get; }
    public string ProviderOrderId { get; private set; }
    public string? ProviderTransactionId { get; private set; }
    public string? ProviderPayUrl { get; private set; }
    public string? PaymentQrPayload { get; private set; }
    public string? ProviderResponseCode { get; private set; }
    public string? ProviderResponseMessage { get; private set; }
    public DepositTransactionStatus Status { get; private set; }
    public string? FailureCode { get; private set; }
    public string? FailureReason { get; private set; }
    public string? ManualReviewReason { get; private set; }
    public string? IdempotencyKeyHash { get; }
    public DateTimeOffset CreatedAtUtc { get; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public DateTimeOffset ExpiresAtUtc { get; }
    public DateTimeOffset? PaidAtUtc { get; private set; }
    public DateTimeOffset? LastReconciledAtUtc { get; private set; }
    public DateTimeOffset? NextReconcileAtUtc { get; private set; }
    public DateTimeOffset? CancellationReconcileUntilUtc { get; private set; }
    public int ReconciliationAttempts { get; private set; }
    public string? ConcurrencyToken { get; private set; }

    private DepositTransactionStatus _persistedStatus;

    public bool HasNewSettlement => Status != _persistedStatus &&
        Status is DepositTransactionStatus.Succeeded or DepositTransactionStatus.Expired
            or DepositTransactionStatus.RequiresManualReview;

    public bool IsActiveInFlight =>
        Status is DepositTransactionStatus.Initiating
            or DepositTransactionStatus.Pending
            or DepositTransactionStatus.Unknown;

    public bool IsHoldingRoomCapacity =>
        IsActiveInFlight || Status == DepositTransactionStatus.Succeeded;

    public bool IsCancelledByStudent =>
        Status == DepositTransactionStatus.Failed && FailureCode == StudentCancelledFailureCode;

    public bool IsTerminal =>
        Status is DepositTransactionStatus.Succeeded
            or DepositTransactionStatus.Failed
            or DepositTransactionStatus.Expired
            or DepositTransactionStatus.RequiresManualReview;

    private DepositTransaction(
        Guid id,
        string transactionCode,
        Guid studentId,
        Guid landlordId,
        string roomId,
        string roomTitleSnapshot,
        Money depositAmount,
        string provider,
        string environment,
        string providerOrderId,
        string? providerTransactionId,
        string? providerPayUrl,
        string? providerResponseCode,
        string? providerResponseMessage,
        DepositTransactionStatus status,
        string? failureCode,
        string? failureReason,
        string? manualReviewReason,
        string? idempotencyKeyHash,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        DateTimeOffset expiresAtUtc,
        DateTimeOffset? paidAtUtc,
        DateTimeOffset? lastReconciledAtUtc,
        DateTimeOffset? nextReconcileAtUtc,
        int reconciliationAttempts,
        string? concurrencyToken)
    {
        Id = id;
        TransactionCode = transactionCode;
        StudentId = studentId;
        LandlordId = landlordId;
        RoomId = roomId;
        RoomTitleSnapshot = roomTitleSnapshot;
        DepositAmount = depositAmount;
        Provider = provider;
        Environment = environment;
        ProviderOrderId = providerOrderId;
        ProviderTransactionId = providerTransactionId;
        ProviderPayUrl = providerPayUrl;
        ProviderResponseCode = providerResponseCode;
        ProviderResponseMessage = providerResponseMessage;
        Status = status;
        _persistedStatus = status;
        FailureCode = failureCode;
        FailureReason = failureReason;
        ManualReviewReason = manualReviewReason;
        IdempotencyKeyHash = idempotencyKeyHash;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        ExpiresAtUtc = expiresAtUtc;
        PaidAtUtc = paidAtUtc;
        LastReconciledAtUtc = lastReconciledAtUtc;
        NextReconcileAtUtc = nextReconcileAtUtc;
        ReconciliationAttempts = reconciliationAttempts;
        ConcurrencyToken = concurrencyToken;
    }

    public static DepositTransaction CreateInitiating(
        Guid id,
        string transactionCode,
        Guid studentId,
        Guid landlordId,
        string roomId,
        string roomTitleSnapshot,
        decimal depositAmountVnd,
        string currency,
        string provider,
        string environment,
        string? idempotencyKeyHash,
        DateTimeOffset utcNow,
        DateTimeOffset expiresAtUtc)
    {
        if (id == Guid.Empty)
        {
            throw new InvalidDepositTransactionException("invalid_transaction_id", "Transaction identifier is required.");
        }

        var normalizedCode = ValidateTransactionCode(transactionCode);
        if (studentId == Guid.Empty)
        {
            throw new InvalidDepositTransactionException("invalid_student_id", "Student identifier is required.");
        }

        if (landlordId == Guid.Empty)
        {
            throw new InvalidDepositTransactionException("invalid_landlord_id", "Room must have a valid assigned landlord.");
        }

        if (studentId == landlordId)
        {
            throw new InvalidDepositTransactionException("self_deposit_forbidden", "A landlord cannot create a deposit transaction for their own room.");
        }

        var validatedRoomId = ValidateRoomId(roomId);
        var validatedTitle = ValidateRoomTitle(roomTitleSnapshot);
        var money = ValidateDepositMoney(depositAmountVnd, currency);
        var validatedProvider = ValidateProvider(provider);
        var validatedEnvironment = ValidateSandboxEnvironment(environment);

        var normalizedNow = utcNow.ToUniversalTime();
        var normalizedExpiresAt = expiresAtUtc.ToUniversalTime();
        if (normalizedExpiresAt <= normalizedNow)
        {
            throw new InvalidDepositTransactionException("invalid_expiration", "Transaction expiration time must be after creation time.");
        }

        return new DepositTransaction(
            id: id,
            transactionCode: normalizedCode,
            studentId: studentId,
            landlordId: landlordId,
            roomId: validatedRoomId,
            roomTitleSnapshot: validatedTitle,
            depositAmount: money,
            provider: validatedProvider,
            environment: validatedEnvironment,
            providerOrderId: normalizedCode,
            providerTransactionId: null,
            providerPayUrl: null,
            providerResponseCode: null,
            providerResponseMessage: null,
            status: DepositTransactionStatus.Initiating,
            failureCode: null,
            failureReason: null,
            manualReviewReason: null,
            idempotencyKeyHash: string.IsNullOrWhiteSpace(idempotencyKeyHash) ? null : idempotencyKeyHash.Trim(),
            createdAtUtc: normalizedNow,
            updatedAtUtc: normalizedNow,
            expiresAtUtc: normalizedExpiresAt,
            paidAtUtc: null,
            lastReconciledAtUtc: null,
            nextReconcileAtUtc: null,
            reconciliationAttempts: 0,
            concurrencyToken: null);
    }

    public static DepositTransaction Rehydrate(
        Guid id,
        string transactionCode,
        Guid studentId,
        Guid landlordId,
        string roomId,
        string roomTitleSnapshot,
        decimal depositAmount,
        string currency,
        string provider,
        string environment,
        string providerOrderId,
        string? providerTransactionId,
        string? providerPayUrl,
        string? providerResponseCode,
        string? providerResponseMessage,
        DepositTransactionStatus status,
        string? failureCode,
        string? failureReason,
        string? manualReviewReason,
        string? idempotencyKeyHash,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        DateTimeOffset expiresAtUtc,
        DateTimeOffset? paidAtUtc,
        DateTimeOffset? lastReconciledAtUtc,
        int reconciliationAttempts,
        string? concurrencyToken,
        DateTimeOffset? nextReconcileAtUtc = null,
        string? paymentQrPayload = null,
        DateTimeOffset? cancellationReconcileUntilUtc = null)
    {
        if (id == Guid.Empty)
        {
            throw new InvalidDepositTransactionException("invalid_transaction_id", "Transaction identifier is required.");
        }

        if (!Enum.IsDefined(status))
        {
            throw new InvalidDepositTransactionException("invalid_status", $"Unsupported deposit transaction status '{status}'.");
        }

        var normalizedCode = ValidateTransactionCode(transactionCode);
        var money = ValidateDepositMoney(depositAmount, currency);
        var validatedEnvironment = ValidateSandboxEnvironment(environment);

        return new DepositTransaction(
            id: id,
            transactionCode: normalizedCode,
            studentId: studentId,
            landlordId: landlordId,
            roomId: ValidateRoomId(roomId),
            roomTitleSnapshot: string.IsNullOrWhiteSpace(roomTitleSnapshot) ? "Rental Room" : Truncate(roomTitleSnapshot.Trim(), MaxRoomTitleLength),
            depositAmount: money,
            provider: ValidateProvider(provider),
            environment: validatedEnvironment,
            providerOrderId: string.IsNullOrWhiteSpace(providerOrderId) ? normalizedCode : providerOrderId.Trim(),
            providerTransactionId: NormalizeOptional(providerTransactionId, 128),
            providerPayUrl: NormalizeOptional(providerPayUrl, MaxUrlLength),
            providerResponseCode: NormalizeOptional(providerResponseCode, 64),
            providerResponseMessage: NormalizeOptional(providerResponseMessage, MaxFailureReasonLength),
            status: status,
            failureCode: NormalizeOptional(failureCode, 64),
            failureReason: NormalizeOptional(failureReason, MaxFailureReasonLength),
            manualReviewReason: NormalizeOptional(manualReviewReason, MaxFailureReasonLength),
            idempotencyKeyHash: NormalizeOptional(idempotencyKeyHash, 128),
            createdAtUtc: createdAtUtc.ToUniversalTime(),
            updatedAtUtc: updatedAtUtc.ToUniversalTime(),
            expiresAtUtc: expiresAtUtc.ToUniversalTime(),
            paidAtUtc: paidAtUtc?.ToUniversalTime(),
            lastReconciledAtUtc: lastReconciledAtUtc?.ToUniversalTime(),
            nextReconcileAtUtc: nextReconcileAtUtc?.ToUniversalTime(),
            reconciliationAttempts: Math.Max(0, reconciliationAttempts),
            concurrencyToken: concurrencyToken)
        {
            PaymentQrPayload = NormalizeQrPayload(paymentQrPayload),
            CancellationReconcileUntilUtc = cancellationReconcileUntilUtc?.ToUniversalTime()
        };
    }

    public static string GenerateTransactionCode(Guid transactionId, DateTimeOffset utcNow)
    {
        if (transactionId == Guid.Empty)
        {
            throw new InvalidDepositTransactionException("invalid_transaction_id", "Transaction identifier is required.");
        }

        var timestamp = utcNow.ToUniversalTime().ToString("yyyyMMddHHmmss");
        var suffix = transactionId.ToString("N")[..12].ToUpperInvariant();
        return $"DEP{timestamp}{suffix}";
    }

    public void MarkPending(
        string providerOrderId,
        string paymentUrl,
        string? providerResponseCode,
        string? providerResponseMessage,
        DateTimeOffset utcNow)
    {
        if (Status != DepositTransactionStatus.Initiating)
        {
            throw new InvalidDepositStateTransitionException(
                $"Cannot transition deposit transaction '{TransactionCode}' to Pending from '{Status}'.");
        }

        if (string.IsNullOrWhiteSpace(providerOrderId))
        {
            throw new InvalidDepositTransactionException("invalid_provider_order_id", "Provider order identifier is required.");
        }

        if (!Uri.TryCreate(paymentUrl, UriKind.Absolute, out var payUri) ||
            !string.Equals(payUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDepositTransactionException("invalid_payment_url", "Provider payment URL must be a valid HTTPS URL.");
        }

        ProviderOrderId = providerOrderId.Trim();
        ProviderPayUrl = paymentUrl.Trim();
        ProviderResponseCode = NormalizeOptional(providerResponseCode, 64);
        ProviderResponseMessage = NormalizeOptional(providerResponseMessage, MaxFailureReasonLength);
        Status = DepositTransactionStatus.Pending;
        FailureCode = null;
        FailureReason = null;
        NextReconcileAtUtc = null;
        UpdatedAtUtc = utcNow.ToUniversalTime();
    }

    /// <summary>
    /// Applies a verified gateway payment URL returned by payment creation.
    /// Transitions Initiating or Unknown to Pending, or backfills a missing PaymentUrl when
    /// webhook/reconciliation already transitioned the transaction to Pending without regressing status.
    /// Terminal states are never mutated.
    /// </summary>
    public bool ApplyInitiationPaymentUrl(
        string providerOrderId,
        string paymentUrl,
        string? providerResponseCode,
        string? providerResponseMessage,
        DateTimeOffset utcNow,
        string? paymentQrPayload = null)
    {
        if (string.IsNullOrWhiteSpace(providerOrderId))
        {
            throw new InvalidDepositTransactionException("invalid_provider_order_id", "Provider order identifier is required.");
        }

        if (!Uri.TryCreate(paymentUrl, UriKind.Absolute, out var payUri) ||
            !string.Equals(payUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDepositTransactionException("invalid_payment_url", "Provider payment URL must be a valid HTTPS URL.");
        }

        if (IsTerminal)
        {
            return false;
        }

        var qrPayload = NormalizeQrPayload(paymentQrPayload);
        if (Status == DepositTransactionStatus.Pending)
        {
            if (!string.IsNullOrWhiteSpace(ProviderPayUrl) && (PaymentQrPayload is not null || qrPayload is null))
            {
                return false;
            }

            ProviderPayUrl ??= paymentUrl.Trim();
            PaymentQrPayload ??= qrPayload;
            if (string.IsNullOrWhiteSpace(ProviderOrderId))
            {
                ProviderOrderId = providerOrderId.Trim();
            }

            ProviderResponseCode ??= NormalizeOptional(providerResponseCode, 64);
            ProviderResponseMessage ??= NormalizeOptional(providerResponseMessage, MaxFailureReasonLength);
            UpdatedAtUtc = utcNow.ToUniversalTime();
            return true;
        }

        // Initiating or Unknown -> Pending with verified payment URL.
        ProviderOrderId = providerOrderId.Trim();
        ProviderPayUrl = paymentUrl.Trim();
        PaymentQrPayload = qrPayload;
        ProviderResponseCode = NormalizeOptional(providerResponseCode, 64) ?? ProviderResponseCode;
        ProviderResponseMessage = NormalizeOptional(providerResponseMessage, MaxFailureReasonLength) ?? ProviderResponseMessage;
        Status = DepositTransactionStatus.Pending;
        FailureCode = null;
        FailureReason = null;
        NextReconcileAtUtc = null;
        UpdatedAtUtc = utcNow.ToUniversalTime();
        return true;
    }

    public void MarkPendingConfirmedByProvider(
        string? providerResponseCode,
        string? providerResponseMessage,
        DateTimeOffset utcNow)
    {
        if (Status == DepositTransactionStatus.Pending)
        {
            ProviderResponseCode = NormalizeOptional(providerResponseCode, 64) ?? ProviderResponseCode;
            ProviderResponseMessage = NormalizeOptional(providerResponseMessage, MaxFailureReasonLength) ?? ProviderResponseMessage;
            UpdatedAtUtc = utcNow.ToUniversalTime();
            return;
        }

        if (Status is not (DepositTransactionStatus.Initiating or DepositTransactionStatus.Unknown))
        {
            throw new InvalidDepositStateTransitionException(
                $"Cannot confirm Pending status for deposit transaction '{TransactionCode}' from '{Status}'.");
        }

        ProviderResponseCode = NormalizeOptional(providerResponseCode, 64);
        ProviderResponseMessage = NormalizeOptional(providerResponseMessage, MaxFailureReasonLength);
        Status = DepositTransactionStatus.Pending;
        FailureCode = null;
        FailureReason = null;
        UpdatedAtUtc = utcNow.ToUniversalTime();
    }

    public void MarkUnknown(
        string? reasonCode,
        string? reason,
        string? providerResponseCode,
        string? providerResponseMessage,
        DateTimeOffset utcNow)
    {
        if (IsTerminal)
        {
            throw new InvalidDepositStateTransitionException(
                $"Cannot transition terminal deposit transaction '{TransactionCode}' from '{Status}' to Unknown.");
        }

        Status = DepositTransactionStatus.Unknown;
        FailureCode = NormalizeOptional(reasonCode, 64);
        FailureReason = NormalizeOptional(reason, MaxFailureReasonLength);
        ProviderResponseCode = NormalizeOptional(providerResponseCode, 64) ?? ProviderResponseCode;
        ProviderResponseMessage = NormalizeOptional(providerResponseMessage, MaxFailureReasonLength) ?? ProviderResponseMessage;
        UpdatedAtUtc = utcNow.ToUniversalTime();
    }

    /// <summary>
    /// Applies a cryptographically verified or server-queried payment success result.
    /// Rejects amount or currency mismatches without mutating status, protects Succeeded idempotency,
    /// and flags late valid payments arriving after Failed/Expired as RequiresManualReview.
    /// </summary>
    public DepositSuccessTransitionOutcome ApplyVerifiedSuccess(
        string providerTransactionId,
        decimal verifiedAmount,
        string verifiedCurrency,
        DateTimeOffset paidAtUtc,
        string? providerResponseCode,
        string? providerResponseMessage,
        DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(providerTransactionId))
        {
            throw new InvalidDepositTransactionException("invalid_provider_transaction_id", "Provider transaction identifier is required for verified payment success.");
        }

        if (verifiedAmount != DepositAmount.Amount)
        {
            throw new DepositAmountMismatchException(
                $"Verified payment amount {verifiedAmount} does not match expected deposit snapshot amount {DepositAmount.Amount} for transaction '{TransactionCode}'.");
        }

        if (string.IsNullOrWhiteSpace(verifiedCurrency) ||
            !string.Equals(verifiedCurrency.Trim(), DepositAmount.Currency, StringComparison.OrdinalIgnoreCase))
        {
            throw new DepositAmountMismatchException(
                $"Verified payment currency '{verifiedCurrency}' does not match expected currency '{DepositAmount.Currency}' for transaction '{TransactionCode}'.");
        }

        var normalizedProviderTxId = providerTransactionId.Trim();
        var normalizedNow = utcNow.ToUniversalTime();
        var normalizedPaidAt = paidAtUtc.ToUniversalTime();

        if (Status == DepositTransactionStatus.Succeeded)
        {
            return DepositSuccessTransitionOutcome.AlreadySucceededIdempotent;
        }

        if (Status == DepositTransactionStatus.RequiresManualReview)
        {
            return DepositSuccessTransitionOutcome.FlaggedLateSuccessForManualReview;
        }

        if (Status is DepositTransactionStatus.Failed or DepositTransactionStatus.Expired)
        {
            var priorStatus = Status;
            Status = DepositTransactionStatus.RequiresManualReview;
            ProviderTransactionId = normalizedProviderTxId;
            PaidAtUtc = normalizedPaidAt;
            ProviderResponseCode = NormalizeOptional(providerResponseCode, 64);
            ProviderResponseMessage = NormalizeOptional(providerResponseMessage, MaxFailureReasonLength);
            ManualReviewReason = $"Valid payment success (provider transaction '{normalizedProviderTxId}') arrived after transaction was already marked '{priorStatus}'.";
            UpdatedAtUtc = normalizedNow;
            return DepositSuccessTransitionOutcome.FlaggedLateSuccessForManualReview;
        }

        Status = DepositTransactionStatus.Succeeded;
        ProviderTransactionId = normalizedProviderTxId;
        PaidAtUtc = normalizedPaidAt;
        ProviderResponseCode = NormalizeOptional(providerResponseCode, 64);
        ProviderResponseMessage = NormalizeOptional(providerResponseMessage, MaxFailureReasonLength);
        FailureCode = null;
        FailureReason = null;
        UpdatedAtUtc = normalizedNow;
        return DepositSuccessTransitionOutcome.TransitionedToSucceeded;
    }

    public void CancelPending(DateTimeOffset utcNow, DateTimeOffset? reconcileUntilUtc = null)
    {
        if (Status != DepositTransactionStatus.Pending)
        {
            throw new InvalidDepositStateTransitionException(
                $"Cannot cancel deposit transaction '{TransactionCode}' from '{Status}'.");
        }

        ApplyVerifiedFailure(StudentCancelledFailureCode, "The student cancelled the sandbox deposit.",
            ProviderResponseCode, ProviderResponseMessage, utcNow);
        ProviderPayUrl = null;
        PaymentQrPayload = null;
        CancellationReconcileUntilUtc = reconcileUntilUtc?.ToUniversalTime();
    }

    public DateTimeOffset GetCancellationReconcileDeadline(TimeSpan window) =>
        CancellationReconcileUntilUtc ?? (ExpiresAtUtc > UpdatedAtUtc ? ExpiresAtUtc : UpdatedAtUtc).Add(window);

    public DateTimeOffset DeferCancellationReconciliation(DateTimeOffset utcNow, DateTimeOffset nextAttemptUtc, TimeSpan window)
    {
        if (!IsCancelledByStudent)
        {
            throw new InvalidDepositStateTransitionException("Only a student-cancelled deposit has cancellation reconciliation.");
        }

        // Freeze the inferred deadline before recording a new update on legacy records.
        var deadline = CancellationReconcileUntilUtc ??= GetCancellationReconcileDeadline(window);
        var next = nextAttemptUtc < deadline ? nextAttemptUtc : deadline;
        RecordReconciliationDeferred(utcNow, next);
        return next;
    }

    public void CompleteCancellationReconciliation(DateTimeOffset utcNow)
    {
        if (!IsCancelledByStudent)
        {
            throw new InvalidDepositStateTransitionException("Only a student-cancelled deposit has cancellation reconciliation.");
        }

        CancellationReconcileUntilUtc = utcNow.ToUniversalTime();
        RecordReconciliationAttempt(utcNow);
    }

    public DepositFailureTransitionOutcome ApplyVerifiedFailure(
        string failureCode,
        string failureReason,
        string? providerResponseCode,
        string? providerResponseMessage,
        DateTimeOffset utcNow)
    {
        if (Status == DepositTransactionStatus.Succeeded)
        {
            return DepositFailureTransitionOutcome.IgnoredBecauseAlreadySucceeded;
        }

        if (Status is DepositTransactionStatus.Failed
            or DepositTransactionStatus.Expired
            or DepositTransactionStatus.RequiresManualReview)
        {
            return DepositFailureTransitionOutcome.AlreadyTerminalIdempotent;
        }

        Status = DepositTransactionStatus.Failed;
        FailureCode = NormalizeOptional(failureCode, 64) ?? "payment_failed";
        FailureReason = NormalizeOptional(failureReason, MaxFailureReasonLength) ?? "Payment failed at gateway.";
        ProviderResponseCode = NormalizeOptional(providerResponseCode, 64);
        ProviderResponseMessage = NormalizeOptional(providerResponseMessage, MaxFailureReasonLength);
        UpdatedAtUtc = utcNow.ToUniversalTime();
        return DepositFailureTransitionOutcome.TransitionedToFailed;
    }

    public DepositExpirationTransitionOutcome MarkExpired(
        string? providerResponseCode,
        string? providerResponseMessage,
        DateTimeOffset utcNow)
    {
        if (Status == DepositTransactionStatus.Succeeded)
        {
            return DepositExpirationTransitionOutcome.IgnoredBecauseAlreadySucceeded;
        }

        if (Status is DepositTransactionStatus.Expired
            or DepositTransactionStatus.Failed
            or DepositTransactionStatus.RequiresManualReview)
        {
            return DepositExpirationTransitionOutcome.AlreadyTerminalIdempotent;
        }

        Status = DepositTransactionStatus.Expired;
        FailureCode = "payment_expired";
        FailureReason = "Deposit payment expired before completion.";
        ProviderResponseCode = NormalizeOptional(providerResponseCode, 64) ?? ProviderResponseCode;
        ProviderResponseMessage = NormalizeOptional(providerResponseMessage, MaxFailureReasonLength) ?? ProviderResponseMessage;
        UpdatedAtUtc = utcNow.ToUniversalTime();
        return DepositExpirationTransitionOutcome.TransitionedToExpired;
    }

    public void RecordReconciliationAttempt(DateTimeOffset utcNow)
    {
        var normalizedNow = utcNow.ToUniversalTime();
        ReconciliationAttempts++;
        LastReconciledAtUtc = normalizedNow;
        NextReconcileAtUtc = null;
        UpdatedAtUtc = normalizedNow;
    }

    public void RecordReconciliationDeferred(DateTimeOffset utcNow, DateTimeOffset nextReconcileAtUtc)
    {
        var normalizedNow = utcNow.ToUniversalTime();
        var normalizedNext = nextReconcileAtUtc.ToUniversalTime();
        ReconciliationAttempts++;
        LastReconciledAtUtc = normalizedNow;
        NextReconcileAtUtc = normalizedNext < normalizedNow ? normalizedNow : normalizedNext;
        UpdatedAtUtc = normalizedNow;
    }

    public static TimeSpan ComputeReconciliationBackoff(int attemptNumber, TimeSpan? baseDelay = null)
    {
        var initial = baseDelay.HasValue && baseDelay.Value > TimeSpan.Zero
            ? baseDelay.Value
            : TimeSpan.FromSeconds(30);
        var maxBackoff = TimeSpan.FromMinutes(30);
        var exponent = Math.Clamp(Math.Max(1, attemptNumber) - 1, 0, 10);
        var scaledSeconds = initial.TotalSeconds * Math.Pow(2, exponent);
        return TimeSpan.FromSeconds(Math.Min(scaledSeconds, maxBackoff.TotalSeconds));
    }

    public void SetConcurrencyToken(string? concurrencyToken)
    {
        ConcurrencyToken = concurrencyToken;
        _persistedStatus = Status;
    }

    private static string ValidateTransactionCode(string? transactionCode)
    {
        if (string.IsNullOrWhiteSpace(transactionCode))
        {
            throw new InvalidDepositTransactionException("invalid_transaction_code", "Transaction code is required.");
        }

        var trimmed = transactionCode.Trim();
        if (trimmed.Length > MaxTransactionCodeLength)
        {
            throw new InvalidDepositTransactionException(
                "invalid_transaction_code",
                $"Transaction code must not exceed {MaxTransactionCodeLength} characters.");
        }

        foreach (var ch in trimmed)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
            {
                throw new InvalidDepositTransactionException(
                    "invalid_transaction_code",
                    "Transaction code must contain only ASCII letters, digits, hyphens, or underscores.");
            }
        }

        return trimmed;
    }

    public static string ValidateRoomId(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new InvalidDepositTransactionException("invalid_room_id", "RoomId is required.", "roomId");
        }

        var trimmed = roomId.Trim();
        if (trimmed.Length > MaxRoomIdLength)
        {
            throw new InvalidDepositTransactionException(
                "invalid_room_id",
                $"RoomId must not exceed {MaxRoomIdLength} characters.",
                "roomId");
        }

        if (trimmed.IndexOfAny(ForbiddenRoomIdChars) >= 0)
        {
            throw new InvalidDepositTransactionException("invalid_room_id", "RoomId contains invalid characters.", "roomId");
        }

        return trimmed;
    }

    private static string ValidateRoomTitle(string? roomTitle)
    {
        if (string.IsNullOrWhiteSpace(roomTitle))
        {
            throw new InvalidDepositTransactionException("invalid_room_title", "Room title snapshot is required.");
        }

        return Truncate(roomTitle.Trim(), MaxRoomTitleLength);
    }

    private static Money ValidateDepositMoney(decimal amount, string? currency)
    {
        if (amount <= 0m)
        {
            throw new InvalidDepositTransactionException(
                "invalid_deposit_amount",
                "Deposit amount must be greater than zero.",
                "amount");
        }

        if (string.IsNullOrWhiteSpace(currency))
        {
            throw new InvalidDepositTransactionException("invalid_currency", "Currency is required.", "currency");
        }

        var normalizedCurrency = currency.Trim().ToUpperInvariant();
        if (string.Equals(normalizedCurrency, DefaultCurrency, StringComparison.Ordinal) &&
            decimal.Truncate(amount) != amount)
        {
            throw new InvalidDepositTransactionException(
                "invalid_deposit_amount",
                "VND deposit amount must be a whole number without fractional digits.",
                "amount");
        }

        return new Money(amount, normalizedCurrency);
    }

    private static string ValidateProvider(string? provider)
    {
        if (string.IsNullOrWhiteSpace(provider))
        {
            throw new InvalidDepositTransactionException("invalid_provider", "Payment provider is required.");
        }

        var trimmed = provider.Trim();
        if (trimmed.Length > MaxProviderNameLength)
        {
            throw new InvalidDepositTransactionException("invalid_provider", $"Payment provider must not exceed {MaxProviderNameLength} characters.");
        }

        return trimmed;
    }

    private static string ValidateSandboxEnvironment(string? environment)
    {
        if (!string.Equals(environment?.Trim(), SandboxEnvironment, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDepositTransactionException(
                "sandbox_environment_required",
                "Only Sandbox payment environment is permitted for deposit transactions.");
        }

        return SandboxEnvironment;
    }

    private static string? NormalizeQrPayload(string? value)
    {
        var payload = value?.Trim();
        return !string.IsNullOrEmpty(payload) && payload.Length <= 4096 && !payload.Any(char.IsControl)
            ? payload
            : null;
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return Truncate(value.Trim(), maxLength);
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
