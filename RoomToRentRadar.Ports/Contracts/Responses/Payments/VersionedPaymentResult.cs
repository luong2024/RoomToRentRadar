namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

/// <summary>Use-case result envelope pairing a response DTO with the aggregate version used for the strong ETag (ADR-012).</summary>
public sealed record VersionedPaymentResult<TDto>(
    TDto Data,
    long Version);
