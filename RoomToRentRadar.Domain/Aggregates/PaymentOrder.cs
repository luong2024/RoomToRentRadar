using System.Globalization;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Aggregates;

/// <summary>
/// Aggregate root of a room-deposit payment order (<c>docs/erd.md</c> §4.24, ADR-016, US15/BR-PAY-01..15).
/// Owns 1..3 <see cref="PaymentAttempt"/> entities and changes state only through the lifecycle methods below.
/// </summary>
public sealed class PaymentOrder
{
    public const int HoldDurationMinutes = 15;
    public const int MaxAttemptCount = 3;
    public const int IdempotencyKeyMaxLength = 64;
    public const int ReviewNoteMaxLength = 500;
    public const int OfflineResolutionNoteMinLength = 5;

    private const string ValidationFailed = "VALIDATION_FAILED";
    private const string PaymentInvalidState = "PAYMENT_INVALID_STATE";
    private const string PaymentAttemptLimitReached = "PAYMENT_ATTEMPT_LIMIT_REACHED";

    public string Id { get; private set; }
    public string PayerUserId { get; private set; }
    public string RoomId { get; private set; }
    public PaymentPurposeType PurposeType { get; private set; }
    public long AmountVnd { get; private set; }
    public PaymentCurrency Currency { get; private set; }
    public PaymentProvider Provider { get; private set; }
    public PaymentOrderStatus Status { get; private set; }
    public string IdempotencyKey { get; private set; }
    public string RequestFingerprint { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime? SucceededAtUtc { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }
    public DateTime? ExpiredAtUtc { get; private set; }
    public DateTime? FailedAtUtc { get; private set; }
    public PaymentReviewReasonCode? ReviewReasonCode { get; private set; }
    public string? ReviewedByUserId { get; private set; }
    public DateTime? ReviewedAtUtc { get; private set; }
    public string? ReviewResolutionNote { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public int Version { get; private set; }
    public int LoadedVersion { get; private set; }

    public string ConcurrencyToken => Version.ToString(CultureInfo.InvariantCulture);

    private readonly List<PaymentAttempt> _attempts = [];
    public IReadOnlyList<PaymentAttempt> Attempts => _attempts;

    private PaymentOrder(
        string id,
        string payerUserId,
        string roomId,
        PaymentPurposeType purposeType,
        long amountVnd,
        PaymentCurrency currency,
        PaymentProvider provider,
        PaymentOrderStatus status,
        string idempotencyKey,
        string requestFingerprint,
        int attemptCount,
        DateTime expiresAtUtc,
        DateTime? succeededAtUtc,
        DateTime? cancelledAtUtc,
        DateTime? expiredAtUtc,
        DateTime? failedAtUtc,
        PaymentReviewReasonCode? reviewReasonCode,
        string? reviewedByUserId,
        DateTime? reviewedAtUtc,
        string? reviewResolutionNote,
        DateTime createdAtUtc,
        DateTime updatedAtUtc,
        int version,
        int loadedVersion,
        IEnumerable<PaymentAttempt> attempts)
    {
        Id = id;
        PayerUserId = payerUserId;
        RoomId = roomId;
        PurposeType = purposeType;
        AmountVnd = amountVnd;
        Currency = currency;
        Provider = provider;
        Status = status;
        IdempotencyKey = idempotencyKey;
        RequestFingerprint = requestFingerprint;
        AttemptCount = attemptCount;
        ExpiresAtUtc = expiresAtUtc;
        SucceededAtUtc = succeededAtUtc;
        CancelledAtUtc = cancelledAtUtc;
        ExpiredAtUtc = expiredAtUtc;
        FailedAtUtc = failedAtUtc;
        ReviewReasonCode = reviewReasonCode;
        ReviewedByUserId = reviewedByUserId;
        ReviewedAtUtc = reviewedAtUtc;
        ReviewResolutionNote = reviewResolutionNote;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        Version = version;
        LoadedVersion = loadedVersion;
        _attempts.AddRange(attempts);
    }

    /// <summary>Creates a <c>RoomDeposit</c> order in <c>Created</c> with attempt #1 and a 15-minute hold (BR-PAY-01..07).</summary>
    public static PaymentOrder CreateRoomDeposit(
        string id,
        string payerUserId,
        string roomId,
        long amountVnd,
        PaymentProvider provider,
        string idempotencyKey,
        string requestFingerprint,
        string firstAttemptId,
        string launchTokenHash,
        DateTime launchTokenExpiresAtUtc,
        DateTime utcNow)
    {
        var validatedId = RequireHex(id, 32, "PaymentOrder Id");
        var validatedPayer = RequireNonEmpty(payerUserId, "PayerUserId is required.");
        var validatedRoom = RequireNonEmpty(roomId, "RoomId is required.");
        ValidateAmount(amountVnd);
        ValidateProvider(provider);
        var validatedKey = RequireIdempotencyKey(idempotencyKey);
        var validatedFingerprint = RequireHex(requestFingerprint, 64, "RequestFingerprint");

        var createdAtUtc = EnsureUtc(utcNow);
        var expiresAtUtc = createdAtUtc.AddMinutes(HoldDurationMinutes);
        var tokenExpiresAtUtc = EnsureUtc(launchTokenExpiresAtUtc);
        ValidateLaunchTokenExpiry(tokenExpiresAtUtc, createdAtUtc, expiresAtUtc);

        var firstAttempt = PaymentAttempt.CreateInitiated(
            firstAttemptId,
            validatedId,
            1,
            provider,
            launchTokenHash,
            tokenExpiresAtUtc,
            createdAtUtc);

        return new PaymentOrder(
            validatedId,
            validatedPayer,
            validatedRoom,
            PaymentPurposeType.RoomDeposit,
            amountVnd,
            PaymentCurrency.VND,
            provider,
            PaymentOrderStatus.Created,
            validatedKey,
            validatedFingerprint,
            attemptCount: 1,
            expiresAtUtc,
            succeededAtUtc: null,
            cancelledAtUtc: null,
            expiredAtUtc: null,
            failedAtUtc: null,
            reviewReasonCode: null,
            reviewedByUserId: null,
            reviewedAtUtc: null,
            reviewResolutionNote: null,
            createdAtUtc,
            updatedAtUtc: createdAtUtc,
            version: 1,
            loadedVersion: 1,
            attempts: [firstAttempt]);
    }

    /// <summary>Rebuilds an order from persisted columns and owned attempts, validating all aggregate invariants.</summary>
    public static PaymentOrder Rehydrate(
        string id,
        string payerUserId,
        string roomId,
        PaymentPurposeType purposeType,
        long amountVnd,
        PaymentCurrency currency,
        PaymentProvider provider,
        PaymentOrderStatus status,
        string idempotencyKey,
        string requestFingerprint,
        int attemptCount,
        DateTime expiresAtUtc,
        DateTime? succeededAtUtc,
        DateTime? cancelledAtUtc,
        DateTime? expiredAtUtc,
        DateTime? failedAtUtc,
        PaymentReviewReasonCode? reviewReasonCode,
        string? reviewedByUserId,
        DateTime? reviewedAtUtc,
        string? reviewResolutionNote,
        DateTime createdAtUtc,
        DateTime updatedAtUtc,
        int version,
        IEnumerable<PaymentAttempt> attempts)
    {
        var validatedId = RequireHex(id, 32, "PaymentOrder Id");
        var validatedPayer = RequireNonEmpty(payerUserId, "PayerUserId is required.");
        var validatedRoom = RequireNonEmpty(roomId, "RoomId is required.");
        ValidatePurposeType(purposeType);
        ValidateAmount(amountVnd);
        ValidateCurrency(currency);
        ValidateProvider(provider);
        ValidateStatus(status);
        var validatedKey = RequireIdempotencyKey(idempotencyKey);
        var validatedFingerprint = RequireHex(requestFingerprint, 64, "RequestFingerprint");
        ValidateAttemptCount(attemptCount);
        if (version < 1)
        {
            throw Validation("Payment order version must be at least 1.");
        }

        var normalizedCreatedAt = EnsureUtc(createdAtUtc);
        var normalizedUpdatedAt = EnsureUtc(updatedAtUtc);
        var normalizedExpiresAt = EnsureUtc(expiresAtUtc);
        if (normalizedExpiresAt != normalizedCreatedAt.AddMinutes(HoldDurationMinutes))
        {
            throw Validation("ExpiresAtUtc must equal CreatedAtUtc + 15 minutes.");
        }

        var normalizedSucceededAt = EnsureUtc(succeededAtUtc);
        var normalizedCancelledAt = EnsureUtc(cancelledAtUtc);
        var normalizedExpiredAt = EnsureUtc(expiredAtUtc);
        var normalizedFailedAt = EnsureUtc(failedAtUtc);
        ValidateReviewReasonCode(reviewReasonCode);
        var normalizedReviewer = NormalizeOptional(reviewedByUserId);
        var normalizedReviewedAt = EnsureUtc(reviewedAtUtc);
        var normalizedResolutionNote = NormalizeOptionalReviewNote(reviewResolutionNote);

        ValidateStatusInvariants(
            status,
            reviewReasonCode,
            normalizedReviewer,
            normalizedReviewedAt,
            normalizedResolutionNote,
            normalizedSucceededAt,
            normalizedCancelledAt,
            normalizedExpiredAt,
            normalizedFailedAt);

        var validatedAttempts = ValidateAttempts(validatedId, provider, attemptCount, attempts, status);

        return new PaymentOrder(
            validatedId,
            validatedPayer,
            validatedRoom,
            purposeType,
            amountVnd,
            currency,
            provider,
            status,
            validatedKey,
            validatedFingerprint,
            attemptCount,
            normalizedExpiresAt,
            normalizedSucceededAt,
            normalizedCancelledAt,
            normalizedExpiredAt,
            normalizedFailedAt,
            reviewReasonCode,
            normalizedReviewer,
            normalizedReviewedAt,
            normalizedResolutionNote,
            normalizedCreatedAt,
            normalizedUpdatedAt,
            version,
            loadedVersion: version,
            validatedAttempts);
    }

    /// <summary>
    /// Marks the attempt launched and advances <c>Created</c> to <c>Pending</c>. Reloading an already
    /// launched attempt while the order is <c>Pending</c> and unexpired returns <c>false</c> without a write (ADR-016).
    /// </summary>
    public bool MarkAttemptLaunched(string attemptId, DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);
        var attempt = FindAttemptOrThrow(attemptId);
        if (!IsActive(Status) || now >= ExpiresAtUtc)
        {
            throw InvalidState($"Payment order '{Id}' cannot launch attempt '{attemptId}' in status {Status}.");
        }

        if (attempt.Status == PaymentAttemptStatus.Launched)
        {
            if (Status == PaymentOrderStatus.Pending)
            {
                return false;
            }

            throw InvalidState($"Payment order '{Id}' cannot relaunch attempt '{attemptId}' in status {Status}.");
        }

        if (attempt.Status != PaymentAttemptStatus.Initiated)
        {
            throw InvalidState($"Payment attempt '{attemptId}' cannot launch from status {attempt.Status}.");
        }

        attempt.MarkLaunched(now);
        if (Status == PaymentOrderStatus.Created)
        {
            Status = PaymentOrderStatus.Pending;
        }

        UpdatedAtUtc = now;
        Version++;
        return true;
    }

    /// <summary>Creates the next <c>Initiated</c> attempt (max 3) and advances <c>Created</c> to <c>Pending</c> (BR-PAY-07).</summary>
    public PaymentAttempt CreateNextAttempt(
        string attemptId,
        string launchTokenHash,
        DateTime launchTokenExpiresAtUtc,
        DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);
        if (!IsActive(Status) || now >= ExpiresAtUtc)
        {
            throw InvalidState($"Payment order '{Id}' cannot create a new attempt in status {Status}.");
        }

        if (AttemptCount >= MaxAttemptCount)
        {
            throw new PaymentConflictException(
                $"Payment order '{Id}' already has the maximum of {MaxAttemptCount} attempts.",
                PaymentAttemptLimitReached);
        }

        var validatedAttemptId = RequireHex(attemptId, 32, "PaymentAttempt Id");
        if (_attempts.Any(a => string.Equals(a.Id, validatedAttemptId, StringComparison.Ordinal)))
        {
            throw Validation("PaymentAttempt Id must be unique within the order.");
        }

        var tokenExpiresAtUtc = EnsureUtc(launchTokenExpiresAtUtc);
        ValidateLaunchTokenExpiry(tokenExpiresAtUtc, now, ExpiresAtUtc);

        var nextAttemptNumber = AttemptCount + 1;
        var attempt = PaymentAttempt.CreateInitiated(
            validatedAttemptId,
            Id,
            nextAttemptNumber,
            Provider,
            launchTokenHash,
            tokenExpiresAtUtc,
            now);

        _attempts.Add(attempt);
        AttemptCount = nextAttemptNumber;
        if (Status == PaymentOrderStatus.Created)
        {
            Status = PaymentOrderStatus.Pending;
        }

        UpdatedAtUtc = now;
        Version++;
        return attempt;
    }

