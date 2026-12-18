using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosRoomModerationProjectionSynchronizer : IRoomModerationProjectionSynchronizer
{
    private readonly CosmosRoomListingRepository _roomListingRepository;

    public CosmosRoomModerationProjectionSynchronizer(CosmosRoomListingRepository roomListingRepository)
    {
        _roomListingRepository = roomListingRepository ?? throw new ArgumentNullException(nameof(roomListingRepository));
    }

    public Task<IReadOnlyList<string>> PublishApprovedAsync(
        Room room,
        Guid? syncId,
        CancellationToken cancellationToken = default) =>
        _roomListingRepository.PublishApprovedRoomAsync(room, syncId, cancellationToken);

    public Task<IReadOnlyList<string>> HideRejectedAsync(
        Room room,
        Guid? syncId,
        CancellationToken cancellationToken = default) =>
        _roomListingRepository.HideRejectedRoomAsync(room, syncId, cancellationToken);

    public Task<IReadOnlyList<string>> HideRemovedAsync(
        Room room,
        Guid? syncId,
        CancellationToken cancellationToken = default) =>
        _roomListingRepository.HideRemovedRoomAsync(room, syncId, cancellationToken);

    public Task CompleteSyncAsync(
        string roomId,
        Guid? syncId,
        bool isPublication,
        CancellationToken cancellationToken = default)
    {
        if (!syncId.HasValue || string.IsNullOrWhiteSpace(roomId))
        {
            return Task.CompletedTask;
        }

        return isPublication
            ? _roomListingRepository.CompletePublicationSyncAsync(roomId, syncId.Value, cancellationToken)
            : _roomListingRepository.CompleteVisibilitySyncAsync(roomId, syncId.Value, cancellationToken);
    }

    public Task MarkReportsReconciledAsync(
        string roomId,
        CancellationToken cancellationToken = default) =>
        _roomListingRepository.MarkReportsReconciledAsync(roomId, cancellationToken);
}
