namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>Input of <c>operationId: launchPaymentCheckout</c> (GET /api/payments/checkout/{launchToken}, UC-54, BR-PAY-05).</summary>
public sealed record RenderPaymentCheckoutFormQuery(
    string LaunchToken,
    string PublicBaseUrl);
