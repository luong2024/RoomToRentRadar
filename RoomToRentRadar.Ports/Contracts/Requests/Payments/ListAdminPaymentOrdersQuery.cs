using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>Input of <c>operationId: listAdminPaymentOrders</c> (GET /api/admin/payment-orders, UC-57, BR-PAY-15).</summary>
public sealed record ListAdminPaymentOrdersQuery(
    PaymentOrderStatus? Status,
    int PageNumber,
    int PageSize);
