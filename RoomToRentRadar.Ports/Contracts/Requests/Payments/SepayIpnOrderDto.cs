namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record SepayIpnOrderDto(
    string OrderInvoiceNumber,
    string OrderAmount,
    string OrderCurrency,
    string OrderStatus);
