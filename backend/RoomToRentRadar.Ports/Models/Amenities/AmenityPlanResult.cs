namespace RoomToRentRadar.Ports.Models.Amenities;

public sealed record AmenityPlanResult(
    AmenitySearchPlan Plan,
    IReadOnlyList<ProviderPlace> Places);
