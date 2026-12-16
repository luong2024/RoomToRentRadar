using System.Threading;
using System.Threading.Tasks;
using Refit;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

public interface ICompareAiApiService
{
    [Post("/api/v1/compare/ai-summary")]
    Task<CompareAiSummaryResponseContract> GenerateSummaryAsync(
        [Body] CompareAiSummaryRequestContract request,
        CancellationToken cancellationToken = default);
}
