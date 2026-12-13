namespace RoomToRentRadar.Ports.Contracts.Requests.Addresses;

/// <summary>Query of <c>operationId: listAddressWards</c> (GET /api/addresses/wards, BR-ADDR-01..03).</summary>
public sealed record ListAddressWardsQuery(
    string ProvinceId
);
