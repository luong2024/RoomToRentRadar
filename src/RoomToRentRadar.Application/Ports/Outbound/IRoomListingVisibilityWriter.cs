using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

public interface IRoomListingVisibilityWriter
{
    /// <summary>Hides existing public projections and returns the affected campus IDs.</summary>
    Task<IReadOnlyList<string>> HideAsync(string roomId, CancellationToken cancellationToken = default);

    /// <summary>Publishes or updates the public listing projection for a displayable room and returns the affected campus IDs.</summary>
    Task<IReadOnlyList<string>> PublishAsync(Room room, Guid? syncId = null, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>(
            !string.IsNullOrWhiteSpace(room?.CampusId) ? [room.CampusId.Trim()] : []);

    /// <summary>Marks a pending publication sync intent as completed once projection and cache updates succeed.</summary>
    Task CompletePublicationSyncAsync(string roomId, Guid? syncId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    /// <summary>Marks a pending visibility-hide sync intent as completed once projection and cache updates succeed.</summary>
    Task CompleteVisibilitySyncAsync(string roomId, Guid? syncId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
