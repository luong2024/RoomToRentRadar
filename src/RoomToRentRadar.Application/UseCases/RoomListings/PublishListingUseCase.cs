using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.RoomListings;

public sealed class PublishListingUseCase : IPublishListingUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IListingGallerySyncService _gallerySyncService;
    private readonly IRoomListingVisibilityWriter _visibilityWriter;
    private readonly IRoomListingCacheInvalidator _cacheInvalidator;
    private readonly TimeProvider _timeProvider;

    public PublishListingUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IListingGallerySyncService gallerySyncService,
        IRoomListingVisibilityWriter visibilityWriter,
        IRoomListingCacheInvalidator cacheInvalidator,
        TimeProvider? timeProvider = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _photoRepository = photoRepository ?? throw new ArgumentNullException(nameof(photoRepository));
        _gallerySyncService = gallerySyncService ?? throw new ArgumentNullException(nameof(gallerySyncService));
        _visibilityWriter = visibilityWriter ?? throw new ArgumentNullException(nameof(visibilityWriter));
        _cacheInvalidator = cacheInvalidator ?? throw new ArgumentNullException(nameof(cacheInvalidator));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ListingWriteResult> ExecuteAsync(
        Guid ownerId,
        string listingId,
        string? coverImageId = null,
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

        var room = await _roomRepository.GetByIdAsync(listingId.Trim(), cancellationToken);
        if (room is null || room.LandlordId != ownerId)
        {
            throw new NotFoundException("Listing was not found.");
        }

        if (room.ModerationStatus == ModerationStatus.Removed)
        {
            throw new InvalidRoomModerationTransitionException(
                "Removed listings cannot be published by the landlord.");
        }

        if (room.ModerationStatus == ModerationStatus.Rejected || room.RequiresAdminApproval)
        {
            throw new InvalidRoomModerationTransitionException(
                "Rejected listings require administrator approval and cannot be published directly by the landlord.");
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
                    "Removed listings cannot be published by the landlord.");
            }

            if (room.ModerationStatus == ModerationStatus.Rejected || room.RequiresAdminApproval)
            {
                throw new InvalidRoomModerationTransitionException(
                    "Rejected listings require administrator approval and cannot be published directly by the landlord.");
            }
        }

        ValidatePublishEligibility(room);

        var legacySeedPhotos = _gallerySyncService.BuildLegacySeedPhotos(room);
        var snapshot = await _photoRepository.ApplyPublicationGuardAsync(
            room.Id,
            RoomPhoto.MinStandardPhotosForPublish,
            legacySeedPhotos,
            requestedCoverPhotoId: coverImageId,
            cancellationToken);

        var standardPhotos = snapshot.Photos
            .Where(p => !p.Is360)
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.UploadedAtUtc)
            .ToList();
        var coverPhoto = standardPhotos.FirstOrDefault(p => p.IsCover)
            ?? standardPhotos.FirstOrDefault();
        var coverThumbnailUrl = coverPhoto is null
            ? null
            : !string.IsNullOrWhiteSpace(coverPhoto.ThumbnailUrl)
                ? coverPhoto.ThumbnailUrl
                : coverPhoto.Url;

        var wasAlreadyPublished = room.IsPublished && room.Status == RoomToRentRadar.Domain.Entities.RoomStatus.Available;
        room.TryApplyGalleryProjection(
            coverPhoto?.Id,
            coverThumbnailUrl,
            standardPhotos.Select(p => p.Url).ToList(),
            snapshot.StateVersion);
        room.PublishDirectly(_timeProvider.GetUtcNow());

        try
        {
            await _roomRepository.UpdateAsync(room, locationUpdate: null, cancellationToken);
        }
        catch
        {
            if (!wasAlreadyPublished)
            {
                await ReleasePublicationGuardIfStillUnpublishedAsync(room.Id);
            }

            throw;
        }

        try
        {
            var campuses = await _visibilityWriter.PublishAsync(room, room.PendingSyncId, cancellationToken);
            var campusesToInvalidate = new HashSet<string>(campuses, StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(room.CampusId))
            {
                campusesToInvalidate.Add(room.CampusId.Trim());
            }

            foreach (var campusId in campusesToInvalidate)
            {
                await _cacheInvalidator.InvalidateCampusAsync(campusId, cancellationToken);
            }

            await _visibilityWriter.CompletePublicationSyncAsync(room.Id, room.PendingSyncId, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Keep persisted Room and all referenced photos intact; reconciliation or retry publish will finish syncing.
            throw new ListingPublicationSyncException(
                room.Id,
                "Listing state was saved, but Explore, Search, and Map synchronization could not be confirmed. Retry publishing safely without re-uploading photos.",
                ex);
        }

        var imageDtos = ListingDetailDtoMapper.ToImageDtos(snapshot.Photos);
        return new ListingWriteResult(
            ListingId: room.Id,
            Status: room.Status.ToString(),
            ImageUrls: room.ImageUrls.ToList(),
            Location: room.GetLocation(),
            IsPublished: room.IsPublished,
            IsVerified: room.IsVerified,
            IsPubliclyVisible: room.IsDisplayable,
            CoverImageId: coverPhoto?.Id,
            CoverImageUrl: coverPhoto?.Url,
            Images: imageDtos);
    }

    private static void ValidatePublishEligibility(Room room)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (room.GetLocation() is null)
        {
            errors["coordinates"] = ["Valid latitude and longitude coordinates are required to publish a listing so it can appear on Map."];
        }

        var domainErrors = RoomListing.GetPublishEligibilityErrors(room);
        foreach (var (field, messages) in domainErrors)
        {
            errors.TryAdd(field, messages);
        }

        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }
    }

    private async Task ReleasePublicationGuardIfStillUnpublishedAsync(string roomId)
    {
        try
        {
            var latest = await _roomRepository.GetByIdAsync(roomId, CancellationToken.None);
            if (latest is not null && !latest.IsPublished)
            {
                await _photoRepository.ApplyPublicationGuardAsync(
                    roomId,
                    minStandardPhotosRequired: 0,
                    legacySeedPhotos: null,
                    requestedCoverPhotoId: null,
                    CancellationToken.None);
            }
        }
        catch
        {
            // Preserve the original Room persistence exception.
        }
    }
}
