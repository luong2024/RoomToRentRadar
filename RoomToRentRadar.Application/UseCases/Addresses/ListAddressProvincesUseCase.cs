using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Contracts.Requests.Addresses;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;
using RoomToRentRadar.Ports.Inbound.UseCases.Addresses;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Addresses;

/// <summary>
/// Lists the seeded provinces, optionally limited to provinces that support listings
/// (<c>operationId: listAddressProvinces</c>, BR-ADDR-01..02, <c>docs/erd.md</c> §4.1b).
/// </summary>
public sealed class ListAddressProvincesUseCase : IListAddressProvincesUseCase
{
    private readonly IAddressCatalogRepository _catalogRepository;

    public ListAddressProvincesUseCase(IAddressCatalogRepository catalogRepository)
    {
        ArgumentNullException.ThrowIfNull(catalogRepository);
        _catalogRepository = catalogRepository;
    }

    public async Task<IReadOnlyList<AddressProvinceDto>> ExecuteAsync(
        ListAddressProvincesQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var provinces = await _catalogRepository
            .ListProvincesAsync(query.OnlyListingSupported, ct)
            .ConfigureAwait(false);

        return provinces.Select(MapToDto).ToList();
    }

    private static AddressProvinceDto MapToDto(AddressProvince province) => new(
        ProvinceId: province.Id,
        Name: province.NameVi,
        ShortName: province.ShortNameVi,
        UnitType: province.UnitType,
        IsActive: province.IsActive,
        IsListingSupported: province.IsListingSupported,
        SortOrder: province.SortOrder);
}
