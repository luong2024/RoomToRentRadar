using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.Mappers;

/// <summary>Projects persistence <see cref="ReportQueueRow"/> rows onto the OpenAPI <see cref="ReportDto"/>.</summary>
internal static class ReportMapper
{
    public static ReportDto ToDto(ReportQueueRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new ReportDto(
            Id: row.Id,
            RoomId: row.RoomId,
            RoomTitle: row.RoomTitle,
            RoomStatus: row.RoomStatus,
            ReporterId: row.ReporterId,
            ReporterName: row.ReporterName,
            Reason: row.Reason,
            Note: row.Note,
            Status: row.Status,
            IsHighPriority: row.IsHighPriority,
            CreatedAtUtc: row.CreatedAtUtc,
            ResolvedAtUtc: row.ResolvedAtUtc,
            ResolutionNote: row.ResolutionNote);
    }
}
