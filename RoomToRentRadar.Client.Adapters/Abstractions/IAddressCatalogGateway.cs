using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>Read-only address catalog reference data (Addresses tag of <c>docs/api/openapi.yaml</c>, BR-ADDR-01..03).</summary>
public interface IAddressCatalogGateway
{
    [ApiOperation("listAddressProvinces")]
    Task<IReadOnlyList<AddressProvinceDto>> ListProvincesAsync(bool onlyListingSupported, CancellationToken ct = default);

    [ApiOperation("listAddressWards")]
    Task<IReadOnlyList<AddressWardDto>> ListWardsAsync(string provinceId, CancellationToken ct = default);

    [ApiOperation("listAddressHamlets")]
    Task<IReadOnlyList<AddressHamletDto>> ListHamletsAsync(
        string wardId,
        AddressSubdivisionKind? kind,
        CancellationToken ct = default);

    [ApiOperation("getAddressCatalogVersion")]
    Task<AddressCatalogVersionDto> GetCatalogVersionAsync(CancellationToken ct = default);
}
