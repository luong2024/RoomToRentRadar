using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

public interface ICreatePaymentAttemptUseCase
{
    Task<VersionedPaymentResult<PaymentOrderDetailDto>> ExecuteAsync(CreatePaymentAttemptCommand command, CancellationToken ct = default);
}
