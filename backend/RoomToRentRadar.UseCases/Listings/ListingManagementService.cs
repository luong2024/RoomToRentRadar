using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Listings;
using RoomToRentRadar.Ports.Models.Photos;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.UseCases.Listings;

internal sealed class ListingManagementService(
    IListingManagementRepository repository,
    IUnitOfWork unitOfWork,
    IListingPhotoWriter photoWriter) : IListingManagementUseCase
{
    public async Task<IReadOnlyList<ManagedListingDto>> GetMineAsync(
        Guid ownerId,
        int limit,
        int offset,
        CancellationToken cancellationToken)
    {
        var listings = await repository.GetMineAsync(ownerId, limit, offset, cancellationToken);
        return listings.Select(ManagedListingMapper.ToManaged).ToList();
    }

    public async Task<ListingWriteResult<ManagedListingDto>> CreateAsync(
        Guid ownerId,
        string defaultLandlordName,
        ListingWriteCommand command,
        CancellationToken cancellationToken)
    {
        var listingId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var write = await photoWriter.WriteAsync(
            listingId,
            command.Photos,
            startSortOrder: 0,
            hasCover: false,
            cancellationToken);
        if (!write.Succeeded)
        {
            return ListingWriteResult<ManagedListingDto>.Failure(ListingWriteErrorCodes.InvalidPhoto);
        }

        var listing = new Listing
        {
            Id = listingId,
            Title = command.Title,
            Description = command.Description ?? string.Empty,
            Price = command.Price,
            Deposit = command.Deposit,
            AreaM2 = command.AreaM2,
            RoomType = command.RoomType,
            Bedrooms = command.Bedrooms ?? 0,
            Address = command.Address,
            Lat = command.Lat ?? 0,
            Lng = command.Lng ?? 0,
            Status = ListingStatus.PendingReview,
            CreatedAt = now,
            UpdatedAt = now,
            OwnerId = ownerId,
            LandlordName = command.LandlordName ?? defaultLandlordName,
            LandlordPhone = command.LandlordPhone ?? string.Empty,
            Photos = write.Photos.ToList()
        };

        try
        {
            await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
            repository.Add(listing);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return ListingWriteResult<ManagedListingDto>.Success(ManagedListingMapper.ToManaged(listing));
        }
        catch
        {
            photoWriter.DeleteWritten(listingId, write.WrittenPhotoIds);
            throw;
        }
    }

    public async Task<ListingWriteResult<ManagedListingDto>> UpdateAsync(
        Guid ownerId,
        Guid listingId,
        ListingWriteCommand command,
        CancellationToken cancellationToken)
    {
        var listing = await repository.FindOwnedAsync(ownerId, listingId, cancellationToken);

        if (listing is null)
        {
            return ListingWriteResult<ManagedListingDto>.Failure(ListingWriteErrorCodes.NotFound);
        }

        if (listing.Status == ListingStatus.Removed)
        {
            return ListingWriteResult<ManagedListingDto>.Failure(
                ListingWriteErrorCodes.InvalidListingTransition);
        }

        if (listing.Photos.Count + command.Photos.Count < PhotoUploadLimits.MinimumPhotosPerListing)
        {
            return ListingWriteResult<ManagedListingDto>.Failure(
                ListingWriteErrorCodes.TooFewPhotos);
        }

        if (listing.Photos.Count + command.Photos.Count > PhotoUploadLimits.MaxPhotosPerListing)
        {
            return ListingWriteResult<ManagedListingDto>.Failure(
                ListingWriteErrorCodes.PhotoLimitExceeded);
        }

        var hasCover = listing.Photos.Any(photo => photo.IsCover);
        var nextSortOrder = listing.Photos.Count == 0 ? 0 : listing.Photos.Max(photo => photo.SortOrder) + 1;

        var write = await photoWriter.WriteAsync(
            listingId,
            command.Photos,
            nextSortOrder,
            hasCover,
            cancellationToken);
        if (!write.Succeeded)
        {
            return ListingWriteResult<ManagedListingDto>.Failure(ListingWriteErrorCodes.InvalidPhoto);
        }

        foreach (var photo in write.Photos)
        {
            listing.Photos.Add(photo);
        }

        ApplyDetails(listing, command);

        try
        {
            await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
            if (write.Photos.Count > 0)
            {
                // Keys are client-generated, so the photos must be marked Added
                // explicitly; a tracked-navigation attach would treat them as Modified.
                repository.AddPhotoRange(write.Photos);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return ListingWriteResult<ManagedListingDto>.Success(ManagedListingMapper.ToManaged(listing));
        }
        catch
        {
            photoWriter.DeleteWritten(listingId, write.WrittenPhotoIds);
            throw;
        }
    }

    public async Task<ListingWriteResult<ManagedListingDto>> PublishAsync(
        Guid ownerId,
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var listing = await repository.FindOwnedAsync(ownerId, listingId, cancellationToken);

        if (listing is null)
        {
            return ListingWriteResult<ManagedListingDto>.Failure(ListingWriteErrorCodes.NotFound);
        }

        if (listing.Status == ListingStatus.Removed)
        {
            return ListingWriteResult<ManagedListingDto>.Failure(
                ListingWriteErrorCodes.InvalidListingTransition);
        }

        if (listing.Status is ListingStatus.Hidden or ListingStatus.Draft)
        {
            listing.Status = ListingStatus.PendingReview;
            listing.UpdatedAt = DateTime.UtcNow;
            listing.ModerationAlertAt = null;
            listing.Version++;
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return ListingWriteResult<ManagedListingDto>.Success(ManagedListingMapper.ToManaged(listing));
    }

    public async Task<ListingWriteResult<ManagedListingDto>> UnpublishAsync(
        Guid ownerId,
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var listing = await repository.FindOwnedAsync(ownerId, listingId, cancellationToken);

        if (listing is null)
        {
            return ListingWriteResult<ManagedListingDto>.Failure(ListingWriteErrorCodes.NotFound);
        }

        if (listing.Status == ListingStatus.Removed)
        {
            return ListingWriteResult<ManagedListingDto>.Failure(
                ListingWriteErrorCodes.InvalidListingTransition);
        }

        if (listing.Status != ListingStatus.Hidden)
        {
            listing.Status = ListingStatus.Hidden;
            listing.UpdatedAt = DateTime.UtcNow;
            listing.ModerationAlertAt = null;
            listing.Version++;
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return ListingWriteResult<ManagedListingDto>.Success(ManagedListingMapper.ToManaged(listing));
    }

    public async Task<ListingWriteError?> DeleteAsync(
        Guid ownerId,
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var listing = await repository.FindOwnedAsync(ownerId, listingId, cancellationToken);

        if (listing is null)
        {
            return new ListingWriteError(ListingWriteErrorCodes.NotFound);
        }

        var photoIds = listing.Photos.Select(photo => photo.Id).ToList();

        await using (var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken))
        {
            await repository.CleanupExternalReferencesAsync(listingId, cancellationToken);

            if (await repository.HasModerationAuditLogsAsync(listingId, cancellationToken))
            {
                listing.OwnerId = null;
                listing.LandlordName = string.Empty;
                listing.LandlordPhone = string.Empty;
                listing.Status = ListingStatus.Removed;
                listing.UpdatedAt = DateTime.UtcNow;
                listing.ModerationAlertAt = null;
                listing.Version++;
                repository.RemovePhotoRange(listing.Photos.ToList());
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
            else
            {
                repository.Remove(listing);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        photoWriter.DeleteWritten(listingId, photoIds);

        return null;
    }

    public async Task<ManagedListingDto?> GetManagedAsync(
        Guid ownerId,
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var listing = await repository.GetManagedAsync(ownerId, listingId, cancellationToken);
        return listing is null ? null : ManagedListingMapper.ToManaged(listing);
    }

    private static void ApplyDetails(Listing listing, ListingWriteCommand command)
    {
        listing.Title = command.Title;
        listing.Address = command.Address;
        listing.Price = command.Price;
        listing.Deposit = command.Deposit;
        listing.AreaM2 = command.AreaM2;
        listing.RoomType = command.RoomType;
        listing.Description = command.Description ?? listing.Description;
        listing.Bedrooms = command.Bedrooms ?? listing.Bedrooms;
        listing.Lat = command.Lat ?? listing.Lat;
        listing.Lng = command.Lng ?? listing.Lng;
        listing.LandlordName = command.LandlordName ?? listing.LandlordName;
        listing.LandlordPhone = command.LandlordPhone ?? listing.LandlordPhone;
        listing.UpdatedAt = DateTime.UtcNow;
        listing.ModerationAlertAt = null;
        listing.Version++;

        // Edited published content has to pass moderation again before it is public.
        if (listing.Status == ListingStatus.Published)
        {
            listing.Status = ListingStatus.PendingReview;
        }
    }
}
