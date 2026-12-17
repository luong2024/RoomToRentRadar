using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

/// <summary>Creates a room-deposit payment order and 15-minute room hold (<c>operationId: createPaymentOrder</c>, UC-53, BR-PAY-01..05).</summary>
public interface ICreatePaymentOrderUseCase
{
    Task<CreatePaymentOrderResult> ExecuteAsync(CreatePaymentOrderCommand command, CancellationToken ct = default);
}
