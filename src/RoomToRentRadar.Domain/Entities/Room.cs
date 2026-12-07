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

    private ModerationStatus? _moderationStatus;

    public string Id { get; set; } = string.Empty;
    public string CampusId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public double Area { get; set; }
    public string Address { get; set; } = string.Empty;
    public string? ThumbnailUrl { get; set; }
    public List<string> ImageUrls { get; set; } = [];
    public bool IsVerified { get; set; }
    public RoomStatus Status { get; set; } = RoomStatus.Available;
    public ModerationStatus ModerationStatus
    {
        get => _moderationStatus ?? DeriveModerationStatus();
        set => _moderationStatus = value;
    }
    public Guid? ModeratedBy { get; set; }
    public DateTimeOffset? ModeratedAt { get; set; }
    public string? RejectionReason { get; set; }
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

    public bool IsDisplayable => Status == RoomStatus.Available && IsVerified;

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

    public void UpdateRentalFees(RentalFees? rentalFees)
    {
        RentalFees = rentalFees is { IsEmpty: true } ? null : rentalFees;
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

    public void UpdateRentalRules(RentalRules? rentalRules)
    {
        RentalRules = rentalRules is { HasAnyValue: false } ? null : rentalRules;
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
        Status = RoomStatus.Pending;
        RejectionReason = trimmedReason;
        ModeratedBy = moderatorId;
        ModeratedAt = moderatedAt;
        LastUpdatedDate = moderatedAt.UtcDateTime;
    }

    public void ResetModerationForResubmission(DateTimeOffset updatedAt)
    {
        ModerationStatus = ModerationStatus.Pending;
        IsVerified = false;
        Status = RoomStatus.Pending;
        RejectionReason = null;
        ModeratedBy = null;
        ModeratedAt = null;
        LastUpdatedDate = updatedAt.UtcDateTime;
    }

    /// <summary>
    /// Marks a listing as unpublished by its landlord. Unlike <see cref="ResetModerationForResubmission"/>,
    /// an unpublished listing is excluded from the admin moderation queue until the landlord explicitly resubmits it.
    /// </summary>
    public void MarkAsUnpublished(DateTimeOffset updatedAt)
    {
        ModerationStatus = ModerationStatus.Unpublished;
        IsVerified = false;
        Status = RoomStatus.Pending;
        LastUpdatedDate = updatedAt.UtcDateTime;
    }

    private ModerationStatus DeriveModerationStatus()
    {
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
