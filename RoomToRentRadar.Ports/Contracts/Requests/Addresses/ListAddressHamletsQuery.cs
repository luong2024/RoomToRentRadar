using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Requests.Addresses;

/// <summary>Query of <c>operationId: listAddressHamlets</c> (GET /api/addresses/hamlets, BR-ADDR-01..03).</summary>
public sealed record ListAddressHamletsQuery(
    string WardId,
    AddressSubdivisionKind? Kind = null
);
