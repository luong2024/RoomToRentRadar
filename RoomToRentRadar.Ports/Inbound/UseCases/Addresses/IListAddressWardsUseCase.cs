namespace RoomToRentRadar.Ports.Inbound.UseCases.Addresses;

using RoomToRentRadar.Ports.Contracts.Requests.Addresses;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;

/// <summary>Inbound port for listing catalog wards of a province (BR-ADDR-01..03, operationId: listAddressWards).</summary>
public interface IListAddressWardsUseCase
{
    Task<IReadOnlyList<AddressWardDto>> ExecuteAsync(ListAddressWardsQuery query, CancellationToken ct = default);
}
