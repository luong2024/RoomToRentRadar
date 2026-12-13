using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Refit;
using RoomToRentRadar.Models;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadar.Services;

/// <summary>
/// Gọi POST /api/v1/compare/ai-summary (T14.1); tự fallback sang tính điểm deterministic offline.
/// </summary>
public sealed class CompareAiService : ICompareAiService
{
    private readonly ICompareAiApiService _apiService;
    private readonly MockCompareAiService _mockService;
    private readonly ILogger<CompareAiService> _logger;

    public CompareAiService(
        ICompareAiApiService apiService,
        MockCompareAiService mockService,
        ILogger<CompareAiService> logger)
    {
        _apiService = apiService;
        _mockService = mockService;
        _logger = logger;
    }

    public async Task<RoomComparisonAiVerdict> GenerateVerdictAsync(
        RoomComparisonItemModel roomA,
        RoomComparisonItemModel roomB,
        CancellationToken cancellationToken = default)
    {
        var fallback = RoomComparisonScoreHelper.BuildDeterministicVerdict(roomA, roomB, isFromLiveApi: false);

        try
        {
            var api = await _apiService.GenerateSummaryAsync(
                new CompareAiSummaryRequestContract { RoomIds = [roomA.Id, roomB.Id] },
                cancellationToken);

            return fallback with
            {
                OverallSuggestion = string.IsNullOrWhiteSpace(api.OverallSuggestion) ? fallback.OverallSuggestion : api.OverallSuggestion,
                CostBullet = string.IsNullOrWhiteSpace(api.CostBullet) ? fallback.CostBullet : api.CostBullet,
                DistanceBullet = string.IsNullOrWhiteSpace(api.DistanceBullet) ? fallback.DistanceBullet : api.DistanceBullet,
                SpaceBullet = string.IsNullOrWhiteSpace(api.SpaceBullet) ? fallback.SpaceBullet : api.SpaceBullet,
                SourceNote = string.IsNullOrWhiteSpace(api.SourceNote) ? "Phân tích từ API T14.1 trực tuyến" : api.SourceNote,
                IsFromLiveApi = true
            };
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                 && ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            _logger.LogWarning(ex, "API T14.1 chưa khả dụng. Dùng phân tích deterministic offline.");
            return await _mockService.GenerateVerdictAsync(roomA, roomB, cancellationToken);
        }
    }
}
