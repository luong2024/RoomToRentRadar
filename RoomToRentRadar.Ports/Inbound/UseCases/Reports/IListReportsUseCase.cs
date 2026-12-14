using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Reports;

/// <summary>List the Admin report moderation queue (<c>operationId: listReports</c>, UC-42, BR-RPT-05).</summary>
public interface IListReportsUseCase
{
    Task<PagedResult<ReportDto>> ExecuteAsync(ListReportsQuery query, CancellationToken ct = default);
}
