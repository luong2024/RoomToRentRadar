namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

public sealed record RenderedCheckoutFormResult(
    string Html,
    string FormActionOrigin);
