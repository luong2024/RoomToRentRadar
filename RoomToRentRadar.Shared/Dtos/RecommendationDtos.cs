namespace RoomToRentRadar.Shared.Dtos;

/// <summary>US13 / T13.2 — giới hạn số phòng gợi ý trả về ("Một số phòng trọ có thể bạn sẽ quan tâm").</summary>
public static class RecommendationRules
{
    public const int MinItems = 2;

    public const int MaxItems = 4;

    /// <summary>Đưa số lượng client yêu cầu về khoảng [2, 4]; null = lấy tối đa.</summary>
    public static int ClampLimit(int? requested) =>
        Math.Clamp(requested ?? MaxItems, MinItems, MaxItems);
}

/// <summary>Phản hồi GET /api/v1/favourites/recommendations.</summary>
public sealed class FavouriteRecommendationsResponse
{
    public string UserId { get; set; } = string.Empty;

    /// <summary>true = gợi ý theo hồ sơ giá/khoảng cách của các phòng đã lưu; false = chưa lưu phòng nào, gợi ý phòng gần trường nhất.</summary>
    public bool BasedOnFavourites { get; set; }

    /// <summary>Số phòng đã lưu được dùng để dựng hồ sơ.</summary>
    public int SavedCount { get; set; }

    /// <summary>Hồ sơ sở thích suy ra từ các phòng đã lưu (null khi chưa lưu phòng nào).</summary>
    public RecommendationProfileDto? Profile { get; set; }

    public List<RecommendedListingDto> Items { get; set; } = [];

    public string Message { get; set; } = string.Empty;
}

/// <summary>Khoảng giá và khoảng cách người dùng hay chọn, suy ra từ danh sách yêu thích.</summary>
public sealed class RecommendationProfileDto
{
    public string CampusId { get; set; } = CampusIds.Default;

    public decimal MinRent { get; set; }

    public decimal MaxRent { get; set; }

    /// <summary>Giá trung bình các phòng đã lưu (giá tại thời điểm lưu).</summary>
    public decimal TargetRent { get; set; }

    public double MaxDistanceMeters { get; set; }

    public List<string> RoomTypes { get; set; } = [];
}

/// <summary>Một phòng gợi ý kèm điểm phù hợp (0-100) và lý do hiển thị cho sinh viên.</summary>
public sealed class RecommendedListingDto
{
    public ListingCardDto Listing { get; set; } = new();

    public double MatchScore { get; set; }

    /// <summary>true khi phòng nằm trong khoảng giá hoặc khoảng cách của hồ sơ.</summary>
    public bool MatchesProfile { get; set; }

    public List<string> Reasons { get; set; } = [];
}
