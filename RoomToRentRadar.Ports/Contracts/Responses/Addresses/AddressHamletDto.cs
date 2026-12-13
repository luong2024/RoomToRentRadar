using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Addresses;

/// <summary>Optional Hamlet/Street of the address catalog, matching <c>AddressHamletDto</c> in <c>docs/api/openapi.yaml</c> 1:1 (BR-ADDR-01..03).</summary>
public sealed record AddressHamletDto(
    string HamletId,
    string WardId,
    string Name,
    AddressSubdivisionKind Kind,
    bool IsActive,
    int SortOrder
);
