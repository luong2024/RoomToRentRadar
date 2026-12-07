namespace RoomToRentRadar.Application.Options;

/// <summary>
/// Configuration governing transitional backward compatibility for listing creation.
/// </summary>
public sealed class ListingValidationOptions
{
    public const string SectionName = "Listings";

    /// <summary>
    /// When false (transitional default), legacy clients omitting all new T08.6 fields can still create listings.
    /// When true, all newly required T08.6 fields are strictly enforced on create.
    /// </summary>
    public bool RequireExtendedFieldsOnCreate { get; set; }
}
