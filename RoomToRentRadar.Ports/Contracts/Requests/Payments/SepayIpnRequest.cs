namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record SepayIpnRequest(
    string NotificationId,
    string NotificationType,
    SepayIpnOrderDto Order,
    SepayIpnTransactionDto Transaction);
