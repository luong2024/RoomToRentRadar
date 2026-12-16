using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

public interface IGetAdminDashboardSummaryUseCase
{
    Task<AdminDashboardSummaryDto> ExecuteAsync(CancellationToken ct = default);
}
