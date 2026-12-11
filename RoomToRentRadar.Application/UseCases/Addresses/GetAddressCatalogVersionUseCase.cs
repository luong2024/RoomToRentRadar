using RoomToRentRadar.Ports.Contracts.Responses.Addresses;
using RoomToRentRadar.Ports.Inbound.UseCases.Addresses;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Addresses;

/// <summary>
/// Reads the seeded address-catalog version manifest (<c>operationId: getAddressCatalogVersion</c>,
/// BR-ADDR-01, <c>docs/erd.md</c> §4.1b).
/// </summary>
public sealed class GetAddressCatalogVersionUseCase : IGetAddressCatalogVersionUseCase
{
    private readonly IAddressCatalogRepository _catalogRepository;

    public GetAddressCatalogVersionUseCase(IAddressCatalogRepository catalogRepository)
    {
        ArgumentNullException.ThrowIfNull(catalogRepository);
        _catalogRepository = catalogRepository;
    }

    public Task<AddressCatalogVersionDto> ExecuteAsync(CancellationToken ct = default) =>
        _catalogRepository.GetCatalogVersionAsync(ct);
}
