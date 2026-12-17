using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>Admin payment review queue and resolution (US15, ADR-016, UC-57, BR-PAY-14/15).</summary>
public interface IAdminPaymentGateway
{
    [ApiOperation("listAdminPaymentOrders")]
    Task<PagedResult<AdminPaymentOrderSummaryDto>> ListAdminPaymentOrdersAsync(
        PaymentOrderStatus? status = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default);

    [ApiOperation("getAdminPaymentOrder")]
    Task<AdminPaymentOrderDetailDto> GetAdminPaymentOrderAsync(
        string paymentOrderId,
        CancellationToken ct = default);

    [ApiOperation("resolvePaymentOrderReview")]
    Task<AdminPaymentOrderDetailDto> ResolvePaymentOrderReviewAsync(
        string paymentOrderId,
        ResolvePaymentReviewRequest request,
        long expectedVersion,
        CancellationToken ct = default);
}
