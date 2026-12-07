namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

public sealed class UnpublishListingUseCase : IUnpublishListingUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomListingVisibilityWriter _visibilityWriter;
    private readonly IRoomListingCacheInvalidator _cacheInvalidator;
    private readonly IRoomPhotoRepository? _photoRepository;

    public UnpublishListingUseCase(
        IRoomRepository roomRepository,
        IRoomListingVisibilityWriter visibilityWriter,
        IRoomListingCacheInvalidator cacheInvalidator,
        IRoomPhotoRepository? photoRepository = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _visibilityWriter = visibilityWriter ?? throw new ArgumentNullException(nameof(visibilityWriter));
        _cacheInvalidator = cacheInvalidator ?? throw new ArgumentNullException(nameof(cacheInvalidator));
        _photoRepository = photoRepository;
    }

    public async Task ExecuteAsync(Guid ownerId, string listingId, CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty) throw new RequestValidationException("ownerId", "A valid landlord identity is required.");
        if (string.IsNullOrWhiteSpace(listingId)) throw new NotFoundException("Listing was not found.");
        var room = await _roomRepository.GetByIdAsync(listingId, cancellationToken);
        if (room is null || room.LandlordId != ownerId)
        {
            throw new NotFoundException("Listing was not found.");
        }

        if (room.ModerationStatus == ModerationStatus.Rejected)
        {
            throw new InvalidRoomModerationTransitionException(
                "Rejected listings cannot be unpublished or modified by the landlord.");
        }

        if (room.Status != RoomToRentRadar.Domain.Entities.RoomStatus.Pending ||
            room.IsVerified ||
            room.IsPublished ||
            room.ModerationStatus != ModerationStatus.Unpublished)
        {
            room.MarkAsUnpublished(DateTimeOffset.UtcNow);
            await _roomRepository.UpdateAsync(room, cancellationToken: cancellationToken);
        }

        if (_photoRepository is not null)
        {
            try
            {
                await _photoRepository.ApplyPublicationGuardAsync(
                    room.Id,
                    minStandardPhotosRequired: 0,
                    legacySeedPhotos: null,
                    requestedCoverPhotoId: null,
                    CancellationToken.None);
            }
            catch
            {
                // Best-effort release of gallery min-standard guard once room is unpublished.
            }
        }

        // Finish updating public visibility after the save, even if the client disconnected.
        var campusIds = await _visibilityWriter.HideAsync(room.Id, CancellationToken.None);
        var campusesToInvalidate = new HashSet<string>(campusIds, StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(room.CampusId))
        {
            campusesToInvalidate.Add(room.CampusId.Trim());
        }

        foreach (var campusId in campusesToInvalidate)
        {
            await _cacheInvalidator.InvalidateCampusAsync(campusId, CancellationToken.None);
        }

        await _visibilityWriter.CompleteVisibilitySyncAsync(room.Id, room.PendingSyncId, CancellationToken.None);
    }
}
