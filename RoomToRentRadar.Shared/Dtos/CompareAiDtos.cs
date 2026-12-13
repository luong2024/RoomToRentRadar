namespace RoomToRentRadar.Shared.Dtos;

/// <summary>Khóa 3 trục chấm điểm khi so sánh 2 phòng (US14 T14.1).</summary>
public static class CompareAxisKeys
{
    public const string Cost = "cost";
    public const string Distance = "distance";
    public const string Space = "space";
}

/// <summary>Bên thắng của một trục / tổng: "A", "B" hoặc "Tie" (chênh dưới 0,3 điểm).</summary>
public static class CompareWinner
{
    public const string A = "A";
    public const string B = "B";
    public const string Tie = "Tie";
}

/// <summary>Nguồn của đoạn tóm tắt: "ai" (LLM viết) hoặc "rule" (sinh theo luật khi AI tắt/lỗi).</summary>
public static class CompareSummarySource
{
    public const string Ai = "ai";
    public const string Rule = "rule";
}

/// <summary>Body POST /api/v1/compare/ai-summary.</summary>
public sealed class CompareAiSummaryRequest
{
    public string RoomAId { get; set; } = string.Empty;

    public string RoomBId { get; set; } = string.Empty;
}

public sealed class CompareAiSummaryResponse
{
    public ComparedRoomDto RoomA { get; set; } = new();

    public ComparedRoomDto RoomB { get; set; } = new();

    /// <summary>3 trục theo thứ tự: chi phí, khoảng cách tới ICTU, không gian &amp; tiện ích.</summary>
    public List<CompareAxisDto> Axes { get; set; } = [];

    /// <summary>"A", "B" hoặc "Tie" theo điểm tổng.</summary>
    public string Winner { get; set; } = CompareWinner.Tie;

    /// <summary>Id phòng nên chọn; null khi hai phòng ngang điểm.</summary>
    public string? RecommendedRoomId { get; set; }

    /// <summary>Đoạn "Tóm tắt &amp; Đánh giá AI" hiển thị cho sinh viên.</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary><see cref="CompareSummarySource.Ai"/> hoặc <see cref="CompareSummarySource.Rule"/>.</summary>
    public string SummarySource { get; set; } = CompareSummarySource.Rule;

    /// <summary>Các ý so sánh theo luật (luôn có, kể cả khi AI viết tóm tắt) để UI hiển thị gạch đầu dòng.</summary>
    public List<string> Highlights { get; set; } = [];

    public DateTimeOffset GeneratedAt { get; set; }
}

public sealed class ComparedRoomDto
{
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public decimal Rent { get; set; }

    public double Area { get; set; }

    public double DistanceMeters { get; set; }

    public int AmenitiesCount { get; set; }

    public string ThumbnailUrl { get; set; } = string.Empty;

    public double CostScore { get; set; }

    public double DistanceScore { get; set; }

    public double SpaceScore { get; set; }

    /// <summary>Trung bình 3 trục, thang /10.</summary>
    public double OverallScore { get; set; }
}

/// <summary>Một thanh điểm ngang trên UI: điểm /10 của A và B và bên thắng.</summary>
public sealed class CompareAxisDto
{
    public string Key { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public double ScoreA { get; set; }

    public double ScoreB { get; set; }

    public string Winner { get; set; } = CompareWinner.Tie;
}
