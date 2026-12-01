using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.Ports.Models.Places;

/// <summary>
/// Provider configuration for US16. The API key comes from user-secrets or
/// environment variables and is never committed, logged or sent to the app.
/// Radii, TTLs, caps and guards are all configurable per the acceptance criteria.
/// </summary>
public sealed class PlacesOptions
{
    public const string SectionName = "Places";

    public string? GooglePlacesApiKey { get; set; }

    /// <summary>
    /// Provider base address. Overridable so tests and local E2E runs can point
    /// the adapter at a stub server without touching production code.
    /// </summary>
    public string GooglePlacesBaseUrl { get; set; } = "https://places.googleapis.com/";

    /// <summary>Cache lifetime for provider results (AC4: default at most 30 days).</summary>
    public int CacheTtlDays { get; set; } = 7;

    /// <summary>How long expired cache entries may still be served stale (AC5).</summary>
    public int StaleGraceDays { get; set; } = 7;

    /// <summary>Maximum results per group after distance sorting (AC1).</summary>
    public int MaxResultsPerGroup { get; set; } = 10;

    /// <summary>Daily provider-call budget; once exhausted the API falls back to cache (AC6).</summary>
    public int BudgetMaxProviderCallsPerDay { get; set; } = 1000;

    /// <summary>Per-user/IP endpoint rate limit for amenity requests (AC7).</summary>
    public int RateLimitPerMinute { get; set; } = 30;

    public PlacesGroupRadii RadiiKm { get; set; } = new();

    public bool IsConfigured => !string.IsNullOrWhiteSpace(GooglePlacesApiKey);

    public double RadiusKmFor(AmenityCategory category) => category switch
    {
        AmenityCategory.Education => RadiiKm.EducationKm,
        AmenityCategory.Shopping => RadiiKm.ShoppingKm,
        AmenityCategory.Transport => RadiiKm.TransportKm,
        AmenityCategory.Healthcare => RadiiKm.HealthcareKm,
        AmenityCategory.Administration => RadiiKm.AdministrationKm,
        AmenityCategory.FoodLeisure => RadiiKm.FoodLeisureKm,
        _ => 1d
    };
}

/// <summary>Per-group search radius caps (AC6 examples are the defaults).</summary>
public sealed class PlacesGroupRadii
{
    public double EducationKm { get; set; } = 3d;

    public double HealthcareKm { get; set; } = 3d;

    public double AdministrationKm { get; set; } = 2d;

    public double TransportKm { get; set; } = 1.5d;

    public double ShoppingKm { get; set; } = 1d;

    public double FoodLeisureKm { get; set; } = 1d;
}
