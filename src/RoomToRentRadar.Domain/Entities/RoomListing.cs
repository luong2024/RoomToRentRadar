namespace RoomToRentRadar.Domain.Entities;

using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;

/// <summary>
/// Represents a rental room listing projection in the system.
/// Moderation rules are owned exclusively by <see cref="Room"/>; this projection mirrors state derived from <see cref="Room"/>.
/// </summary>
public sealed class RoomListing
{
    public string Id { get; }
    public string Title { get; private set; }
    public string Description { get; private set; }
    public Money MonthlyRent { get; private set; }
    public double AreaSquareMeters { get; private set; }
    public string Address { get; private set; }
    public GeoLocation Location { get; private set; }
    public ListingRoomStatus Status { get; private set; }
    public VerificationStatus VerificationStatus { get; private set; }
    public bool IsPublished { get; private set; }
    public string CampusId { get; private set; }
    public string? RoomType { get; private set; }
    public IReadOnlyList<string> Amenities { get; private set; }
    public string? ThumbnailUrl { get; private set; }
    public DateTime CreatedAtUtc { get; }
    public Guid? LandlordId { get; private set; }
    public Guid? ModeratedBy { get; private set; }
    public DateTimeOffset? ModeratedAt { get; private set; }
    public string? RejectionReason { get; private set; }

    /// <summary>
    /// Unified public visibility predicate: Rejected strictly overrides IsPublished/Verified;
    /// displayable when Available and either Verified (legacy & approved listings) or
    /// directly Published (T08.7).
    /// </summary>
    public bool IsDisplayable =>
        Status == ListingRoomStatus.Available &&
        VerificationStatus != VerificationStatus.Rejected &&
        (VerificationStatus == VerificationStatus.Verified || IsPublished);

    public RoomListing(
        string id,
        string title,
        string description,
        Money monthlyRent,
        double areaSquareMeters,
        string address,
        GeoLocation location,
        ListingRoomStatus status,
        VerificationStatus verificationStatus,
        string campusId,
        string? thumbnailUrl = null,
        DateTime? createdAtUtc = null,
        Guid? landlordId = null,
        Guid? moderatedBy = null,
        DateTimeOffset? moderatedAt = null,
        string? rejectionReason = null,
        string? roomType = null,
        IEnumerable<string>? amenities = null,
        bool isPublished = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentException.ThrowIfNullOrWhiteSpace(campusId);

        if (!double.IsFinite(areaSquareMeters) || areaSquareMeters <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(areaSquareMeters), "Area must be a finite number greater than zero.");
        }

