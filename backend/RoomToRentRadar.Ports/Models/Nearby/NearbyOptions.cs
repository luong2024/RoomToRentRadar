namespace RoomToRentRadar.Ports.Models.Nearby;

public sealed class NearbyOptions
{
    public const string SectionName = "NearbyPlaces";

    public string? PlacesApiKey { get; set; }

    /// <summary>Google Places terms allow place data to be cached for at most 30 days.</summary>
    public int CacheTtlDays { get; set; } = 30;

    public int StaleGraceHours { get; set; } = 24;

    public int RateLimitPerMinute { get; set; } = 30;

    public int DailyCallBudget { get; set; } = 500;

    public string Attribution { get; set; } = "Powered by Google";
}
