using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.RoomListings;

public sealed class SelectListingCoverUseCase : ISelectListingCoverUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IListingGallerySyncService _gallerySyncService;

    public SelectListingCoverUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IListingGallerySyncService gallerySyncService)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _photoRepository = photoRepository ?? throw new ArgumentNullException(nameof(photoRepository));
        _gallerySyncService = gallerySyncService ?? throw new ArgumentNullException(nameof(gallerySyncService));
    }

    public async Task<ListingWriteResult> ExecuteAsync(
        Guid ownerId,
        string listingId,
        string coverImageId,
        CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty)
        {
            throw new RequestValidationException("ownerId", "A valid landlord identity is required.");
        }

        if (string.IsNullOrWhiteSpace(listingId))
        {
            throw new NotFoundException("Listing was not found.");
        }

        if (string.IsNullOrWhiteSpace(coverImageId))
        {
            throw new RequestValidationException("coverImageId", "A cover image ID is required.");
        }

        var room = await _roomRepository.GetByIdAsync(listingId.Trim(), cancellationToken);
        if (room is null || room.LandlordId != ownerId)
        {
            throw new NotFoundException("Listing was not found.");
        }

        if (room.ModerationStatus == ModerationStatus.Removed)
        {
            throw new InvalidRoomModerationTransitionException(
                "Removed listings cannot be modified by the landlord.");
        }

        if (room.ModerationStatus == ModerationStatus.Rejected)
        {
            throw new InvalidRoomModerationTransitionException(
                "Rejected listings cannot be modified by the landlord.");
        }

        if (room.PendingGallerySync is not null)
        {
            var syncResult = await _gallerySyncService.CompletePendingGallerySyncAsync(room, cancellationToken);
            if (syncResult?.LatestRoom is not null)
            {
                room = syncResult.LatestRoom;
            }

            if (room.LandlordId != ownerId)
            {
                throw new NotFoundException("Listing was not found.");
            }

            if (room.ModerationStatus == ModerationStatus.Removed)
            {
                throw new InvalidRoomModerationTransitionException(
                    "Removed listings cannot be modified by the landlord.");
            }

            if (room.ModerationStatus == ModerationStatus.Rejected)
            {
                throw new InvalidRoomModerationTransitionException(
                    "Rejected listings cannot be modified by the landlord.");
            }
        }

        var legacySeedPhotos = _gallerySyncService.BuildLegacySeedPhotos(room);
        var updatedPhotos = await _photoRepository.ReorderAsync(
            room.Id,
            orderedPhotoIds: [],
            coverPhotoId: coverImageId.Trim(),
            legacySeedPhotos,
            cancellationToken);

        var syncOutcome = await _gallerySyncService.SyncRoomFromGalleryAsync(
            room.Id,
            invalidatesVerification: false,
            blockIfRejectedForNonAdmin: true,
            throwOnProjectionSyncFailure: true,
            cancellationToken);

        if (syncOutcome.WasRejectedByModeration)
        {
            throw new InvalidRoomModerationTransitionException(
                "Rejected listings cannot be modified by the landlord.");
        }

        var updatedRoom = syncOutcome.UpdatedRoom ?? room;
        var coverPhoto = updatedPhotos.FirstOrDefault(p => p.IsCover && !p.Is360)
            ?? updatedPhotos.FirstOrDefault(p => !p.Is360);

        return new ListingWriteResult(
            ListingId: updatedRoom.Id,
            Status: updatedRoom.Status.ToString(),
            ImageUrls: updatedRoom.ImageUrls.ToList(),
            Location: updatedRoom.GetLocation(),
            IsPublished: updatedRoom.IsPublished,
            IsVerified: updatedRoom.IsVerified,
            IsPubliclyVisible: updatedRoom.IsDisplayable,
            CoverImageId: coverPhoto?.Id,
            CoverImageUrl: coverPhoto?.Url,
            Images: ListingDetailDtoMapper.ToImageDtos(updatedPhotos));
    }
}
