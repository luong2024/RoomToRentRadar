using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

/// <summary>Cancels an active payment order after provider confirmation it is not captured (<c>operationId: cancelPaymentOrder</c>, UC-54, BR-PAY-12).</summary>
public interface ICancelPaymentOrderUseCase
{
    Task<VersionedPaymentResult<PaymentOrderDetailDto>> ExecuteAsync(CancelPaymentOrderCommand command, CancellationToken ct = default);
}
