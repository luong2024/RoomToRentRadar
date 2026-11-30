using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Reports;

internal static class ListingReportMappingExtensions
{
    internal static ModerationReportItemDto ToModerationDto(this ListingReport report) =>
        new(
            report.Id,
            report.RoomId,
            report.RoomTitleSnapshot,
            report.RoomLandlordId,
            report.ReporterUserId,
            report.Reason,
            report.Note,
            report.Status,
            report.CreatedAtUtc,
            report.UpdatedAtUtc,
            report.ReviewedByUserId,
            report.ReviewedAtUtc,
            report.ResolutionNote,
            report.ETag);
}
