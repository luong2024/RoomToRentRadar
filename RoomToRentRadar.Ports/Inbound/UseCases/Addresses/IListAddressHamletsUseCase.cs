namespace RoomToRentRadar.Ports.Inbound.UseCases.Addresses;

using RoomToRentRadar.Ports.Contracts.Requests.Addresses;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;

/// <summary>Inbound port for listing optional catalog hamlets/streets of a ward (BR-ADDR-01..03, operationId: listAddressHamlets).</summary>
public interface IListAddressHamletsUseCase
{
    Task<IReadOnlyList<AddressHamletDto>> ExecuteAsync(ListAddressHamletsQuery query, CancellationToken ct = default);
}
