using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Refit;

namespace RoomToRentRadar.Services;

public sealed class CompareAiSummaryRequestContract
{
    [JsonPropertyName("roomIds")]
    public List<string> RoomIds { get; set; } = [];
}

public sealed class CompareAiSummaryResponseContract
{
    [JsonPropertyName("overallSuggestion")]
    public string OverallSuggestion { get; set; } = string.Empty;

    [JsonPropertyName("costBullet")]
    public string CostBullet { get; set; } = string.Empty;

    [JsonPropertyName("distanceBullet")]
    public string DistanceBullet { get; set; } = string.Empty;

    [JsonPropertyName("spaceBullet")]
    public string SpaceBullet { get; set; } = string.Empty;

    [JsonPropertyName("sourceNote")]
    public string SourceNote { get; set; } = string.Empty;
}

public interface ICompareAiApiService
{
    [Post("/api/v1/compare/ai-summary")]
    Task<CompareAiSummaryResponseContract> GenerateSummaryAsync(
        [Body] CompareAiSummaryRequestContract request,
        CancellationToken cancellationToken = default);
}
