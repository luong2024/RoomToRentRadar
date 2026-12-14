namespace RoomToRentRadar.Ports.Inbound.UseCases.Addresses;

using RoomToRentRadar.Ports.Contracts.Responses.Addresses;

/// <summary>Inbound port for reading the address catalog version manifest (BR-ADDR-01, operationId: getAddressCatalogVersion).</summary>
public interface IGetAddressCatalogVersionUseCase
{
    Task<AddressCatalogVersionDto> ExecuteAsync(CancellationToken ct = default);
}
