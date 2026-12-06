using RoomToRentRadar.Application.UseCases;

namespace RoomToRentRadar.Application.DTOs;

/// <summary>
/// Unified search and browse result returned by the shared room search pipeline.
/// </summary>
public sealed record UnifiedRoomSearchResult(
    PagedResult<RoomListingDto> Listings,
    IReadOnlyList<string> ActiveFilters)
{
    public int TotalCount => Listings.TotalCount;

    public int CurrentPage => Listings.Page;

    public int TotalPages => Listings.PageSize > 0 && Listings.TotalCount > 0
        ? (int)Math.Ceiling((double)Listings.TotalCount / Listings.PageSize)
        : 0;

    public SearchRoomsResult ToLegacyResult()
    {
        var items = Listings.Items
            .Select(RoomListingMapper.ToSummary)
            .ToList();

        return new SearchRoomsResult(
            Items: items,
            TotalCount: TotalCount,
            TotalPages: TotalPages,
            CurrentPage: CurrentPage,
            ActiveFilters: ActiveFilters);
    }
}
