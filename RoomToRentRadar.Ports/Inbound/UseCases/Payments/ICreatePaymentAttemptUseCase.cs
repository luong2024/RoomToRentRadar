using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

/// <summary>Creates the next checkout attempt and a fresh one-time launch action (<c>operationId: createPaymentAttempt</c>, UC-54, BR-PAY-07).</summary>
public interface ICreatePaymentAttemptUseCase
{
    Task<VersionedPaymentResult<PaymentOrderDetailDto>> ExecuteAsync(CreatePaymentAttemptCommand command, CancellationToken ct = default);
}
