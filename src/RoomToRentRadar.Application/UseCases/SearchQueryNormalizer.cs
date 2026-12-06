using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Application.UseCases;

public sealed class SearchQueryNormalizer
{
    public SearchRoomsQuery Normalize(SearchRoomsQuery? query)
    {
        query ??= new SearchRoomsQuery();
        ValidateCoordinates(query.Latitude, query.Longitude);
        return query with
        {
            CampusId = string.IsNullOrWhiteSpace(query.CampusId) ? null : query.CampusId.Trim(),
            Keyword = string.IsNullOrWhiteSpace(query.Keyword) ? null : query.Keyword.Trim(),
            SortBy = NormalizeSortBy(query.SortBy, query.SortOrder),
            SortOrder = null
        };
    }

    private static void ValidateCoordinates(double? latitude, double? longitude)
    {
        if (latitude.HasValue != longitude.HasValue)
        {
            throw new ArgumentException("Cần cung cấp đầy đủ cả Latitude và Longitude.");
        }

        if (latitude.HasValue && (!double.IsFinite(latitude.Value) || latitude.Value < -90 || latitude.Value > 90))
        {
            throw new ArgumentException("Latitude không hợp lệ (-90 đến 90).");
        }

        if (longitude.HasValue && (!double.IsFinite(longitude.Value) || longitude.Value < -180 || longitude.Value > 180))
        {
            throw new ArgumentException("Longitude không hợp lệ (-180 đến 180).");
        }
    }

    private static string? NormalizeSortBy(string? sortBy, string? sortOrder)
    {
        if (!string.IsNullOrWhiteSpace(sortOrder))
        {
            var normalizedOrder = sortOrder.Trim().ToLowerInvariant();
            if (normalizedOrder is not ("asc" or "desc"))
            {
                throw new ArgumentException("SortOrder phải là 'asc' hoặc 'desc'.");
            }
        }

        if (string.IsNullOrWhiteSpace(sortBy))
        {
            return null;
        }

        var desc = string.Equals(sortOrder?.Trim(), "desc", StringComparison.OrdinalIgnoreCase);
        var token = sortBy.Trim().ToLowerInvariant();

        return token switch
        {
            "distance" => desc ? "distance_desc" : "distance_asc",
            "price" => desc ? "price_desc" : "price_asc",
            "area" => desc ? "area_desc" : "area_asc",
            "priceasc" or "price_asc" => "price_asc",
            "pricedesc" or "price_desc" => "price_desc",
            "areaasc" or "area_asc" => "area_asc",
            "areadesc" or "area_desc" => "area_desc",
            "distanceasc" or "distance_asc" => "distance_asc",
            "distancedesc" or "distance_desc" => "distance_desc",
            "newest" => "newest",
            _ => throw new ArgumentException($"SortBy '{sortBy}' không hợp lệ.")
        };
    }

    public void ValidateResolvedQuery(SearchRoomsQuery query)
    {
        if (query.PageNumber < 1)
        {
            throw new ArgumentException("PageNumber phải lớn hơn hoặc bằng 1.");
        }

        if (query.PageNumber > SearchRoomsUseCase.MaxPageNumber)
        {
            throw new ArgumentException($"PageNumber không được vượt quá {SearchRoomsUseCase.MaxPageNumber}.");
        }

        if (query.PageSize < 1)
        {
            throw new ArgumentException("PageSize phải lớn hơn hoặc bằng 1.");
        }

        if (query.PageSize > SearchRoomsQuery.MaxPageSize)
        {
            throw new ArgumentException($"PageSize không được vượt quá {SearchRoomsQuery.MaxPageSize}.");
        }

        if (query.MinPrice.HasValue && query.MaxPrice.HasValue && query.MinPrice.Value > query.MaxPrice.Value)
        {
            throw new ArgumentException("MinPrice không được lớn hơn MaxPrice.");
        }

        if (query.MinPrice.HasValue && query.MinPrice.Value < 0)
        {
            throw new ArgumentException("MinPrice không được âm.");
        }

        if (query.MaxPrice.HasValue && query.MaxPrice.Value < 0)
        {
            throw new ArgumentException("MaxPrice không được âm.");
        }

        if (query.MinArea.HasValue && query.MaxArea.HasValue && query.MinArea.Value > query.MaxArea.Value)
        {
            throw new ArgumentException("MinArea không được lớn hơn MaxArea.");
        }

        if (query.MinArea.HasValue && query.MinArea.Value < 0)
        {
            throw new ArgumentException("MinArea không được âm.");
        }

        if (query.MaxArea.HasValue && query.MaxArea.Value < 0)
        {
            throw new ArgumentException("MaxArea không được âm.");
        }

        if (query.RadiusInKm.HasValue && query.RadiusInKm.Value <= 0)
        {
            throw new ArgumentException("RadiusInKm phải lớn hơn 0.");
        }

        if (query.RadiusInKm.HasValue && (!query.Latitude.HasValue || !query.Longitude.HasValue))
        {
            throw new ArgumentException("Tọa độ Latitude và Longitude là bắt buộc khi sử dụng lọc theo bán kính RadiusInKm.");
        }

        var isDistanceSort = string.Equals(query.SortBy, "distance_asc", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(query.SortBy, "distance_desc", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(query.SortBy, "DistanceAsc", StringComparison.OrdinalIgnoreCase);

        if (isDistanceSort && (!query.Latitude.HasValue || !query.Longitude.HasValue))
        {
            throw new ArgumentException("Tọa độ Latitude và Longitude là bắt buộc khi sắp xếp theo khoảng cách.");
        }
    }

    public static void ValidateLegacyPageSize(int pageSize)
    {
        if (pageSize > 50)
        {
            throw new ArgumentException("PageSize không được vượt quá 50.");
        }
    }
}
