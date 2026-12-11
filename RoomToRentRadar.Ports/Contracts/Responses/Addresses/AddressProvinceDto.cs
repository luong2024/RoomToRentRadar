namespace RoomToRentRadar.Ports.Contracts.Responses.Addresses;

/// <summary>Province of the address catalog, matching <c>AddressProvinceDto</c> in <c>docs/api/openapi.yaml</c> 1:1 (BR-ADDR-01..02).</summary>
public sealed record AddressProvinceDto(
    string ProvinceId,
    string Name,
    string ShortName,
    string UnitType,
    bool IsActive,
    bool IsListingSupported,
    int SortOrder
);
