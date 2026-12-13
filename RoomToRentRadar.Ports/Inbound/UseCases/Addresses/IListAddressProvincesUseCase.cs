namespace RoomToRentRadar.Ports.Inbound.UseCases.Addresses;

using RoomToRentRadar.Ports.Contracts.Requests.Addresses;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;

/// <summary>Inbound port for listing catalog provinces (BR-ADDR-01..02, operationId: listAddressProvinces).</summary>
public interface IListAddressProvincesUseCase
{
    Task<IReadOnlyList<AddressProvinceDto>> ExecuteAsync(ListAddressProvincesQuery query, CancellationToken ct = default);
}
