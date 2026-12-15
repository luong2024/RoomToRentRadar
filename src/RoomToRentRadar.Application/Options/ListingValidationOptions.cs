namespace RoomToRentRadar.Application.Options;

/// <summary>
/// Configuration governing listing creation validation enforcement.
/// </summary>
public sealed class ListingValidationOptions
{
    public const string SectionName = "Listings";

    /// <summary>
    /// Enforces all official US08 extended fields on listing creation by default.
    /// </summary>
    public bool RequireExtendedFieldsOnCreate { get; set; } = true;
}
