using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: getAdminDashboardSummary</c> (US21 AC1, BR-ADM-05).
/// </summary>
public sealed class GetAdminDashboardSummaryUseCase : IGetAdminDashboardSummaryUseCase
{
    private readonly IAdminDashboardQueryRepository _queryRepository;
    private readonly IClock _clock;

    public GetAdminDashboardSummaryUseCase(
        IAdminDashboardQueryRepository queryRepository,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(queryRepository);
        ArgumentNullException.ThrowIfNull(clock);
        _queryRepository = queryRepository;
        _clock = clock;
    }

    public async Task<AdminDashboardSummaryDto> ExecuteAsync(CancellationToken ct = default)
    {
        var summary = await _queryRepository.GetSummaryAsync(ct).ConfigureAwait(false);
        return summary with { GeneratedAtUtc = _clock.UtcNow };
    }
}
