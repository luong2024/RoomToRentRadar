using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Reviews;

/// <summary>
/// Aggregated rating summary and sentiment tier for a room (US16 AC2, AC3).
/// </summary>
public sealed record RoomRatingSummaryDto(
    double? AverageRating,
    int TotalReviews,
    StarBreakdownDto Breakdown,
    RatingTier Tier);
