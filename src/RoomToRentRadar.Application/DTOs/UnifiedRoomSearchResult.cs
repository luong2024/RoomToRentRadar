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
            .Select(item => new RoomSummaryDto(
                Id: item.Id,
                Title: item.Title,
                Price: item.MonthlyRent,
                Area: item.AreaSquareMeters,
                RoomType: item.RoomType,
                IsVerified: item.IsVerified,
                DistanceInKm: item.DistanceToCampusKm,
                Address: item.Address,
                ThumbnailUrl: item.ThumbnailUrl,
                Amenities: item.Amenities,
                CreatedAt: item.CreatedAt))
            .ToList();

        return new SearchRoomsResult(
            Items: items,
            TotalCount: TotalCount,
            TotalPages: TotalPages,
            CurrentPage: CurrentPage,
            ActiveFilters: ActiveFilters);
    }
}
