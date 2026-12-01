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
    public string Id { get; }
    public Guid SavedSearchId { get; }
    public Guid UserId { get; }
    public string RoomId { get; }
    public string NormalizedRoomId { get; }
    public DateOnly BusinessDate { get; }
    public DateTimeOffset MatchedAtUtc { get; }
    public AlertDispatchStatus DispatchStatus { get; private set; }
    public DateTimeOffset? DispatchedAtUtc { get; private set; }
    public string? FailureReason { get; private set; }

    private SavedSearchAlertRecord(
        string id,
        Guid savedSearchId,
        Guid userId,
        string roomId,
        string normalizedRoomId,
        DateOnly businessDate,
        DateTimeOffset matchedAtUtc,
        AlertDispatchStatus dispatchStatus,
        DateTimeOffset? dispatchedAtUtc,
        string? failureReason)
    {
        Id = id;
        SavedSearchId = savedSearchId;
        UserId = userId;
        RoomId = roomId;
        NormalizedRoomId = normalizedRoomId;
        BusinessDate = businessDate;
        MatchedAtUtc = matchedAtUtc;
        DispatchStatus = dispatchStatus;
        DispatchedAtUtc = dispatchedAtUtc;
        FailureReason = failureReason;
    }

    public static SavedSearchAlertRecord CreatePending(
        Guid savedSearchId,
        Guid userId,
        string roomId,
        DateTimeOffset matchedAtUtc)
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
            dispatchedAtUtc: null,
            failureReason: null);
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
        string? failureReason)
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
            dispatchedAtUtc,
            failureReason);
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

    public void MarkSent(DateTimeOffset dispatchedAtUtc)
    {
        DispatchStatus = AlertDispatchStatus.Sent;
        DispatchedAtUtc = dispatchedAtUtc;
        FailureReason = null;
    }

    public void MarkFailed(string reason, DateTimeOffset failedAtUtc)
    {
        DispatchStatus = AlertDispatchStatus.Failed;
        DispatchedAtUtc = failedAtUtc;
        FailureReason = string.IsNullOrWhiteSpace(reason) ? "Unknown delivery failure." : reason.Trim();
    }

    private static string BuildIdFromNormalized(Guid savedSearchId, string normalizedRoomId) =>
        $"{savedSearchId:D}:{normalizedRoomId}";
}
