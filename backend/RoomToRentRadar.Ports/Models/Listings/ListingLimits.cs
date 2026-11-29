namespace RoomToRentRadar.Ports.Models.Listings;

public static class ListingLimits
{
    public const int DefaultPageLimit = 20;
    public const int MaximumPageLimit = 100;
    public const int MaximumBedrooms = 20;
    public const double MaximumDistanceKm = 50d;

    public const int MaximumTitleLength = 200;
    public const int MaximumDescriptionLength = 4000;
    public const int MaximumAddressLength = 300;
    public const int MaximumLandlordNameLength = 120;
    public const int MaximumLandlordPhoneLength = 20;
}
