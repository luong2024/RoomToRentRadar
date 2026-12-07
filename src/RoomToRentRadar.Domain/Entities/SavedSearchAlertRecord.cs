namespace RoomToRentRadar.Domain.Entities;

using RoomToRentRadar.Domain.Common;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

/// <summary>
/// Represents a deduplicated alert record for a specific (SavedSearch, Room) match.
/// Deterministic Id prevents duplicate alerts for the same listing and saved search.
/// </summary>
public sealed class SavedSearchAlertRecord
{
    public const int MaxRetryAttempts = 3;

    public string Id { get; }
    public Guid SavedSearchId { get; }
    public Guid UserId { get; }
    public string RoomId { get; }
    public string NormalizedRoomId { get; }
    public DateOnly BusinessDate { get; }
    public DateTimeOffset MatchedAtUtc { get; }
    public AlertDispatchStatus DispatchStatus { get; private set; }
    public bool QuotaConsumed { get; private set; }
    public DateTimeOffset? DispatchedAtUtc { get; private set; }
    public string? FailureReason { get; private set; }
    public int RetryCount { get; private set; }
    public DateTimeOffset? NextRetryAtUtc { get; private set; }
    public bool IsTransientFailure { get; private set; }
    public string? ConcurrencyToken { get; set; }

    private SavedSearchAlertRecord(
        string id,
        Guid savedSearchId,
        Guid userId,
        string roomId,
        string normalizedRoomId,
        DateOnly businessDate,
        DateTimeOffset matchedAtUtc,
        AlertDispatchStatus dispatchStatus,
        bool quotaConsumed,
        DateTimeOffset? dispatchedAtUtc,
        string? failureReason,
        int retryCount,
        DateTimeOffset? nextRetryAtUtc,
        bool isTransientFailure,
        string? concurrencyToken)
    {
        Id = id;
        SavedSearchId = savedSearchId;
        UserId = userId;
        RoomId = roomId;
        NormalizedRoomId = normalizedRoomId;
        BusinessDate = businessDate;
        MatchedAtUtc = matchedAtUtc;
        DispatchStatus = dispatchStatus;
        QuotaConsumed = quotaConsumed;
        DispatchedAtUtc = dispatchedAtUtc;
        FailureReason = failureReason;
        RetryCount = retryCount;
        NextRetryAtUtc = nextRetryAtUtc;
        IsTransientFailure = isTransientFailure;
        ConcurrencyToken = concurrencyToken;
    }

    public static SavedSearchAlertRecord CreateReserved(
        Guid savedSearchId,
        Guid userId,
        string roomId,
        DateTimeOffset matchedAtUtc) =>
        CreateInternal(savedSearchId, userId, roomId, matchedAtUtc, quotaConsumed: false);

    public static SavedSearchAlertRecord CreatePending(
        Guid savedSearchId,
        Guid userId,
        string roomId,
        DateTimeOffset matchedAtUtc) =>
        CreateInternal(savedSearchId, userId, roomId, matchedAtUtc, quotaConsumed: true);

    private static SavedSearchAlertRecord CreateInternal(
        Guid savedSearchId,
        Guid userId,
        string roomId,
        DateTimeOffset matchedAtUtc,
        bool quotaConsumed)
    {
        if (savedSearchId == Guid.Empty)
        {
            throw new InvalidSavedSearchException("SavedSearchId cannot be empty.");
        }

        if (userId == Guid.Empty)
        {
            throw new InvalidSavedSearchException("UserId cannot be empty.");
        }

        if (!FavouriteRoom.TryValidateRoomId(roomId, out var trimmedRoomId, out var error))
        {
            throw new InvalidSavedSearchException(error ?? "RoomId is invalid.");
        }

        var normalizedRoomId = trimmedRoomId.ToLowerInvariant();
        var id = BuildIdFromNormalized(savedSearchId, normalizedRoomId);
        var businessDate = BusinessTime.ToBusinessDate(matchedAtUtc);

        return new SavedSearchAlertRecord(
            id,
            savedSearchId,
            userId,
            trimmedRoomId,
            normalizedRoomId,
            businessDate,
            matchedAtUtc,
            AlertDispatchStatus.Pending,
            quotaConsumed,
            dispatchedAtUtc: null,
            failureReason: null,
            retryCount: 0,
            nextRetryAtUtc: null,
            isTransientFailure: false,
            concurrencyToken: null);
    }