        Id = id;
        Title = title;
        Description = description ?? string.Empty;
        MonthlyRent = monthlyRent;
        AreaSquareMeters = areaSquareMeters;
        Address = address;
        Location = location;
        Status = status;
        VerificationStatus = verificationStatus;
        IsPublished = isPublished;
        CampusId = campusId;
        RoomType = NormalizeRoomType(roomType);
        Amenities = NormalizeAmenities(amenities);
        ThumbnailUrl = thumbnailUrl;
        CreatedAtUtc = createdAtUtc ?? DateTime.UtcNow;
        LandlordId = landlordId;
        ModeratedBy = moderatedBy;
        ModeratedAt = moderatedAt;
        RejectionReason = rejectionReason;
    }

    /// <summary>
    /// Validates all required fields needed to create a public <see cref="RoomListing"/> projection from a <see cref="Room"/>.
    /// Returns an empty dictionary when eligible.
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> GetPublishEligibilityErrors(Room room)
    {
        ArgumentNullException.ThrowIfNull(room);

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(room.Id))
        {
            errors["id"] = ["Room identifier is required before approval."];
        }

        if (string.IsNullOrWhiteSpace(room.CampusId))
        {
            errors["campusId"] = ["Room must belong to a campus before it can be approved and published."];
        }

        if (string.IsNullOrWhiteSpace(room.Title))
        {
            errors["title"] = ["Room title is required before approval."];
        }

        if (string.IsNullOrWhiteSpace(room.Address))
        {
            errors["address"] = ["Room address is required before approval."];
        }

        if (room.Price <= 0m)
        {
            errors["price"] = ["Room monthly rent must be greater than zero before approval."];
        }

        if (!double.IsFinite(room.Area) || room.Area <= 0.0)
        {
            errors["area"] = ["Room area must be a finite number greater than zero before approval."];
        }

        if (room.GetLocation() is null)
        {
            errors["coordinates"] = ["Room must have valid latitude and longitude coordinates before it can be approved and published."];
        }

        return errors;
    }

    public static RoomListing? TryCreateFromRoom(Room room)
    {
        ArgumentNullException.ThrowIfNull(room);

        if (GetPublishEligibilityErrors(room).Count > 0 || room.GetLocation() is not { } location)
        {
            return null;
        }

        var (listingStatus, verificationStatus, isPublished) = MapProjectionState(room);

        return new RoomListing(
            id: room.Id.Trim(),
            title: room.Title.Trim(),
            description: room.Description ?? string.Empty,
            monthlyRent: new Money(room.Price, "VND"),
            areaSquareMeters: room.Area,
            address: room.Address.Trim(),
            location: location,
            status: listingStatus,
            verificationStatus: verificationStatus,
            campusId: room.CampusId.Trim(),
            thumbnailUrl: room.ThumbnailUrl ?? room.ImageUrls?.FirstOrDefault(),
            createdAtUtc: room.CreatedAt != default ? room.CreatedAt : DateTime.UtcNow,
            landlordId: room.LandlordId,
            moderatedBy: room.ModeratedBy,
            moderatedAt: room.ModeratedAt,
            rejectionReason: room.RejectionReason,
            roomType: room.RoomType,
            amenities: room.Amenities,
            isPublished: isPublished);
    }

    public void SyncFromRoom(Room room)
    {
        ArgumentNullException.ThrowIfNull(room);

        var (listingStatus, verificationStatus, isPublished) = MapProjectionState(room);

        if (!string.IsNullOrWhiteSpace(room.Title))
        {
            Title = room.Title.Trim();
        }

        Description = room.Description ?? string.Empty;
        if (room.Price > 0m)
        {
            MonthlyRent = new Money(room.Price, MonthlyRent.Currency);
        }

        if (double.IsFinite(room.Area) && room.Area > 0.0)
        {
            AreaSquareMeters = room.Area;
        }

        if (!string.IsNullOrWhiteSpace(room.Address))
        {
            Address = room.Address.Trim();
        }

        if (room.GetLocation() is { } location)
        {
            Location = location;
        }

        if (!string.IsNullOrWhiteSpace(room.CampusId))
        {
            CampusId = room.CampusId.Trim();
        }

        RoomType = NormalizeRoomType(room.RoomType);
        Amenities = NormalizeAmenities(room.Amenities);
        ThumbnailUrl = room.ThumbnailUrl ?? room.ImageUrls?.FirstOrDefault();
        LandlordId = room.LandlordId;
        Status = listingStatus;
        VerificationStatus = verificationStatus;
        IsPublished = isPublished;
        ModeratedBy = room.ModeratedBy;
        ModeratedAt = room.ModeratedAt;
        RejectionReason = room.RejectionReason;
    }

    public void UpdateStatus(ListingRoomStatus newStatus)
    {
        Status = newStatus;
    }

    public void UpdateVerificationStatus(VerificationStatus newStatus)
    {
        VerificationStatus = newStatus;
    }

    public void UpdatePublicationState(bool isPublished)
    {
        IsPublished = isPublished;
    }

    private static (ListingRoomStatus Status, VerificationStatus VerificationStatus, bool IsPublished) MapProjectionState(Room room)
    {
        var verificationStatus = room.ModerationStatus switch
        {
            ModerationStatus.Approved when room.IsVerified => VerificationStatus.Verified,
            ModerationStatus.Rejected => VerificationStatus.Rejected,
            ModerationStatus.Removed => VerificationStatus.Rejected,
            ModerationStatus.Unpublished => VerificationStatus.Unverified,
            _ => VerificationStatus.Pending
        };

        var isPublished = room.IsDisplayable &&
                          room.ModerationStatus != ModerationStatus.Rejected &&
                          room.ModerationStatus != ModerationStatus.Unpublished &&
                          room.ModerationStatus != ModerationStatus.Removed;

        var listingStatus = room.IsDisplayable
            ? ListingRoomStatus.Available
            : room.Status == DetailRoomStatus.Rented
                ? ListingRoomStatus.Occupied
                : ListingRoomStatus.Hidden;

        return (listingStatus, verificationStatus, isPublished);
    }

    private static string? NormalizeRoomType(string? roomType) =>
        string.IsNullOrWhiteSpace(roomType) ? null : roomType.Trim();

    private static IReadOnlyList<string> NormalizeAmenities(IEnumerable<string>? amenities) =>
        amenities is null
            ? Array.Empty<string>()
            : amenities
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
}
