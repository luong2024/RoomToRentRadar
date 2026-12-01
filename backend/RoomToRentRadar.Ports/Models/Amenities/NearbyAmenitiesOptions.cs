using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.Ports.Models.Amenities;

public sealed class NearbyAmenitiesOptions
{
    public const string SectionName = "NearbyAmenities";

    public string? GooglePlacesApiKey { get; set; }

    public int RateLimitPerMinute { get; set; } = 15;

    public int CacheTtlDays { get; set; } = 30;

    public int StaleGraceDays { get; set; } = 7;

    public int MaxResultsPerGroup { get; set; } = 10;

    public double EducationRadiusKm { get; set; } = 3d;

    public double HealthcareRadiusKm { get; set; } = 3d;

    public double SecurityAdministrationRadiusKm { get; set; } = 2d;

    public double TransportRadiusKm { get; set; } = 1.5d;

    public double ShoppingRadiusKm { get; set; } = 1d;

    public double FoodLeisureRadiusKm { get; set; } = 1d;

    public int ProviderCallsPerDay { get; set; } = 1000;

    public int ProviderCallsPerMinute { get; set; } = 60;

    public string AttributionText { get; set; } = "Powered by Google";

    public double RadiusKmFor(AmenityCategory category) => category switch
    {
        AmenityCategory.Education => EducationRadiusKm,
        AmenityCategory.Healthcare => HealthcareRadiusKm,
        AmenityCategory.Transport => TransportRadiusKm,
        AmenityCategory.Shopping => ShoppingRadiusKm,
        AmenityCategory.FoodLeisure => FoodLeisureRadiusKm,
        AmenityCategory.SecurityAdministration => SecurityAdministrationRadiusKm,
        _ => throw new ArgumentOutOfRangeException(nameof(category), category, null)
    };
}