    public static SavedSearchAlertRecord Rehydrate(
        string id,
        Guid savedSearchId,
        Guid userId,
        string roomId,
        DateOnly businessDate,
        DateTimeOffset matchedAtUtc,
        AlertDispatchStatus dispatchStatus,
        DateTimeOffset? dispatchedAtUtc,
        string? failureReason,
        bool quotaConsumed = true,
        string? concurrencyToken = null,
        int retryCount = 0,
        DateTimeOffset? nextRetryAtUtc = null,
        bool isTransientFailure = false)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new InvalidSavedSearchException("Alert record Id is required.");
        }

        if (savedSearchId == Guid.Empty)
        {
            throw new InvalidSavedSearchException("SavedSearchId cannot be empty.");
        }

        if (userId == Guid.Empty)
        {
            throw new InvalidSavedSearchException("UserId cannot be empty.");
        }

        if (!FavouriteRoom.TryValidateRoomId(roomId, out var trimmedRoomId, out var error))
        {
            throw new InvalidSavedSearchException(error ?? "RoomId is invalid.");
        }

        return new SavedSearchAlertRecord(
            id,
            savedSearchId,
            userId,
            trimmedRoomId,
            trimmedRoomId.ToLowerInvariant(),
            businessDate,
            matchedAtUtc,
            dispatchStatus,
            quotaConsumed,
            dispatchedAtUtc,
            failureReason,
            Math.Max(0, retryCount),
            nextRetryAtUtc,
            isTransientFailure,
            concurrencyToken);
    }

    public void MarkQuotaConsumed()
    {
        QuotaConsumed = true;
    }

    public static string BuildId(Guid savedSearchId, string roomId)
    {
        if (savedSearchId == Guid.Empty)
        {
            throw new InvalidSavedSearchException("SavedSearchId cannot be empty.");
        }

        if (!FavouriteRoom.TryValidateRoomId(roomId, out var trimmedRoomId, out var error))
        {
            throw new InvalidSavedSearchException(error ?? "RoomId is invalid.");
        }

        return BuildIdFromNormalized(savedSearchId, trimmedRoomId.ToLowerInvariant());
    }

    public bool CanClaimForDispatch(DateTimeOffset nowUtc, DateTimeOffset staleClaimBeforeUtc, bool includeSimulated)
    {
        if (!QuotaConsumed)
        {
            return false;
        }

        return DispatchStatus switch
        {
            AlertDispatchStatus.Pending => true,
            AlertDispatchStatus.Simulated => includeSimulated,
            AlertDispatchStatus.Dispatching => !DispatchedAtUtc.HasValue || DispatchedAtUtc.Value < staleClaimBeforeUtc,
            AlertDispatchStatus.Failed => IsTransientFailure
                && RetryCount < MaxRetryAttempts
                && (!NextRetryAtUtc.HasValue || NextRetryAtUtc.Value <= nowUtc),
            _ => false
        };
    }

    public void MarkDispatching(DateTimeOffset claimedAtUtc)
    {
        DispatchStatus = AlertDispatchStatus.Dispatching;
        DispatchedAtUtc = claimedAtUtc;
        FailureReason = null;
    }

    public void MarkSent(DateTimeOffset dispatchedAtUtc)
    {
        DispatchStatus = AlertDispatchStatus.Sent;
        DispatchedAtUtc = dispatchedAtUtc;
        FailureReason = null;
        IsTransientFailure = false;
        NextRetryAtUtc = null;
    }

    public void MarkSimulated(DateTimeOffset simulatedAtUtc)
    {
        DispatchStatus = AlertDispatchStatus.Simulated;
        DispatchedAtUtc = simulatedAtUtc;
        FailureReason = null;
        IsTransientFailure = false;
        NextRetryAtUtc = null;
    }

    public void MarkTransientFailed(string reason, DateTimeOffset failedAtUtc)
    {
        RetryCount++;
        DispatchStatus = AlertDispatchStatus.Failed;
        DispatchedAtUtc = failedAtUtc;
        FailureReason = string.IsNullOrWhiteSpace(reason) ? "Transient delivery failure." : reason.Trim();

        if (RetryCount < MaxRetryAttempts)
        {
            IsTransientFailure = true;
            // Bounded exponential backoff: 1 min -> 5 min -> 15 min
            var delayMinutes = RetryCount switch
            {
                1 => 1,
                2 => 5,
                _ => 15
            };
            NextRetryAtUtc = failedAtUtc.AddMinutes(delayMinutes);
        }
        else
        {
            // Retry budget exhausted: transition to permanent failure (no infinite retries).
            IsTransientFailure = false;
            NextRetryAtUtc = null;
        }
    }

    public void MarkFailed(string reason, DateTimeOffset failedAtUtc)
    {
        DispatchStatus = AlertDispatchStatus.Failed;
        DispatchedAtUtc = failedAtUtc;
        FailureReason = string.IsNullOrWhiteSpace(reason) ? "Unknown delivery failure." : reason.Trim();
        IsTransientFailure = false;
        NextRetryAtUtc = null;
    }

    private static string BuildIdFromNormalized(Guid savedSearchId, string normalizedRoomId) =>
        $"{savedSearchId:D}:{normalizedRoomId}";
}
