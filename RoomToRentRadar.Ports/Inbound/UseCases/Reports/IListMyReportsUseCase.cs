using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Reports;

/// <summary>List reports submitted by the authenticated caller (<c>operationId: listMyReports</c>, US18 AC3, UC-26, BR-RPT-07).</summary>
public interface IListMyReportsUseCase
{
    Task<PagedResult<MyReportDto>> ExecuteAsync(ListMyReportsQuery query, CancellationToken ct = default);
}
