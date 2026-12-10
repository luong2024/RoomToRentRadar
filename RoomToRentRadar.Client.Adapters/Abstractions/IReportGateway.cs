using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>
/// Listing and user reports plus caller report history (<c>reportRoom</c>, <c>reportUser</c>,
/// <c>listMyReports</c> of <c>docs/api/openapi.yaml</c>, US12, US18, BR-RPT-01..07).
/// </summary>
public interface IReportGateway
{
    [ApiOperation("reportRoom")]
    Task<ReportCreatedDto> ReportRoomAsync(string roomId, CreateReportRequest request, CancellationToken ct = default);

    [ApiOperation("reportUser")]
    Task<ReportCreatedDto> ReportUserAsync(string userId, CreateReportRequest request, CancellationToken ct = default);

    [ApiOperation("listMyReports")]
    Task<PagedResult<MyReportDto>> ListMyReportsAsync(
        ReportStatus? status = null,
        ReportTargetType? targetType = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default);
}
