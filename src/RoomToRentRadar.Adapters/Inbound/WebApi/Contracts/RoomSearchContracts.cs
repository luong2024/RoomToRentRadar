using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.UseCases;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

/// <summary>
/// Unified query parameters for GET /api/v1/rooms (supports both US01 campus browse and US04 search/filter).
/// </summary>
public sealed record GetRoomsQuery
{
    public string? CampusId { get; init; }
    public int? Page { get; init; }
    public int? PageNumber { get; init; }
    public int PageSize { get; init; } = SearchRoomsQuery.DefaultPageSize;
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

        return unified.ToLegacyResult();
    }
}

public sealed record LegacyRoomSearchQuery : SearchRoomsQuery
{
    public LegacyRoomSearchQuery() => PageSize = 10;

    public SearchRoomsQuery ToSearchRoomsQuery()
    {
        SearchQueryNormalizer.ValidateLegacyPageSize(PageSize);
        return this;
    }
}