    /// <summary>Applies verified success: matched attempt <c>Succeeded</c>, other open attempts <c>Expired</c> (BR-PAY-10).</summary>
    public void ApplyVerifiedSuccess(
        string attemptId,
        string providerTransactionRef,
        string? providerInternalOrderId,
        DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);
        if (!IsActive(Status))
        {
            throw InvalidState($"Payment order '{Id}' cannot succeed from status {Status}.");
        }

        var attempt = FindAttemptOrThrow(attemptId);
        if (!IsOpenAttempt(attempt.Status))
        {
            throw InvalidState($"Payment attempt '{attemptId}' cannot succeed from status {attempt.Status}.");
        }

        if (string.IsNullOrWhiteSpace(providerTransactionRef))
        {
            throw Validation("ProviderTransactionRef is required for a verified success.");
        }

        attempt.MarkSucceeded(providerTransactionRef, providerInternalOrderId, now);
        ExpireOpenAttempts(now);
        Status = PaymentOrderStatus.Succeeded;
        SucceededAtUtc ??= now;
        UpdatedAtUtc = now;
        Version++;
    }

    /// <summary>
    /// Records a verified terminal provider failure for one attempt. Non-final attempts fail only the
    /// attempt and leave the order/hold untouched; the final attempt (#3) fails the order (BR-PAY-07).
    /// </summary>
    public void RecordAttemptTerminalFailure(
        string attemptId,
        string? normalizedFailureCode,
        DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);
        if (!IsActive(Status))
        {
            throw InvalidState($"Payment order '{Id}' cannot record an attempt failure from status {Status}.");
        }

        var attempt = FindAttemptOrThrow(attemptId);
        if (!IsOpenAttempt(attempt.Status))
        {
            throw InvalidState($"Payment attempt '{attemptId}' cannot fail from status {attempt.Status}.");
        }

        attempt.MarkFailed(normalizedFailureCode, now);
        if (attempt.AttemptNumber < MaxAttemptCount)
        {
            return;
        }

        ExpireOpenAttempts(now);
        Status = PaymentOrderStatus.Failed;
        FailedAtUtc = now;
        UpdatedAtUtc = now;
        Version++;
    }

    /// <summary>Records a verified terminal failure for the order itself and releases the hold (BR-PAY-07).</summary>
    public void RecordOrderTerminalFailure(
        string? matchedAttemptId,
        string? normalizedFailureCode,
        DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);
        if (!IsActive(Status))
        {
            throw InvalidState($"Payment order '{Id}' cannot record an order failure from status {Status}.");
        }

        PaymentAttempt? matchedAttempt = null;
        if (matchedAttemptId is not null)
        {
            if (string.IsNullOrWhiteSpace(matchedAttemptId))
            {
                throw InvalidState($"Matched payment attempt id '{matchedAttemptId}' is not valid for order '{Id}'.");
            }

            var normalizedAttemptId = matchedAttemptId.Trim();
            matchedAttempt = _attempts.FirstOrDefault(a => string.Equals(a.Id, normalizedAttemptId, StringComparison.Ordinal))
                ?? throw InvalidState($"Matched payment attempt '{normalizedAttemptId}' does not exist on order '{Id}'.");
            if (!IsOpenAttempt(matchedAttempt.Status))
            {
                throw InvalidState($"Payment attempt '{normalizedAttemptId}' cannot fail from status {matchedAttempt.Status}.");
            }
        }

        matchedAttempt?.MarkFailed(normalizedFailureCode, now);
        ExpireOpenAttempts(now);
        Status = PaymentOrderStatus.Failed;
        FailedAtUtc = now;
        UpdatedAtUtc = now;
        Version++;
    }

    public void Cancel(DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);
        if (!IsActive(Status))
        {
            throw InvalidState($"Payment order '{Id}' cannot be cancelled from status {Status}.");
        }

        Status = PaymentOrderStatus.Cancelled;
        CancelledAtUtc = now;
        ExpireOpenAttempts(now);
        UpdatedAtUtc = now;
        Version++;
    }

    public void Expire(DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);
        if (!IsActive(Status) || now < ExpiresAtUtc)
        {
            throw InvalidState($"Payment order '{Id}' cannot expire in status {Status} before {ExpiresAtUtc:O}.");
        }

        Status = PaymentOrderStatus.Expired;
        ExpiredAtUtc = now;
        ExpireOpenAttempts(now);
        UpdatedAtUtc = now;
        Version++;
    }

    /// <summary>
    /// Flags the order for Admin review. From <c>Succeeded</c> this is allowed only for
    /// <see cref="PaymentReviewReasonCode.TransactionVoid"/> and retains <c>SucceededAtUtc</c> and attempts (BR-PAY-11).
    /// </summary>
    public void FlagRequiresReview(PaymentReviewReasonCode reason, DateTime utcNow)
    {
        if (!Enum.IsDefined(reason))
        {
            throw Validation("Unsupported payment review reason code.");
        }

        var allowed = Status switch
        {
            PaymentOrderStatus.Created
                or PaymentOrderStatus.Pending
                or PaymentOrderStatus.Expired
                or PaymentOrderStatus.Cancelled
                or PaymentOrderStatus.Failed => true,
            PaymentOrderStatus.Succeeded => reason == PaymentReviewReasonCode.TransactionVoid,
            _ => false
        };

        if (!allowed)
        {
            throw InvalidState($"Payment order '{Id}' in status {Status} cannot be flagged for review with reason {reason}.");
        }

        var now = EnsureUtc(utcNow);
        Status = PaymentOrderStatus.RequiresReview;
        ReviewReasonCode = reason;
        // A new review cycle is unresolved; audit logs retain the previous resolution history.
        ReviewedByUserId = null;
        ReviewedAtUtc = null;
        ReviewResolutionNote = null;
        UpdatedAtUtc = now;
        Version++;
    }

    /// <summary>
    /// Admin <c>ConfirmSucceeded</c> resolution: requires a non-<c>TransactionVoid</c> review and marks the
    /// matched attempt <c>Succeeded</c> even from <c>Expired</c>/<c>Failed</c> (BR-PAY-14).
    /// </summary>
    public void ConfirmReviewSucceeded(
        string matchedAttemptId,
        string? providerTransactionRef,
        string adminUserId,
        string? note,
        DateTime utcNow)
    {
        if (Status != PaymentOrderStatus.RequiresReview || ReviewReasonCode == PaymentReviewReasonCode.TransactionVoid)
        {
            throw InvalidState(
                $"Payment order '{Id}' cannot confirm review success from status {Status} and reason {ReviewReasonCode}.");
        }

        var validatedAdminId = RequireNonEmpty(adminUserId, "Admin user id is required for ConfirmSucceeded.");
        var normalizedNote = NormalizeOptionalReviewNote(note);
        var attempt = FindAttemptOrThrow(matchedAttemptId);
        if (attempt.Status is not (PaymentAttemptStatus.Initiated
            or PaymentAttemptStatus.Launched
            or PaymentAttemptStatus.Expired
            or PaymentAttemptStatus.Failed))
        {
            throw InvalidState($"Payment attempt '{attempt.Id}' cannot be confirmed as succeeded from status {attempt.Status}.");
        }

        var now = EnsureUtc(utcNow);
        attempt.MarkSucceededFromReview(providerTransactionRef, providerInternalOrderId: null, now);
        ExpireOpenAttempts(now);
        Status = PaymentOrderStatus.Succeeded;
        SucceededAtUtc ??= now;
        ReviewedByUserId = validatedAdminId;
        ReviewedAtUtc = now;
        ReviewResolutionNote = normalizedNote;
        UpdatedAtUtc = now;
        Version++;
    }

    /// <summary>Admin <c>ResolveOffline</c> resolution with a trimmed 5–500 note; attempts stay unchanged (BR-PAY-14).</summary>
    public void ResolveReviewOffline(string adminUserId, string note, DateTime utcNow)
    {
        if (Status != PaymentOrderStatus.RequiresReview)
        {
            throw InvalidState($"Payment order '{Id}' cannot resolve review offline from status {Status}.");
        }

        var validatedAdminId = RequireNonEmpty(adminUserId, "Admin user id is required for ResolveOffline.");
        var trimmedNote = note?.Trim();
        if (string.IsNullOrEmpty(trimmedNote) ||
            trimmedNote.Length < OfflineResolutionNoteMinLength ||
            trimmedNote.Length > ReviewNoteMaxLength)
        {
            throw Validation(
                $"ResolveOffline note must be {OfflineResolutionNoteMinLength}..{ReviewNoteMaxLength} characters after trim.");
        }

        var now = EnsureUtc(utcNow);
        Status = PaymentOrderStatus.ResolvedOffline;
        ReviewedByUserId = validatedAdminId;
        ReviewedAtUtc = now;
        ReviewResolutionNote = trimmedNote;
        UpdatedAtUtc = now;
        Version++;
    }

    /// <summary>Called by the repository after a successful INSERT/UPDATE so the next save compares against stored Version.</summary>
    public void MarkPersisted()
    {
        LoadedVersion = Version;
    }

    private PaymentAttempt FindAttemptOrThrow(string? attemptId)
    {
        if (string.IsNullOrWhiteSpace(attemptId))
        {
            throw InvalidState($"Payment attempt id is required on order '{Id}'.");
        }

        var normalizedAttemptId = attemptId.Trim();
        return _attempts.FirstOrDefault(a => string.Equals(a.Id, normalizedAttemptId, StringComparison.Ordinal))
            ?? throw InvalidState($"Payment attempt '{normalizedAttemptId}' does not exist on order '{Id}'.");
    }

    private void ExpireOpenAttempts(DateTime utcNow)
    {
        foreach (var attempt in _attempts)
        {
            if (IsOpenAttempt(attempt.Status))
            {
                attempt.MarkExpired(utcNow);
            }
        }
    }

    private static void ValidateStatusInvariants(
        PaymentOrderStatus status,
        PaymentReviewReasonCode? reviewReasonCode,
        string? reviewedByUserId,
        DateTime? reviewedAtUtc,
        string? reviewResolutionNote,
        DateTime? succeededAtUtc,
        DateTime? cancelledAtUtc,
        DateTime? expiredAtUtc,
        DateTime? failedAtUtc)
    {
        switch (status)
        {
            case PaymentOrderStatus.Created:
            case PaymentOrderStatus.Pending:
                if (succeededAtUtc is not null ||
                    cancelledAtUtc is not null ||
                    expiredAtUtc is not null ||
                    failedAtUtc is not null)
                {
                    throw Validation("Active payment order cannot have terminal timestamps.");
                }

                EnsureNoReviewMetadata(
                    status,
                    reviewReasonCode,
                    reviewedByUserId,
                    reviewedAtUtc,
                    reviewResolutionNote);
                break;

            case PaymentOrderStatus.Failed:
                EnsureOnlyTerminalTimestamp(status, succeededAtUtc, cancelledAtUtc, expiredAtUtc, failedAtUtc);
                EnsureNoReviewMetadata(status, reviewReasonCode, reviewedByUserId, reviewedAtUtc, reviewResolutionNote);
                break;

            case PaymentOrderStatus.Cancelled:
                EnsureOnlyTerminalTimestamp(status, succeededAtUtc, cancelledAtUtc, expiredAtUtc, failedAtUtc);
                EnsureNoReviewMetadata(status, reviewReasonCode, reviewedByUserId, reviewedAtUtc, reviewResolutionNote);
                break;

            case PaymentOrderStatus.Expired:
                EnsureOnlyTerminalTimestamp(status, succeededAtUtc, cancelledAtUtc, expiredAtUtc, failedAtUtc);
                EnsureNoReviewMetadata(status, reviewReasonCode, reviewedByUserId, reviewedAtUtc, reviewResolutionNote);
                break;

            case PaymentOrderStatus.RequiresReview:
                if (reviewReasonCode is null)
                {
                    throw Validation("RequiresReview payment order must have a ReviewReasonCode.");
                }

                if (reviewedByUserId is not null || reviewedAtUtc is not null || reviewResolutionNote is not null)
                {
                    throw Validation("RequiresReview payment order cannot have review resolution metadata.");
                }

                break;

            case PaymentOrderStatus.ResolvedOffline:
                if (reviewReasonCode is null)
                {
                    throw Validation("ResolvedOffline payment order must retain its ReviewReasonCode.");
                }

                if (reviewedByUserId is null || reviewedAtUtc is null)
                {
                    throw Validation("ResolvedOffline payment order must record ReviewedByUserId and ReviewedAtUtc.");
                }

                if (reviewResolutionNote is null || reviewResolutionNote.Length < OfflineResolutionNoteMinLength)
                {
                    throw Validation(
                        $"ResolvedOffline payment order requires a review resolution note of {OfflineResolutionNoteMinLength}..{ReviewNoteMaxLength} characters.");
                }

                break;

            case PaymentOrderStatus.Succeeded:
                if (succeededAtUtc is null)
                {
                    throw Validation("Succeeded payment order must have SucceededAtUtc.");
                }

                if ((reviewedByUserId is null) != (reviewedAtUtc is null))
                {
                    throw Validation("ReviewedByUserId and ReviewedAtUtc must be set together.");
                }

                if (reviewedByUserId is not null)
                {
                    if (reviewReasonCode is null)
                    {
                        throw Validation("Reviewed success must retain its ReviewReasonCode.");
                    }
                }
                else if (reviewReasonCode is not null || reviewResolutionNote is not null)
                {
                    throw Validation("Succeeded payment order without review resolution cannot carry review metadata.");
                }

                break;

            default:
                throw Validation("Unsupported payment order status.");
        }
    }

    private static void EnsureNoReviewMetadata(
        PaymentOrderStatus status,
        PaymentReviewReasonCode? reviewReasonCode,
        string? reviewedByUserId,
        DateTime? reviewedAtUtc,
        string? reviewResolutionNote)
    {
        if (reviewReasonCode is not null ||
            reviewedByUserId is not null ||
            reviewedAtUtc is not null ||
            reviewResolutionNote is not null)
        {
            throw Validation($"{status} payment order cannot carry review metadata.");
        }
    }

    private static void EnsureOnlyTerminalTimestamp(
        PaymentOrderStatus status,
        DateTime? succeededAtUtc,
        DateTime? cancelledAtUtc,
        DateTime? expiredAtUtc,
        DateTime? failedAtUtc)
    {
        var expectedTimestamp = status switch
        {
            PaymentOrderStatus.Succeeded => succeededAtUtc,
            PaymentOrderStatus.Cancelled => cancelledAtUtc,
            PaymentOrderStatus.Expired => expiredAtUtc,
            PaymentOrderStatus.Failed => failedAtUtc,
            _ => null
        };
        if (expectedTimestamp is null)
        {
            throw Validation($"{status} payment order must have its terminal timestamp.");
        }

        var timestampCount = (succeededAtUtc is not null ? 1 : 0) +
                             (cancelledAtUtc is not null ? 1 : 0) +
                             (expiredAtUtc is not null ? 1 : 0) +
                             (failedAtUtc is not null ? 1 : 0);
        if (timestampCount != 1)
        {
            throw Validation($"{status} payment order cannot carry other terminal timestamps.");
        }
    }

    private static List<PaymentAttempt> ValidateAttempts(
        string orderId,
        PaymentProvider provider,
        int attemptCount,
        IEnumerable<PaymentAttempt>? attempts,
        PaymentOrderStatus status)
    {
        if (attempts is null)
        {
            throw Validation("Attempts collection is required.");
        }

        var list = attempts.ToList();
        if (list.Count != attemptCount)
        {
            throw Validation($"Payment order must own exactly {attemptCount} attempts.");
        }

        if (list.Any(a => a is null))
        {
            throw Validation("Attempts cannot contain null entries.");
        }

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var seenNumbers = new HashSet<int>();
        foreach (var attempt in list)
        {
            if (!string.Equals(attempt.PaymentOrderId, orderId, StringComparison.Ordinal))
            {
                throw Validation($"Attempt '{attempt.Id}' must belong to payment order '{orderId}'.");
            }

            if (attempt.Provider != provider)
            {
                throw Validation($"Attempt '{attempt.Id}' must use the order provider '{provider}'.");
            }

            if (!seenIds.Add(attempt.Id))
            {
                throw Validation($"Duplicate payment attempt id '{attempt.Id}'.");
            }

            if (!seenNumbers.Add(attempt.AttemptNumber) || attempt.AttemptNumber < 1 || attempt.AttemptNumber > attemptCount)
            {
                throw Validation($"Attempt numbers must be unique within 1..{attemptCount}.");
            }
        }

        var openAttemptCount = list.Count(a => IsOpenAttempt(a.Status));
        var succeededAttemptCount = list.Count(a => a.Status == PaymentAttemptStatus.Succeeded);
        if (succeededAttemptCount > 1)
        {
            throw Validation("A payment order can have at most one Succeeded attempt.");
        }

        if (status == PaymentOrderStatus.Succeeded)
        {
            if (succeededAttemptCount != 1 || openAttemptCount != 0)
            {
                throw Validation("Succeeded payment order must have one Succeeded attempt and no open attempts.");
            }
        }
        else if (status is PaymentOrderStatus.Failed or PaymentOrderStatus.Cancelled or PaymentOrderStatus.Expired)
        {
            if (openAttemptCount != 0)
            {
                throw Validation($"{status} payment order cannot have open attempts.");
            }
        }
        else if ((status is PaymentOrderStatus.Created or PaymentOrderStatus.Pending) && succeededAttemptCount > 0)
        {
            throw Validation("Active payment order cannot have a Succeeded attempt.");
        }

        return list;
    }

    private static void ValidatePurposeType(PaymentPurposeType purposeType)
    {
        if (!Enum.IsDefined(purposeType))
        {
            throw Validation("Unsupported payment purpose type.");
        }
    }

    private static void ValidateAmount(long amountVnd)
    {
        if (amountVnd <= 0)
        {
            throw Validation("AmountVnd must be greater than 0.");
        }
    }

    private static void ValidateCurrency(PaymentCurrency currency)
    {
        if (!Enum.IsDefined(currency))
        {
            throw Validation("Unsupported payment currency.");
        }
    }

    private static void ValidateProvider(PaymentProvider provider)
    {
        if (!Enum.IsDefined(provider))
        {
            throw Validation("Unsupported payment provider.");
        }
    }

    private static void ValidateStatus(PaymentOrderStatus status)
    {
        if (!Enum.IsDefined(status))
        {
            throw Validation("Unsupported payment order status.");
        }
    }

    private static void ValidateAttemptCount(int attemptCount)
    {
        if (attemptCount is < 1 or > MaxAttemptCount)
        {
            throw Validation($"AttemptCount must be between 1 and {MaxAttemptCount}.");
        }
    }

    private static void ValidateReviewReasonCode(PaymentReviewReasonCode? reviewReasonCode)
    {
        if (reviewReasonCode.HasValue && !Enum.IsDefined(reviewReasonCode.Value))
        {
            throw Validation("Unsupported payment review reason code.");
        }
    }

    private static void ValidateLaunchTokenExpiry(
        DateTime launchTokenExpiresAtUtc,
        DateTime utcNow,
        DateTime orderExpiresAtUtc)
    {
        if (launchTokenExpiresAtUtc < utcNow || launchTokenExpiresAtUtc > orderExpiresAtUtc)
        {
            throw Validation("LaunchTokenExpiresAtUtc must be between utcNow and the order expiry.");
        }
    }

    private static bool IsActive(PaymentOrderStatus status) =>
        status is PaymentOrderStatus.Created or PaymentOrderStatus.Pending;

    private static bool IsOpenAttempt(PaymentAttemptStatus status) =>
        status is PaymentAttemptStatus.Initiated or PaymentAttemptStatus.Launched;

    private static string RequireIdempotencyKey(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > IdempotencyKeyMaxLength)
        {
            throw Validation($"IdempotencyKey must be 1..{IdempotencyKeyMaxLength} characters after trim.");
        }

        return trimmed;
    }

    private static string RequireNonEmpty(string? value, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw Validation(message);
        }

        return value.Trim();
    }

    private static string RequireHex(string? value, int length, string fieldName)
    {
        if (value is null || value.Length != length || !value.All(IsLowerHex))
        {
            throw Validation($"{fieldName} must be {length} lowercase hex characters.");
        }

        return value;
    }

    private static bool IsLowerHex(char character) =>
        character is >= '0' and <= '9' or >= 'a' and <= 'f';

    private static string? NormalizeOptionalReviewNote(string? note)
    {
        var trimmed = NormalizeOptional(note);
        if (trimmed is not null && trimmed.Length > ReviewNoteMaxLength)
        {
            throw Validation($"ReviewResolutionNote must not exceed {ReviewNoteMaxLength} characters.");
        }

        return trimmed;
    }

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

    private static DomainValidationException Validation(string message) =>
        new(message, ValidationFailed);

    private static PaymentConflictException InvalidState(string message) =>
        new(message, PaymentInvalidState);
}
