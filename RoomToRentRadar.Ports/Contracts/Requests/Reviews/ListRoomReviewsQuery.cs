namespace RoomToRentRadar.Ports.Contracts.Requests.Reviews;

/// <summary>
/// Query parameters for listing paginated room reviews newest-first (US16 AC2).
/// </summary>
public sealed record ListRoomReviewsQuery(
    string RoomId,
    int PageNumber = 1,
    int PageSize = 10)
{
    public const int MaxPageSize = 50;
}
