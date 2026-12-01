using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

/// <summary>
/// Unified query parameters for GET /api/v1/rooms (supports both US01 campus browse and US04 search/filter).
/// </summary>
public sealed record GetRoomsQuery
{
    public string? CampusId { get; init; }
    public int? Page { get; init; }
    public int? PageNumber { get; init; }
    public int PageSize { get; init; } = 20;
    public string? SortBy { get; init; }
    public string? SortOrder { get; init; }
    public decimal? MinPrice { get; init; }
    public decimal? MaxPrice { get; init; }
    public double? MinArea { get; init; }
    public double? MaxArea { get; init; }
    public string? RoomType { get; init; }
    public string? Keyword { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public double? RadiusInKm { get; init; }
    public IReadOnlyList<string>? Amenities { get; init; }

    public SearchRoomsQuery ToSearchRoomsQuery()
    {
        var effectivePage = Page ?? PageNumber ?? 1;
        var hasCampus = !string.IsNullOrWhiteSpace(CampusId);
        var effectiveSortBy = !string.IsNullOrWhiteSpace(SortBy)
            ? SortBy
            : (hasCampus ? "distance" : null);
        var effectiveSortOrder = !string.IsNullOrWhiteSpace(SortOrder)
            ? SortOrder
            : (hasCampus && string.IsNullOrWhiteSpace(SortBy) ? "asc" : null);

        return new SearchRoomsQuery
        {
            CampusId = CampusId,
            SortOrder = effectiveSortOrder,
            MinPrice = MinPrice,
            MaxPrice = MaxPrice,
            MinArea = MinArea,
            MaxArea = MaxArea,
            RoomType = RoomType,
            Keyword = Keyword,
            Latitude = Latitude,
            Longitude = Longitude,
            RadiusInKm = RadiusInKm,
            SortBy = effectiveSortBy,
            Amenities = Amenities,
            PageNumber = effectivePage,
            PageSize = PageSize
        };
    }
}

/// <summary>
/// Lightweight legacy DTO adapter converting UnifiedRoomSearchResult (GET /api/v1/rooms)
/// to the legacy SearchRoomsResult contract (GET /api/rooms).
/// </summary>
public static class LegacyRoomSearchAdapter
{
    public static SearchRoomsResult ToLegacyResult(UnifiedRoomSearchResult unified)
    {
        ArgumentNullException.ThrowIfNull(unified);

        var items = unified.Listings.Items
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
            TotalCount: unified.TotalCount,
            TotalPages: unified.TotalPages,
            CurrentPage: unified.CurrentPage,
            ActiveFilters: unified.ActiveFilters);
    }
}
