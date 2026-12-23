namespace RoomToRentRadar.Domain.Entities;

using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

public enum RoomStatus
{
    Available = 0,
    Rented = 1,
    Pending = 2,
    UnderMaintenance = 3
}

public class Room
{
    public const int MinRejectionReasonLength = 5;
    public const int MaxRejectionReasonLength = 500;
    public const int MinRemovalReasonLength = 5;
    public const int MaxRemovalReasonLength = 500;

    private ModerationStatus? _moderationStatus;

    public string Id { get; set; } = string.Empty;
    public string CampusId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public double Area { get; set; }
    public string Address { get; set; } = string.Empty;
    public string? ThumbnailUrl { get; set; }
    public string? CoverImageId { get; set; }
    public List<string> ImageUrls { get; set; } = [];
    public bool IsVerified { get; set; }
    public bool IsPublished { get; set; }
    public bool RequiresAdminApproval { get; set; }
    public long GalleryStateVersion { get; set; }
    public RoomStatus Status { get; set; } = RoomStatus.Available;
    public ModerationStatus ModerationStatus
    {
        get => _moderationStatus ?? DeriveModerationStatus();
        set => _moderationStatus = value;
    }
    public Guid? ModeratedBy { get; set; }
    public DateTimeOffset? ModeratedAt { get; set; }
    public string? RejectionReason { get; set; }
    public string? RemovalReason { get; set; }
    public Guid? RemovedByAdminId { get; set; }
    public DateTimeOffset? RemovedAtUtc { get; set; }
    public decimal? Deposit { get; set; }
    public string RoomType { get; set; } = string.Empty;
    public int? Bedrooms { get; set; }
    public int? Bathrooms { get; set; }
    public List<string> Amenities { get; set; } = [];
    public List<string> HouseRules { get; set; } = [];
    public Guid? LandlordId { get; set; }
    public string LandlordPhone { get; set; } = string.Empty;
    /// <summary>
    /// Persistence concurrency token captured when this room was read.
    /// It is not part of the room's serialized document or API contract.
    /// </summary>
    public string? ConcurrencyToken { get; set; }
    /// <summary>
    /// Durable projection/visibility synchronization intent identifier stamped atomically on moderation writes.
    /// It is not part of the room's public API contract.
    /// </summary>
    public Guid? PendingSyncId { get; set; }
    /// <summary>
    /// Durable gallery snapshot awaiting synchronization to the RoomPhotos container after an
    /// authoritative Room create/update commit. Not exposed in public API contracts.
    /// </summary>
    public PendingGallerySyncState? PendingGallerySync { get; set; }
    /// <summary>
    /// Last client-supplied Idempotency-Key committed by an update operation for this listing.
    /// Used to replay interrupted updates idempotently without duplicating uploaded photos.
    /// </summary>
    public string? LastUpdateIdempotencyKey { get; set; }
    /// <summary>
    /// Unique identifier of the last Room write operation committed to persistence.
    /// Used to confirm whether an ambiguous timeout actually committed before cleaning up blobs.
    /// </summary>
    public Guid? LastWriteOperationId { get; set; }
    public DateTime? LastUpdatedDate { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int? AvailableRoomCount { get; set; }
    public int? MaxOccupants { get; set; }
    public DateOnly? AvailableFrom { get; set; }
    public RentalFees? RentalFees { get; set; }
    public AdministrativeAddress? AdministrativeAddress { get; set; }
    public ContactInformation? ContactInformation { get; set; }
    public RoomFacilities? Facilities { get; set; }
    public RentalRules? RentalRules { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Unified public visibility predicate: Rejected and Unpublished strictly override
    /// both IsPublished and IsVerified. Legacy verified Available rooms remain displayable,
    /// while direct-published listings (IsPublished = true, IsVerified = false) become visible
    /// without pre-approval and without auto-publishing legacy unverified/pending rooms.
    /// </summary>
    public bool IsRemoved => ModerationStatus == ModerationStatus.Removed;

    public bool IsDisplayable =>
        Status == RoomStatus.Available &&
        !RequiresAdminApproval &&
        ModerationStatus != ModerationStatus.Rejected &&
        ModerationStatus != ModerationStatus.Unpublished &&
        ModerationStatus != ModerationStatus.Removed &&
        (IsVerified || IsPublished);

    /// <summary>
    /// Determines whether students may add or sync this room into favourites:
    /// allows published unverified rooms as well as verified rooms (preserving undo for
    /// temporarily unavailable verified listings) while rejecting legacy unverified,
    /// rejected, or unpublished listings.
    /// </summary>
    public bool IsEligibleForFavourites =>
        IsDisplayable ||
        (IsVerified &&
         ModerationStatus != ModerationStatus.Rejected &&
         ModerationStatus != ModerationStatus.Unpublished &&
         ModerationStatus != ModerationStatus.Removed);

    public bool IsPendingModeration =>
        !IsVerified &&
        ModerationStatus == ModerationStatus.Pending &&
        Status is RoomStatus.Pending or RoomStatus.Available;

    // Older documents can contain an incomplete or invalid pair.
    public GeoLocation? GetLocation() =>
        Latitude is double latitude && Longitude is double longitude && GeoLocation.IsValid(latitude, longitude)
            ? new GeoLocation(latitude, longitude)
            : null;

    public void SetLocation(GeoLocation location)
    {
        Latitude = location.Latitude;
        Longitude = location.Longitude;
    }

    public static void ValidateAvailableRoomCount(int? availableRoomCount)
    {
        if (availableRoomCount is < 0)
        {
            throw new ListingDomainException("availableRoomCount", "AvailableRoomCount cannot be negative.");
        }
    }

    public static void ValidateMaxOccupants(int? maxOccupants)
    {
        if (maxOccupants is <= 0)
        {
            throw new ListingDomainException("maxOccupants", "MaxOccupants must be greater than zero.");
        }
    }

    public void UpdateAvailability(int? availableRoomCount, int? maxOccupants, DateOnly? availableFrom)
    {
        ValidateAvailableRoomCount(availableRoomCount);
        ValidateMaxOccupants(maxOccupants);

        AvailableRoomCount = availableRoomCount;
        MaxOccupants = maxOccupants;
        AvailableFrom = availableFrom;
    }

    /// <summary>
    /// Tracks which rental fee slots were explicitly modified or cleared on this instance during an update.
    /// Defaults to <see cref="RentalFeeFieldMask.None"/> on freshly rehydrated entities so untouched legacy fees are preserved.
    /// </summary>
    public RentalFeeFieldMask ModifiedRentalFeeFields { get; private set; } = RentalFeeFieldMask.None;

    public void UpdateRentalFees(RentalFees? rentalFees, RentalFeeFieldMask modifiedFields = RentalFeeFieldMask.All)
    {
        RentalFees = rentalFees is { IsEmpty: true } ? null : rentalFees;
        ModifiedRentalFeeFields |= modifiedFields;
    }

    public void UpdateAdministrativeAddress(AdministrativeAddress? administrativeAddress, string resolvedDisplayAddress)
    {
        if (string.IsNullOrWhiteSpace(resolvedDisplayAddress))
        {
            throw new ListingDomainException("address", "Address is required.");
        }

        AdministrativeAddress = administrativeAddress;
        Address = resolvedDisplayAddress.Trim();
    }

    public void UpdateContactInformation(ContactInformation? contactInformation)
    {
        ContactInformation = contactInformation;
        if (contactInformation is not null)
        {
            // Keep legacy LandlordPhone synchronized with authoritative ContactInformation.
            LandlordPhone = contactInformation.ContactPhone;
        }
    }

    public void UpdateAmenities(IEnumerable<string?>? amenities)
    {
        Amenities = AmenityCatalog.NormalizeAndValidate(amenities).ToList();
    }

    public void UpdateFacilities(RoomFacilities? facilities)
    {
        Facilities = facilities is { HasAnyValue: false } ? null : facilities;
    }

    /// <summary>
    /// Tracks which rental rule slots were explicitly modified or cleared on this instance during an update.
    /// Defaults to <see cref="RentalRuleFieldMask.None"/> on freshly rehydrated entities so untouched legacy rules are preserved.
    /// </summary>
    public RentalRuleFieldMask ModifiedRentalRuleFields { get; private set; } = RentalRuleFieldMask.None;

    public void UpdateRentalRules(RentalRules? rentalRules, RentalRuleFieldMask modifiedFields = RentalRuleFieldMask.All)
    {
        RentalRules = rentalRules is { HasAnyValue: false } ? null : rentalRules;
        ModifiedRentalRuleFields |= modifiedFields;
    }

    public void Approve(Guid moderatorId, DateTimeOffset moderatedAt)
    {
        if (moderatorId == Guid.Empty)
        {
            throw new RoomModerationDomainException("Moderator identifier is required.");
        }

        if (!IsPendingModeration)
        {
            throw new InvalidRoomModerationTransitionException(
                $"Cannot approve room '{Id}' from moderation status '{ModerationStatus}' (room status '{Status}'). Only pending listings can be approved.");
        }

        ModerationStatus = ModerationStatus.Approved;
        IsVerified = true;
        IsPublished = true;
        RequiresAdminApproval = false;
        Status = RoomStatus.Available;
        RejectionReason = null;
        ModeratedBy = moderatorId;
        ModeratedAt = moderatedAt;
        LastUpdatedDate = moderatedAt.UtcDateTime;
    }

    public void Reject(Guid moderatorId, string? reason, DateTimeOffset moderatedAt)
    {
        if (moderatorId == Guid.Empty)
        {
            throw new RoomModerationDomainException("Moderator identifier is required.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new RoomModerationDomainException("Rejection reason is required.");
        }

        var trimmedReason = reason.Trim();
        if (trimmedReason.Length < MinRejectionReasonLength || trimmedReason.Length > MaxRejectionReasonLength)
        {
            throw new RoomModerationDomainException(
                $"Rejection reason must be between {MinRejectionReasonLength} and {MaxRejectionReasonLength} characters.");
        }

        if (!IsPendingModeration)
        {
            throw new InvalidRoomModerationTransitionException(
                $"Cannot reject room '{Id}' from moderation status '{ModerationStatus}' (room status '{Status}'). Only pending listings can be rejected.");
        }

        ModerationStatus = ModerationStatus.Rejected;
        IsVerified = false;
        IsPublished = false;
        RequiresAdminApproval = true;
        Status = RoomStatus.Pending;
        RejectionReason = trimmedReason;
        ModeratedBy = moderatorId;
        ModeratedAt = moderatedAt;
        LastUpdatedDate = moderatedAt.UtcDateTime;
    }

    public void RemoveByAdmin(Guid adminId, string? removalReason, DateTimeOffset removedAtUtc)
    {
        if (adminId == Guid.Empty)
        {
            throw new RoomModerationDomainException("Administrator identifier is required.");
        }

        if (string.IsNullOrWhiteSpace(removalReason))
        {
            throw new RoomModerationDomainException("Removal reason is required.");
        }

        var trimmedReason = removalReason.Trim();
        if (trimmedReason.Length < MinRemovalReasonLength || trimmedReason.Length > MaxRemovalReasonLength)
        {
            throw new RoomModerationDomainException(
                $"Removal reason must be between {MinRemovalReasonLength} and {MaxRemovalReasonLength} characters.");
        }

        if (ModerationStatus == ModerationStatus.Removed)
        {
            throw new InvalidRoomModerationTransitionException(
                $"Room '{Id}' has already been removed by an administrator.");
        }

        ModerationStatus = ModerationStatus.Removed;
        IsVerified = false;
        IsPublished = false;
        RequiresAdminApproval = true;
        Status = RoomStatus.Pending;
        RemovalReason = trimmedReason;
        RemovedByAdminId = adminId;
        RemovedAtUtc = removedAtUtc;
        ModeratedBy = adminId;
        ModeratedAt = removedAtUtc;
        LastUpdatedDate = removedAtUtc.UtcDateTime;
    }

    public void EnsureEditableByLandlord()
    {
        if (ModerationStatus == ModerationStatus.Removed)
        {
            throw new InvalidRoomModerationTransitionException(
                $"Listing '{Id}' was removed by an administrator and cannot be edited or resubmitted.");
        }
    }

    /// <summary>
    /// Publishes a listing directly for Explore, Search, and Map visibility without requiring prior
    /// administrator approval. Does not mark the listing as verified and strictly rejects
    /// administrator-rejected listings.
    /// </summary>
    public void PublishDirectly(DateTimeOffset publishedAt)
    {
        if (ModerationStatus == ModerationStatus.Removed)
        {
            throw new InvalidRoomModerationTransitionException(
                $"Listing '{Id}' was removed by an administrator and cannot be published.");
        }

        if (ModerationStatus == ModerationStatus.Rejected || RequiresAdminApproval)
        {
            throw new InvalidRoomModerationTransitionException(
                $"Listing '{Id}' was rejected by an administrator and requires administrator approval before it can be published.");
        }

        IsPublished = true;
        Status = RoomStatus.Available;
        if (ModerationStatus == ModerationStatus.Unpublished)
        {
            ModerationStatus = IsVerified ? ModerationStatus.Approved : ModerationStatus.Pending;
        }

        LastUpdatedDate = publishedAt.UtcDateTime;
    }

    /// <summary>
    /// Clears listing verification after verified content changes (such as price, address,
    /// description, amenities, or added/removed photos) while preserving publication visibility.
    /// </summary>
    public void InvalidateVerificationForContentChange(DateTimeOffset updatedAt)
    {
        if (IsDisplayable)
        {
            // Keep already-live listings (including legacy verified rooms) publicly visible
            // when verification is cleared by a content edit rather than hiding them back to pre-moderation.
            IsPublished = true;
        }

        IsVerified = false;
        ModeratedBy = null;
        ModeratedAt = null;
        RejectionReason = null;
        if (ModerationStatus == ModerationStatus.Approved)
        {
            ModerationStatus = ModerationStatus.Pending;
        }

        LastUpdatedDate = updatedAt.UtcDateTime;
    }

    /// <summary>
    /// Projects authoritative gallery metadata onto compatibility fields while enforcing
    /// a monotonic gallery state version guard against stale concurrent synchronizations.
    /// </summary>
    public bool TryApplyGalleryProjection(
        string? coverImageId,
        string? coverImageUrl,
        IReadOnlyList<string> standardImageUrls,
        long galleryStateVersion)
    {
        if (galleryStateVersion < GalleryStateVersion)
        {
            return false;
        }

        CoverImageId = string.IsNullOrWhiteSpace(coverImageId) ? null : coverImageId.Trim();
        ThumbnailUrl = string.IsNullOrWhiteSpace(coverImageUrl) ? null : coverImageUrl.Trim();
        ImageUrls = standardImageUrls
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .Select(url => url.Trim())
            .ToList();
        GalleryStateVersion = galleryStateVersion;
        return true;
    }

    public void ResetModerationForResubmission(DateTimeOffset updatedAt)
    {
        if (ModerationStatus == ModerationStatus.Removed)
        {
            throw new InvalidRoomModerationTransitionException(
                $"Listing '{Id}' was removed by an administrator and cannot be resubmitted.");
        }

        RequiresAdminApproval = RequiresAdminApproval || ModerationStatus == ModerationStatus.Rejected;
        ModerationStatus = ModerationStatus.Pending;
        IsVerified = false;
        IsPublished = false;
        Status = RoomStatus.Pending;
        RejectionReason = null;
        ModeratedBy = null;
        ModeratedAt = null;
        LastUpdatedDate = updatedAt.UtcDateTime;
    }

    /// <summary>
    /// Marks a listing as unpublished by its landlord. Unlike <see cref="ResetModerationForResubmission"/>,
    /// an unpublished listing is excluded from the admin moderation queue until the landlord explicitly republishes it.
    /// </summary>
    public void MarkAsUnpublished(DateTimeOffset updatedAt)
    {
        if (ModerationStatus == ModerationStatus.Removed)
        {
            throw new InvalidRoomModerationTransitionException(
                $"Listing '{Id}' was removed by an administrator and cannot be transitioned to Unpublished by its owner.");
        }

        if (ModerationStatus == ModerationStatus.Rejected)
        {
            throw new InvalidRoomModerationTransitionException(
                $"Listing '{Id}' was rejected by an administrator and cannot be transitioned to Unpublished by its owner.");
        }

        ModerationStatus = ModerationStatus.Unpublished;
        IsVerified = false;
        IsPublished = false;
        Status = RoomStatus.Pending;
        LastUpdatedDate = updatedAt.UtcDateTime;
    }

    private ModerationStatus DeriveModerationStatus()
    {
        if (RemovedAtUtc.HasValue || !string.IsNullOrWhiteSpace(RemovalReason))
        {
            return ModerationStatus.Removed;
        }

        if (!string.IsNullOrWhiteSpace(RejectionReason))
        {
            return ModerationStatus.Rejected;
        }

        if (IsVerified)
        {
            return ModerationStatus.Approved;
        }

        return ModerationStatus.Pending;
    }
}

public sealed record PendingGallerySyncState(
    Guid SyncId,
    long? ExpectedStateVersion,
    int MinStandardPhotosRequired,
    IReadOnlyList<PendingGalleryPhotoRecord> Photos)
{
    public static PendingGallerySyncState FromPhotos(
        Guid syncId,
        long? expectedStateVersion,
        int minStandardPhotosRequired,
        IReadOnlyList<RoomPhoto> photos) =>
        new(
            syncId,
            expectedStateVersion,
            minStandardPhotosRequired,
            photos.Select(PendingGalleryPhotoRecord.FromDomain).ToList());

    public IReadOnlyList<RoomPhoto> ToDomainPhotos() =>
        Photos.Select(p => p.ToDomain()).ToList();

    public PendingGallerySyncState DeepCopy() =>
        new(SyncId, ExpectedStateVersion, MinStandardPhotosRequired, Photos.ToList());
}

public sealed record PendingGalleryPhotoRecord(
    string Id,
    string RoomId,
    string Url,
    string ThumbnailUrl,
    string ObjectKey,
    string ThumbnailObjectKey,
    string ContentType,
    long SizeBytes,
    int Width,
    int Height,
    bool Is360,
    bool IsCover,
    int DisplayOrder,
    string? Caption,
    Guid UploadedByUserId,
    DateTimeOffset UploadedAtUtc)
{
    public static PendingGalleryPhotoRecord FromDomain(RoomPhoto photo)
    {
        ArgumentNullException.ThrowIfNull(photo);
        return new PendingGalleryPhotoRecord(
            photo.Id,
            photo.RoomId,
            photo.Url,
            photo.ThumbnailUrl,
            photo.ObjectKey,
            photo.ThumbnailObjectKey,
            photo.ContentType,
            photo.SizeBytes,
            photo.Width,
            photo.Height,
            photo.Is360,
            photo.IsCover,
            photo.DisplayOrder,
            photo.Caption,
            photo.UploadedByUserId,
            photo.UploadedAtUtc);
    }

    public RoomPhoto ToDomain() =>
        RoomPhoto.Reconstitute(
            Id,
            RoomId,
            Url,
            ThumbnailUrl,
            ObjectKey,
            ThumbnailObjectKey,
            ContentType,
            SizeBytes,
            Width,
            Height,
            Is360,
            IsCover,
            DisplayOrder,
            Caption,
            UploadedByUserId,
            UploadedAtUtc);
}
