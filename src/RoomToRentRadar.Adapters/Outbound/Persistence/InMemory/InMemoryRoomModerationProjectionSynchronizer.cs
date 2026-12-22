using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;

/// <summary>
/// Optional in-memory listing projection sink used when an in-memory host or test factory
/// maintains a separate <see cref="RoomListing"/> read projection alongside <see cref="InMemoryRoomRepository"/>.
/// </summary>
public interface IInMemoryRoomListingProjectionSink
{
    Task UpsertAsync(RoomListing listing, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> HideAsync(string roomId, CancellationToken cancellationToken = default);

    Task UpsertAsync(RoomListing listing, long projectionVersion, CancellationToken cancellationToken = default) =>
        UpsertAsync(listing, cancellationToken);

    Task<IReadOnlyList<string>> HideAsync(string roomId, long? maximumProjectionVersion, CancellationToken cancellationToken = default) =>
        HideAsync(roomId, cancellationToken);

    Task<IReadOnlyList<string>> HideRemovedAsync(
        string roomId,
        string? campusId,
        long projectionVersion,
        CancellationToken cancellationToken = default) =>
        HideAsync(roomId, projectionVersion, cancellationToken);
}

public sealed class InMemoryRoomModerationProjectionSynchronizer : IRoomModerationProjectionSynchronizer
{
    private readonly InMemoryRoomRepository _roomRepository;
    private readonly IInMemoryRoomListingProjectionSink? _projectionSink;

    public InMemoryRoomModerationProjectionSynchronizer(
        InMemoryRoomRepository roomRepository,
        IInMemoryRoomListingProjectionSink? projectionSink = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _projectionSink = projectionSink;
    }

    public async Task<IReadOnlyList<string>> PublishApprovedAsync(
        Room room,
        Guid? syncId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        // Version/intent guard: do not publish a stale approval snapshot if the room
        // has been concurrently updated back to Pending by a landlord.
        var current = _roomRepository.GetSnapshotById(room.Id);
        if (current is null ||
            current.IsRemoved ||
            _roomRepository.IsRemovedTombstone(current.Id) ||
            !current.IsDisplayable ||
            current.ModerationStatus != ModerationStatus.Approved ||
            (syncId.HasValue && current.PendingSyncId != syncId.Value))
        {
            return Array.Empty<string>();
        }

        var sequence = _roomRepository.GetOrAllocateSyncSequence(current.Id, syncId);
        if (_projectionSink is not null && RoomListing.TryCreateFromRoom(current) is { } listing)
        {
            await _projectionSink.UpsertAsync(listing, sequence, cancellationToken);
        }

        if (!_roomRepository.TryStampProjectionVersion(current.Id, syncId, sequence))
        {
            var latest = _roomRepository.GetSnapshotById(current.Id);
            if (latest is null || !latest.IsDisplayable || latest.ModerationStatus != ModerationStatus.Approved)
            {
                if (_projectionSink is not null)
                {
                    if (latest?.ModerationStatus == ModerationStatus.Removed || _roomRepository.IsRemovedTombstone(current.Id))
                    {
                        await _projectionSink.HideRemovedAsync(
                            current.Id,
                            latest?.CampusId ?? current.CampusId,
                            sequence,
                            cancellationToken);
                    }
                    else
                    {
                        await _projectionSink.HideAsync(current.Id, sequence, cancellationToken);
                    }
                }
            }
        }

        return !string.IsNullOrWhiteSpace(current.CampusId)
            ? [current.CampusId.Trim()]
            : Array.Empty<string>();
    }

    public async Task<IReadOnlyList<string>> HideRejectedAsync(
        Room room,
        Guid? syncId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        var current = _roomRepository.GetSnapshotById(room.Id);
        if (current is null)
        {
            return Array.Empty<string>();
        }

        // Guard against delayed rejection hiding a room that was already resubmitted & approved.
        if (current.IsDisplayable || current.ModerationStatus == ModerationStatus.Approved)
        {
            return Array.Empty<string>();
        }

        if (syncId.HasValue && current.PendingSyncId != syncId.Value)
        {
            return Array.Empty<string>();
        }

        var campuses = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(current.CampusId))
        {
            campuses.Add(current.CampusId.Trim());
        }

        if (_projectionSink is not null)
        {
            var maxVersion = _roomRepository.GetProjectionVersion(current.Id);
            var hidden = await _projectionSink.HideAsync(current.Id, maxVersion, cancellationToken);
            foreach (var campusId in hidden)
            {
                if (!string.IsNullOrWhiteSpace(campusId))
                {
                    campuses.Add(campusId.Trim());
                }
            }
        }

        return campuses.ToList();
    }

    public async Task<IReadOnlyList<string>> HideRemovedAsync(
        Room room,
        Guid? syncId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        var current = _roomRepository.GetSnapshotById(room.Id);
        if (current is null)
        {
            return Array.Empty<string>();
        }

        if (current.IsDisplayable || current.ModerationStatus != ModerationStatus.Removed)
        {
            return Array.Empty<string>();
        }

        if (syncId.HasValue && current.PendingSyncId != syncId.Value)
        {
            return Array.Empty<string>();
        }

        var sequence = _roomRepository.GetOrAllocateSyncSequence(current.Id, syncId);
        _roomRepository.TryStampHiddenProjectionVersion(current.Id, syncId, sequence);

        var campuses = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(current.CampusId))
        {
            campuses.Add(current.CampusId.Trim());
        }

        if (_projectionSink is not null)
        {
            var hidden = await _projectionSink.HideRemovedAsync(current.Id, current.CampusId, sequence, cancellationToken);
            foreach (var campusId in hidden)
            {
                if (!string.IsNullOrWhiteSpace(campusId))
                {
                    campuses.Add(campusId.Trim());
                }
            }
        }

        return campuses.ToList();
    }

    public Task CompleteSyncAsync(
        string roomId,
        Guid? syncId,
        bool isPublication,
        CancellationToken cancellationToken = default)
    {
        if (syncId.HasValue)
        {
            _roomRepository.TryCompleteModerationSync(roomId, syncId.Value);
        }

        return Task.CompletedTask;
    }
}
