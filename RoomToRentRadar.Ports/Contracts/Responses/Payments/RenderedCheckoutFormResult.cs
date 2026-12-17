namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

/// <summary>
/// Use-case result for the public checkout launcher: minimal auto-submit HTML and the checkout form action
/// origin used to build the response CSP <c>form-action</c> directive (BR-PAY-05).
/// </summary>
public sealed record RenderedCheckoutFormResult(
    string Html,
    string FormActionOrigin);
