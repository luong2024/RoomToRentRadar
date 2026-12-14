using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Reports;

/// <summary>Dismiss or act on a listing report (<c>operationId: resolveReport</c>, UC-42, BR-RPT-04).</summary>
public interface IResolveReportUseCase
{
    Task<ReportDto> ExecuteAsync(ResolveReportCommand command, CancellationToken ct = default);
}
