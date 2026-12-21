using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record ListAdminPaymentOrdersQuery(
    PaymentOrderStatus? Status,
    int PageNumber,
    int PageSize);
