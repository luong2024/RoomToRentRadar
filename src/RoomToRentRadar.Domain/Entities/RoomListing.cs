namespace RoomToRentRadar.Domain.Entities;

using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;

/// <summary>
/// Represents a rental room listing in the system.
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
    public string CampusId { get; private set; }
    public string? ThumbnailUrl { get; private set; }
    public DateTime CreatedAtUtc { get; }
    public Guid? LandlordId { get; private set; }
    public Guid? ModeratedBy { get; private set; }
    public DateTimeOffset? ModeratedAt { get; private set; }
    public string? RejectionReason { get; private set; }

    /// <summary>
    /// Business rule (AC4): Only listings with status Available and Verified are displayed to students.
    /// </summary>
    public bool IsDisplayable => Status == ListingRoomStatus.Available && VerificationStatus == VerificationStatus.Verified;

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
        string? rejectionReason = null)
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
        CampusId = campusId;
        ThumbnailUrl = thumbnailUrl;
        CreatedAtUtc = createdAtUtc ?? DateTime.UtcNow;
        LandlordId = landlordId;
        ModeratedBy = moderatedBy;
        ModeratedAt = moderatedAt;
        RejectionReason = rejectionReason;
    }

    public void UpdateStatus(ListingRoomStatus newStatus)
    {
        Status = newStatus;
    }

    public void UpdateVerificationStatus(VerificationStatus newStatus)
    {
        VerificationStatus = newStatus;
    }

    public void Approve(Guid moderatorId, DateTimeOffset moderatedAt)
    {
        if (moderatorId == Guid.Empty)
        {
            throw new RoomModerationDomainException("Moderator identifier is required.");
        }

        if (VerificationStatus is not (VerificationStatus.Pending or VerificationStatus.Unverified))
        {
            throw new InvalidRoomModerationTransitionException(
                $"Cannot approve room listing '{Id}' from verification status '{VerificationStatus}'.");
        }

        VerificationStatus = VerificationStatus.Verified;
        Status = ListingRoomStatus.Available;
        RejectionReason = null;
        ModeratedBy = moderatorId;
        ModeratedAt = moderatedAt;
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
        if (trimmedReason.Length < Room.MinRejectionReasonLength || trimmedReason.Length > Room.MaxRejectionReasonLength)
        {
            throw new RoomModerationDomainException(
                $"Rejection reason must be between {Room.MinRejectionReasonLength} and {Room.MaxRejectionReasonLength} characters.");
        }

        if (VerificationStatus is not (VerificationStatus.Pending or VerificationStatus.Unverified))
        {
            throw new InvalidRoomModerationTransitionException(
                $"Cannot reject room listing '{Id}' from verification status '{VerificationStatus}'.");
        }

        VerificationStatus = VerificationStatus.Rejected;
        Status = ListingRoomStatus.Hidden;
        RejectionReason = trimmedReason;
        ModeratedBy = moderatorId;
        ModeratedAt = moderatedAt;
    }
}
