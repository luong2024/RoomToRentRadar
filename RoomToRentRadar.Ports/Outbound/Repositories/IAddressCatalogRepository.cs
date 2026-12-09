namespace RoomToRentRadar.Ports.Outbound.Repositories;

using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;

/// <summary>Read-only access to the seeded Vietnam address catalog (BR-ADDR-01..04, <c>docs/erd.md</c> §4.1b).</summary>
public interface IAddressCatalogRepository
{
    Task<IReadOnlyList<AddressProvince>> ListProvincesAsync(bool onlyListingSupported = false, CancellationToken ct = default);
    Task<AddressProvince?> GetProvinceByIdAsync(string provinceId, CancellationToken ct = default);
    Task<IReadOnlyList<AddressWard>> ListWardsByProvinceAsync(string provinceId, CancellationToken ct = default);
    Task<AddressWard?> GetWardByIdAsync(string wardId, CancellationToken ct = default);
    Task<IReadOnlyList<AddressHamlet>> ListHamletsByWardAsync(string wardId, AddressSubdivisionKind? kind = null, CancellationToken ct = default);
    Task<AddressHamlet?> GetHamletByIdAsync(string hamletId, CancellationToken ct = default);
    Task<AddressCatalogVersionDto> GetCatalogVersionAsync(CancellationToken ct = default);
}
