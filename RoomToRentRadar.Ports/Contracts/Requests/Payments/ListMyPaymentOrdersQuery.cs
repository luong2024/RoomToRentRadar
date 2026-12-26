namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record ListMyPaymentOrdersQuery(
    string PayerUserId,
    int PageNumber,
    int PageSize);
