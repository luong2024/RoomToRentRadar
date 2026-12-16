using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using RoomToRentRadar.Models;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadar.Models.Contracts;

/// <summary>Khóa 3 trục chấm điểm khớp với <c>CompareAxisKeys</c> của Backend T14.1.</summary>
public static class CompareAxisKeysContract
{
    public const string Cost = "cost";
    public const string Distance = "distance";
    public const string Space = "space";
}

/// <summary>Body gửi lên <c>POST /api/v1/compare/ai-summary</c> khớp <c>CompareAiSummaryRequest</c> (T14.1).</summary>
public sealed class CompareAiSummaryRequestContract
{
    [JsonPropertyName("roomAId")]
    public string RoomAId { get; set; } = string.Empty;

    [JsonPropertyName("roomBId")]
    public string RoomBId { get; set; } = string.Empty;
}

/// <summary>Response trả về từ <c>POST /api/v1/compare/ai-summary</c> khớp <c>CompareAiSummaryResponse</c> (T14.1).</summary>
public sealed class CompareAiSummaryResponseContract
{
    [JsonPropertyName("roomA")]
    public ComparedRoomContract RoomA { get; set; } = new();

    [JsonPropertyName("roomB")]
    public ComparedRoomContract RoomB { get; set; } = new();

    [JsonPropertyName("axes")]
    public List<CompareAxisContract> Axes { get; set; } = [];

    [JsonPropertyName("winner")]
    public string Winner { get; set; } = "Tie";

    [JsonPropertyName("recommendedRoomId")]
    public string? RecommendedRoomId { get; set; }

    [JsonPropertyName("summary")]
    public string Summary { get; set; } = string.Empty;

    [JsonPropertyName("summarySource")]
    public string SummarySource { get; set; } = "rule";

    [JsonPropertyName("highlights")]
    public List<string> Highlights { get; set; } = [];

    [JsonPropertyName("generatedAt")]
    public DateTimeOffset GeneratedAt { get; set; }
}

public sealed class ComparedRoomContract
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("rent")]
    public decimal Rent { get; set; }

    [JsonPropertyName("area")]
    public double Area { get; set; }

    [JsonPropertyName("distanceMeters")]
    public double DistanceMeters { get; set; }

    [JsonPropertyName("amenitiesCount")]
    public int AmenitiesCount { get; set; }

    [JsonPropertyName("thumbnailUrl")]
    public string ThumbnailUrl { get; set; } = string.Empty;

    [JsonPropertyName("costScore")]
    public double CostScore { get; set; }

    [JsonPropertyName("distanceScore")]
    public double DistanceScore { get; set; }

    [JsonPropertyName("spaceScore")]
    public double SpaceScore { get; set; }

    [JsonPropertyName("overallScore")]
    public double OverallScore { get; set; }
}

public sealed class CompareAxisContract
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("scoreA")]
    public double ScoreA { get; set; }

    [JsonPropertyName("scoreB")]
    public double ScoreB { get; set; }

    [JsonPropertyName("winner")]
    public string Winner { get; set; } = "Tie";
}

public static class CompareAiContractMapper
{
    public static RoomComparisonAiVerdict MapToVerdict(
        CompareAiSummaryResponseContract api,
        RoomComparisonItemModel roomA,
        RoomComparisonItemModel roomB,
        RoomComparisonAiVerdict fallback)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(roomA);
        ArgumentNullException.ThrowIfNull(roomB);
        ArgumentNullException.ThrowIfNull(fallback);

        var scoreA = ResolveScoreBreakdown(api.RoomA, api.Axes, isRoomA: true, fallback.ScoreA);
        var scoreB = ResolveScoreBreakdown(api.RoomB, api.Axes, isRoomA: false, fallback.ScoreB);

        var winnerTitle = api.Winner?.Trim().ToUpperInvariant() switch
        {
            "A" => !string.IsNullOrWhiteSpace(api.RoomA?.Title) ? api.RoomA.Title : roomA.Title,
            "B" => !string.IsNullOrWhiteSpace(api.RoomB?.Title) ? api.RoomB.Title : roomB.Title,
            _ => scoreA.OverallScore >= scoreB.OverallScore ? roomA.Title : roomB.Title
        };
        var winnerOverall = Math.Max(scoreA.OverallScore, scoreB.OverallScore);

        var highlights = api.Highlights?.Where(h => !string.IsNullOrWhiteSpace(h)).ToList() ?? [];
        var costBullet = highlights.Count > 0 ? highlights[0] : fallback.CostBullet;
        var distanceBullet = highlights.Count > 1 ? highlights[1] : fallback.DistanceBullet;
        var spaceBullet = highlights.Count > 2 ? highlights[2] : fallback.SpaceBullet;

        var sourceNote = string.Equals(api.SummarySource, "ai", StringComparison.OrdinalIgnoreCase)
            ? "Phân tích từ AI (Claude) qua API T14.1"
            : "Phân tích theo tiêu chí từ API T14.1";

        return new RoomComparisonAiVerdict(
            ScoreA: scoreA,
            ScoreB: scoreB,
            WinnerTitle: winnerTitle,
            WinnerOverallScore: winnerOverall,
            OverallSuggestion: string.IsNullOrWhiteSpace(api.Summary) ? fallback.OverallSuggestion : api.Summary,
            CostBullet: costBullet,
            DistanceBullet: distanceBullet,
            SpaceBullet: spaceBullet,
            SourceNote: sourceNote,
            IsFromLiveApi: true);
    }

    private static RoomScoreBreakdown ResolveScoreBreakdown(
        ComparedRoomContract? roomDto,
        IReadOnlyList<CompareAxisContract>? axes,
        bool isRoomA,
        RoomScoreBreakdown fallback)
    {
        var costAxis = FindAxisScore(axes, CompareAxisKeysContract.Cost, isRoomA);
        var distAxis = FindAxisScore(axes, CompareAxisKeysContract.Distance, isRoomA);
        var spaceAxis = FindAxisScore(axes, CompareAxisKeysContract.Space, isRoomA);

        var cost = roomDto is { CostScore: > 0 } ? roomDto.CostScore : (costAxis ?? fallback.CostScore);
        var distance = roomDto is { DistanceScore: > 0 } ? roomDto.DistanceScore : (distAxis ?? fallback.DistanceScore);
        var space = roomDto is { SpaceScore: > 0 } ? roomDto.SpaceScore : (spaceAxis ?? fallback.SpaceScore);
        var overall = roomDto is { OverallScore: > 0 }
            ? roomDto.OverallScore
            : Math.Round((cost + distance + space) / 3.0, 1);

        return new RoomScoreBreakdown(cost, distance, space, overall);
    }

    private static double? FindAxisScore(IReadOnlyList<CompareAxisContract>? axes, string key, bool isRoomA)
    {
        if (axes is null || axes.Count == 0) return null;
        var axis = axes.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
        if (axis is null) return null;
        var val = isRoomA ? axis.ScoreA : axis.ScoreB;
        return val > 0 ? val : null;
    }
}
