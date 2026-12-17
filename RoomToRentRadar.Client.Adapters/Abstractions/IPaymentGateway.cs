using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>Payer payment order operations (US15, ADR-016, BR-PAY-01..07, BR-PAY-12).</summary>
public interface IPaymentGateway
{
    [ApiOperation("createPaymentOrder")]
    Task<PaymentOrderDetailDto> CreatePaymentOrderAsync(
        CreatePaymentOrderRequest request,
        string idempotencyKey,
        CancellationToken ct = default);

    [ApiOperation("listMyPaymentOrders")]
    Task<PagedResult<PaymentOrderSummaryDto>> ListMyPaymentOrdersAsync(
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default);

    [ApiOperation("getMyPaymentOrder")]
    Task<PaymentOrderDetailDto> GetMyPaymentOrderAsync(
        string paymentOrderId,
        CancellationToken ct = default);

    [ApiOperation("createPaymentAttempt")]
    Task<PaymentOrderDetailDto> CreatePaymentAttemptAsync(
        string paymentOrderId,
        long expectedVersion,
        CancellationToken ct = default);

    [ApiOperation("cancelPaymentOrder")]
    Task<PaymentOrderDetailDto> CancelPaymentOrderAsync(
        string paymentOrderId,
        long expectedVersion,
        CancellationToken ct = default);
}
