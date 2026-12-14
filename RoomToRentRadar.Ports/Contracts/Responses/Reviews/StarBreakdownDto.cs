namespace RoomToRentRadar.Ports.Contracts.Responses.Reviews;

/// <summary>
/// Star count distribution across 1..5 stars (US16 AC2).
/// </summary>
public sealed record StarBreakdownDto(
    int FiveStars,
    int FourStars,
    int ThreeStars,
    int TwoStars,
    int OneStar);
