namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record CreatePaymentOrderRequest(string PurposeType, string RoomId);
