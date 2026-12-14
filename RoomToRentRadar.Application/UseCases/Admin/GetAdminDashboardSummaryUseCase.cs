using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: getAdminDashboardSummary</c> (US21 AC1, BR-ADM-05).
/// </summary>
public sealed class GetAdminDashboardSummaryUseCase : IGetAdminDashboardSummaryUseCase
{
    private readonly IAdminDashboardQueryRepository _queryRepository;

    public GetAdminDashboardSummaryUseCase(IAdminDashboardQueryRepository queryRepository)
    {
        ArgumentNullException.ThrowIfNull(queryRepository);
        _queryRepository = queryRepository;
    }

    public Task<AdminDashboardSummaryDto> ExecuteAsync(CancellationToken ct = default) =>
        _queryRepository.GetSummaryAsync(ct);
}
