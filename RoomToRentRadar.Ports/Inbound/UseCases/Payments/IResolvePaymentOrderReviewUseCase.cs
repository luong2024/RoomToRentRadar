using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

public interface IResolvePaymentOrderReviewUseCase
{
    Task<VersionedPaymentResult<AdminPaymentOrderDetailDto>> ExecuteAsync(ResolvePaymentOrderReviewCommand command, CancellationToken ct = default);
}
