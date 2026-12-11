using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Addresses;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;
using RoomToRentRadar.Ports.Inbound.UseCases.Addresses;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Addresses;

/// <summary>
/// Lists the active hamlets/streets of a ward, optionally filtered by kind
/// (<c>operationId: listAddressHamlets</c>, BR-ADDR-01..03, <c>docs/erd.md</c> §4.1b).
/// A blank/inactive ward, an inactive parent province or an undefined kind is rejected before querying.
/// </summary>
public sealed class ListAddressHamletsUseCase : IListAddressHamletsUseCase
{
    private readonly IAddressCatalogRepository _catalogRepository;

    public ListAddressHamletsUseCase(IAddressCatalogRepository catalogRepository)
    {
        ArgumentNullException.ThrowIfNull(catalogRepository);
        _catalogRepository = catalogRepository;
    }

    public async Task<IReadOnlyList<AddressHamletDto>> ExecuteAsync(
        ListAddressHamletsQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(query.WardId))
        {
            throw new DomainValidationException(
                "A ward id is required.",
                ProblemCodes.ValidationFailed);
        }

        // GUARDRAILS 1.5.1: an undefined enum value must be rejected, never used as a filter.
        if (query.Kind.HasValue && !Enum.IsDefined(query.Kind.Value))
        {
            throw new DomainValidationException(
                $"Address subdivision kind '{Convert.ToInt32(query.Kind.Value)}' is not recognized.",
                ProblemCodes.ValidationFailed);
        }

        var ward = await _catalogRepository
            .GetWardByIdAsync(query.WardId.Trim(), ct)
            .ConfigureAwait(false);
        if (ward is null || !ward.IsActive)
        {
            throw new DomainValidationException(
                "The selected ward is not valid.",
                ProblemCodes.InvalidAddressSelection);
        }

        // BR-ADDR-03: a ward under an inactive province is not a usable catalog selection.
        var province = await _catalogRepository
            .GetProvinceByIdAsync(ward.ProvinceId, ct)
            .ConfigureAwait(false);
        if (province is null || !province.IsActive)
        {
            throw new DomainValidationException(
                "The selected ward is not valid.",
                ProblemCodes.InvalidAddressSelection);
        }

        var hamlets = await _catalogRepository
            .ListHamletsByWardAsync(ward.Id, query.Kind, ct)
            .ConfigureAwait(false);

        return hamlets.Select(MapToDto).ToList();
    }

    private static AddressHamletDto MapToDto(AddressHamlet hamlet) => new(
        HamletId: hamlet.Id,
        WardId: hamlet.WardId,
        Name: hamlet.NameVi,
        Kind: hamlet.Kind,
        IsActive: hamlet.IsActive,
        SortOrder: hamlet.SortOrder);
}
