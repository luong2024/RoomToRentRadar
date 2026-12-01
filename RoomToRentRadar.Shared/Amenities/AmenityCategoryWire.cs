namespace RoomToRentRadar.Shared.Amenities;

/// <summary>Wire values for <see cref="AmenityCategory"/>.</summary>
public static class AmenityCategoryWire
{
    public const string Education = "education";
    public const string Shopping = "shopping";
    public const string Transport = "transport";
    public const string Healthcare = "healthcare";
    public const string Administration = "administration";
    public const string FoodLeisure = "food_leisure";

    public static readonly IReadOnlyList<string> All =
        [Education, Shopping, Transport, Healthcare, Administration, FoodLeisure];

    public static bool TryParse(string? value, out AmenityCategory category)
    {
        switch (value)
        {
            case Education:
                category = AmenityCategory.Education;
                return true;
            case Shopping:
                category = AmenityCategory.Shopping;
                return true;
            case Transport:
                category = AmenityCategory.Transport;
                return true;
            case Healthcare:
                category = AmenityCategory.Healthcare;
                return true;
            case Administration:
                category = AmenityCategory.Administration;
                return true;
            case FoodLeisure:
                category = AmenityCategory.FoodLeisure;
                return true;
            default:
                category = default;
                return false;
        }
    }

    public static string ToWireValue(AmenityCategory category) => category switch
    {
        AmenityCategory.Education => Education,
        AmenityCategory.Shopping => Shopping,
        AmenityCategory.Transport => Transport,
        AmenityCategory.Healthcare => Healthcare,
        AmenityCategory.Administration => Administration,
        AmenityCategory.FoodLeisure => FoodLeisure,
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, null)
    };
}
