namespace RoomToRentRadar.Shared.Listings;

public static class ListingPhotoRules
{
    public const int MinimumPhotosPerListing = 3;
    public const int MaxNewPhotosPerPick = 10;
    public const int MaxPhotosPerListing = 20;
    public const long MaxFileBytes = 10L * 1024 * 1024;
}
