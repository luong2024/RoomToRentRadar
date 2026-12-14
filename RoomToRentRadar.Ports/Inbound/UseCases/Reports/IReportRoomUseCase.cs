using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Reports;

/// <summary>File a moderation report against a listing (<c>operationId: reportRoom</c>, UC-15, BR-RPT-01..03).</summary>
public interface IReportRoomUseCase
{
    Task<ReportCreatedDto> ExecuteAsync(ReportRoomCommand command, CancellationToken ct = default);
}
