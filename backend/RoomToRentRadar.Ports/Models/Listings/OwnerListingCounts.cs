namespace RoomToRentRadar.Ports.Models.Listings;

/// <summary>Listing counts of a landlord, grouped by the profile-meaningful statuses.</summary>
public sealed record OwnerListingCounts(int Total, int Published, int PendingReview);
