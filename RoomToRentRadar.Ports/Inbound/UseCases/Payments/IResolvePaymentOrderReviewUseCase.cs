using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

/// <summary>Resolves a <c>RequiresReview</c> payment order (<c>operationId: resolvePaymentOrderReview</c>, UC-57, BR-PAY-14).</summary>
public interface IResolvePaymentOrderReviewUseCase
{
    Task<VersionedPaymentResult<AdminPaymentOrderDetailDto>> ExecuteAsync(ResolvePaymentOrderReviewCommand command, CancellationToken ct = default);
}
