using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadar.Ports.Contracts.Responses.Reviews;

/// <summary>
/// Combined rating summary and paginated reviews response (US16 AC2).
/// </summary>
public sealed record RoomReviewsPageDto(
    RoomRatingSummaryDto Summary,
    PagedResult<RoomReviewDto> Reviews);
