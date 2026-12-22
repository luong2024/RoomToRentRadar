namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

public sealed record PaymentCheckoutActionDto(
    string LaunchType,
    string LaunchUrl,
    DateTime ExpiresAtUtc);
