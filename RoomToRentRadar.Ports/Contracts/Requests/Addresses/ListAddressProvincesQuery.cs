namespace RoomToRentRadar.Ports.Contracts.Requests.Addresses;

/// <summary>Query of <c>operationId: listAddressProvinces</c> (GET /api/addresses/provinces, BR-ADDR-01..02).</summary>
public sealed record ListAddressProvincesQuery(
    bool OnlyListingSupported = false
);
