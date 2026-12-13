namespace RoomToRentRadar.Ports.Contracts.Responses.Rooms;

/// <summary>Matches <c>AddressDto</c> in <c>docs/api/openapi.yaml</c> 1:1.</summary>
public sealed record AddressDto(
    string AddressLine,
    string Ward = "",
    string District = "TP. Thái Nguyên",
    string? ProvinceId = null,
    string? ProvinceName = null,
    string? WardId = null,
    string? WardName = null,
    string? HamletId = null,
    string? HamletName = null,
    string? StreetName = null
);
