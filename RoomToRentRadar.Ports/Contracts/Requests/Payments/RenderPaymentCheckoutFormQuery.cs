namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record RenderPaymentCheckoutFormQuery(
    string LaunchToken,
    string PublicBaseUrl);
