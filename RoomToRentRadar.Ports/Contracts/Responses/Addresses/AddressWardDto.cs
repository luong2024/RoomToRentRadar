namespace RoomToRentRadar.Ports.Contracts.Responses.Addresses;

/// <summary>Ward of the address catalog, matching <c>AddressWardDto</c> in <c>docs/api/openapi.yaml</c> 1:1 (BR-ADDR-01..03).</summary>
public sealed record AddressWardDto(
    string WardId,
    string ProvinceId,
    string Name,
    string UnitType,
    bool IsActive,
    int SortOrder
);
