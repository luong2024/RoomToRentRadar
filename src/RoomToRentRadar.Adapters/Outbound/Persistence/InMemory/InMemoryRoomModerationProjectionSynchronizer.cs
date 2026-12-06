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
            !current.IsDisplayable ||
            current.ModerationStatus != ModerationStatus.Approved ||
            (syncId.HasValue && current.PendingSyncId != syncId.Value))
        {
            return Array.Empty<string>();
        }

        if (_projectionSink is not null && RoomListing.TryCreateFromRoom(current) is { } listing)
        {
            await _projectionSink.UpsertAsync(listing, cancellationToken);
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

        var campuses = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(room.CampusId))
        {
            campuses.Add(room.CampusId.Trim());
        }

        if (_projectionSink is not null)
        {
            var hidden = await _projectionSink.HideAsync(room.Id, cancellationToken);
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
