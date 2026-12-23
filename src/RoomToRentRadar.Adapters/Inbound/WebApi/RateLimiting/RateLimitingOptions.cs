namespace RoomToRentRadar.Adapters.Inbound.WebApi.RateLimiting;

public static class RateLimitingPolicies
{
    public const string Authentication = "AuthenticationRateLimit";
    public const string Routing = "RoutingRateLimit";
    public const string Chat = "ChatRateLimit";
    public const string ListingReports = "ListingReportsRateLimit";
    public const string ViewingAppointments = "ViewingAppointmentsRateLimit";
    public const string RentalConfirmations = "RentalConfirmationsRateLimit";
    public const string HouseRules = "HouseRulesRateLimit";
    public const string RentalCostEstimates = "RentalCostEstimatesRateLimit";
}

public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public int AuthPermitLimit { get; init; } = 30;

    public int AuthWindowSeconds { get; init; } = 60;

    public int RoutingPermitLimit { get; init; } = 60;

    public int RoutingWindowSeconds { get; init; } = 60;

    public int ChatPermitLimit { get; init; } = 30;

    public int ChatWindowSeconds { get; init; } = 60;
    public int ListingReportPermitLimit { get; init; } = 10;

    public int ListingReportWindowSeconds { get; init; } = 60;

    public int ViewingAppointmentPermitLimit { get; init; } = 30;

    public int ViewingAppointmentWindowSeconds { get; init; } = 60;

    public int RentalConfirmationPermitLimit { get; init; } = 5;

    public int RentalConfirmationWindowSeconds { get; init; } = 60;

    public int HouseRulesPermitLimit { get; init; } = 30;

    public int HouseRulesWindowSeconds { get; init; } = 60;

    public int RentalCostEstimatePermitLimit { get; init; } = 60;

    public int RentalCostEstimateWindowSeconds { get; init; } = 60;
}
