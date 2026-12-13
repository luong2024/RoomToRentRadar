using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.Mappers;

/// <summary>Projects persistence report rows onto OpenAPI response DTOs (US12, US18).</summary>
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
            ResolutionNote: row.ResolutionNote,
            TargetType: row.TargetType,
            TargetUserId: row.TargetUserId,
            TargetUserName: row.TargetUserName,
            TargetUserRole: row.TargetUserRole);
    }

    public static MyReportDto ToMyReportDto(MyReportRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new MyReportDto(
            Id: row.Id,
            TargetType: row.TargetType,
            TargetId: row.TargetId,
            TargetSummary: row.TargetSummary,
            Reason: row.Reason,
            Note: row.Note,
            Status: row.Status,
            CreatedAtUtc: row.CreatedAtUtc,
            ResolvedAtUtc: row.ResolvedAtUtc,
            ResolutionNote: row.ResolutionNote);
    }
}
