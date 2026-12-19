namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>Normalized whitelisted order fields from a SePay IPN (BR-PAY-09).</summary>
public sealed record SepayIpnOrderDto(
    string OrderInvoiceNumber,
    string OrderAmount,
    string OrderCurrency,
    string OrderStatus);
