namespace RoomToRentRadar.Ports.Contracts.Responses.Addresses;

/// <summary>Manifest of the seeded address catalog, matching <c>AddressCatalogVersionDto</c> in <c>docs/api/openapi.yaml</c> 1:1 (BR-ADDR-01).</summary>
public sealed record AddressCatalogVersionDto(
    string Version,
    DateOnly EffectiveDate,
    string Source,
    int ProvinceCount,
    int WardCount,
    int HamletCount
);
