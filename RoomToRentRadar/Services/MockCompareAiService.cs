using System.Threading;
using System.Threading.Tasks;
using RoomToRentRadar.Models;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadar.Services;

/// <summary>
/// Tạo phân tích so sánh A vs B offline khi API T14.1 chưa khả dụng.
/// </summary>
public sealed class MockCompareAiService : ICompareAiService
{
    public Task<RoomComparisonAiVerdict> GenerateVerdictAsync(
        RoomComparisonItemModel roomA,
        RoomComparisonItemModel roomB,
        CancellationToken cancellationToken = default)
        => Task.FromResult(RoomComparisonScoreHelper.BuildDeterministicVerdict(roomA, roomB, isFromLiveApi: false));
}
