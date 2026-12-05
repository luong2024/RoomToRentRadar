namespace RoomToRentRadar.Shared.Profile;

/// <summary>Listing counts of a landlord, derived from the listings they own.</summary>
public sealed record LandlordProfileStatsDto(
    int TotalListings,
    int PublishedListings,
    int PendingReviewListings);
