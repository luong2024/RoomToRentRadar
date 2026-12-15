using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Reports;

public interface IGetReportDetailUseCase
{
    Task<ReportDetailDto> ExecuteAsync(string reportId, CancellationToken ct = default);
}
