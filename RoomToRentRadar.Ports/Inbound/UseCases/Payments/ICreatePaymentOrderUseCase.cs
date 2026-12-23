using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

public interface ICreatePaymentOrderUseCase
{
    Task<CreatePaymentOrderResult> ExecuteAsync(CreatePaymentOrderCommand command, CancellationToken ct = default);
}
