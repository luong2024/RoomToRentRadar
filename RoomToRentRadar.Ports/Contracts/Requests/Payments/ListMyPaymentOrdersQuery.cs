namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>Input of <c>operationId: listMyPaymentOrders</c> (GET /api/me/payment-orders, UC-54, BR-PAY-15).</summary>
public sealed record ListMyPaymentOrdersQuery(
    string PayerUserId,
    int PageNumber,
    int PageSize);
