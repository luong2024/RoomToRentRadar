namespace RoomToRentRadar.Shared.Dtos;

/// <summary>
/// US13 — 5 mức đánh giá an ninh/khu vực trên bản đồ (MAUI T13.3 tô màu theo <see cref="SafetyZoneTierInfo.ColorHex"/>).
/// Thứ tự <see cref="All"/> = level 1..5 (từ rủi ro cao tới đánh giá cao).
/// </summary>
public static class SafetyZoneTiers
{
    public const string RiskHigh = "risk-high";
    public const string RiskMid = "risk-mid";
    public const string RiskLow = "risk-low";
    public const string Good = "good";
    public const string High = "high";

    public static readonly IReadOnlyList<SafetyZoneTierInfo> Legend =
    [
        new(RiskHigh, 1, "Rủi ro cao", "Đỏ đậm", "#B91C1C", "Đã ghi nhận nhiều sự cố mất trộm / mất an ninh; hạn chế đi lại khuya."),
        new(RiskMid, 2, "Rủi ro trung bình", "Cam", "#F97316", "Có sự cố rải rác; nên chọn phòng có cổng khóa và camera."),
        new(RiskLow, 3, "Rủi ro thấp", "Vàng", "#EAB308", "Tương đối yên tĩnh; một số đoạn đường thiếu đèn chiếu sáng."),
        new(Good, 4, "Khá an toàn", "Xanh nước biển", "#2563EB", "Đông dân cư, có chiếu sáng; gần trục đường chính."),
        new(High, 5, "Đánh giá cao", "Xanh lá cây", "#16A34A", "An ninh tốt, gần trường/KTX, có bảo vệ hoặc công an khu vực.")
    ];

    public static IReadOnlyList<string> All { get; } = Legend.Select(t => t.Tier).ToArray();

    /// <summary>Chuẩn hóa không phân biệt hoa thường; null nếu không hợp lệ.</summary>
    public static string? Normalize(string? tier) =>
        All.FirstOrDefault(t => string.Equals(t, tier?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static SafetyZoneTierInfo Get(string tier) =>
        Legend.FirstOrDefault(t => string.Equals(t.Tier, tier, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentOutOfRangeException(nameof(tier), tier, "Mức an ninh không hợp lệ.");
}

/// <summary>Một mục chú giải (legend) — MAUI hiển thị thanh chú giải 5 màu.</summary>
public sealed record SafetyZoneTierInfo(
    string Tier,
    int Level,
    string Label,
    string ColorName,
    string ColorHex,
    string Description);

/// <summary>GeoJSON Polygon: <c>coordinates</c> là danh sách ring, mỗi điểm [longitude, latitude].</summary>
public sealed class GeoJsonPolygonDto
{
    public string Type { get; set; } = "Polygon";

    public List<List<double[]>> Coordinates { get; set; } = [];
}

/// <summary>Thuộc tính của một vùng (GeoJSON Feature.properties).</summary>
public sealed class SafetyZonePropertiesDto
{
    public string ZoneId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Tier { get; set; } = SafetyZoneTiers.Good;

    /// <summary>1 (rủi ro cao) .. 5 (đánh giá cao).</summary>
    public int Level { get; set; }

    public string Label { get; set; } = string.Empty;

    public string ColorHex { get; set; } = string.Empty;

    /// <summary>Độ mờ khuyến nghị khi tô vùng trên bản đồ.</summary>
    public double FillOpacity { get; set; } = 0.35;

    /// <summary>Điểm an ninh /10 — dùng chung cho bảng so sánh (US10 AC2 "security score").</summary>
    public double SafetyScore { get; set; }

    /// <summary>Ghi chú đánh giá khu vực (US13 AC2 — hiện khi chạm vào vùng).</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Khoảng cách (mét) từ tâm vùng tới campus đang chọn.</summary>
    public double DistanceToCampusMeters { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>GeoJSON Feature của một vùng an ninh.</summary>
public sealed class SafetyZoneFeatureDto
{
    public string Type { get; set; } = "Feature";

    public string Id { get; set; } = string.Empty;

    public GeoJsonPolygonDto Geometry { get; set; } = new();

    public SafetyZonePropertiesDto Properties { get; set; } = new();
}

/// <summary>Response của GET /api/v1/map/safety-zones (GeoJSON FeatureCollection + chú giải).</summary>
public sealed class SafetyZoneCollectionDto
{
    public string Type { get; set; } = "FeatureCollection";

    public string CampusId { get; set; } = CampusIds.Default;

    public string? TierFilter { get; set; }

    public List<SafetyZoneFeatureDto> Features { get; set; } = [];

    public IReadOnlyList<SafetyZoneTierInfo> Legend { get; set; } = SafetyZoneTiers.Legend;

    /// <summary>Nguồn dữ liệu / lưu ý hiển thị dưới thanh chú giải.</summary>
    public string Disclaimer { get; set; } = string.Empty;
}
