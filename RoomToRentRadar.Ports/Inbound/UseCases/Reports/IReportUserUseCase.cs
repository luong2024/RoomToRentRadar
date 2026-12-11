using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Reports;

/// <summary>File a moderation report against a user account (<c>operationId: reportUser</c>, US18 AC1–AC2, UC-19, BR-RPT-01..03, BR-RPT-06).</summary>
public interface IReportUserUseCase
{
    Task<ReportCreatedDto> ExecuteAsync(ReportUserCommand command, CancellationToken ct = default);
}
