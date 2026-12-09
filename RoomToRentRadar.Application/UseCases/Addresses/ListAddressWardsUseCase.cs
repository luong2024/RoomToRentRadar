using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Addresses;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;
using RoomToRentRadar.Ports.Inbound.UseCases.Addresses;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Addresses;

/// <summary>
/// Lists the active wards of a province (<c>operationId: listAddressWards</c>, BR-ADDR-01..03,
/// <c>docs/erd.md</c> §4.1b). A blank or inactive province is rejected before querying wards.
/// </summary>
public sealed class ListAddressWardsUseCase : IListAddressWardsUseCase
{
    private readonly IAddressCatalogRepository _catalogRepository;

    public ListAddressWardsUseCase(IAddressCatalogRepository catalogRepository)
    {
        ArgumentNullException.ThrowIfNull(catalogRepository);
        _catalogRepository = catalogRepository;
    }

    public async Task<IReadOnlyList<AddressWardDto>> ExecuteAsync(
        ListAddressWardsQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(query.ProvinceId))
        {
            throw new DomainValidationException(
                "A province id is required.",
                ProblemCodes.ValidationFailed);
        }

        var province = await _catalogRepository
            .GetProvinceByIdAsync(query.ProvinceId.Trim(), ct)
            .ConfigureAwait(false);
        if (province is null || !province.IsActive)
        {
            throw new DomainValidationException(
                "The selected province is not valid.",
                ProblemCodes.InvalidAddressSelection);
        }

        var wards = await _catalogRepository
            .ListWardsByProvinceAsync(province.Id, ct)
            .ConfigureAwait(false);

        return wards.Select(MapToDto).ToList();
    }

    private static AddressWardDto MapToDto(AddressWard ward) => new(
        WardId: ward.Id,
        ProvinceId: ward.ProvinceId,
        Name: ward.NameVi,
        UnitType: ward.UnitType,
        IsActive: ward.IsActive,
        SortOrder: ward.SortOrder);
}
