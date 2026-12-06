namespace RoomToRentRadar.Models.RoomDetails;

public sealed record RoomComparisonItem(
    string Id,
    string Title,
    decimal? Rent,
    decimal? Deposit,
    double? AreaSquareMeters,
    double? Latitude,
    double? Longitude,
    IReadOnlyList<string> Amenities,
    ListingStatus Status);
