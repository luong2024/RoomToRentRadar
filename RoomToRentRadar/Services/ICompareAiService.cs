using System.Threading;
using System.Threading.Tasks;
using RoomToRentRadar.Models;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadar.Services;

public interface ICompareAiService
{
    Task<RoomComparisonAiVerdict> GenerateVerdictAsync(
        RoomComparisonItemModel roomA,
        RoomComparisonItemModel roomB,
        CancellationToken cancellationToken = default);
}
