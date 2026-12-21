namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

public sealed record VersionedPaymentResult<TDto>(
    TDto Data,
    long Version);
