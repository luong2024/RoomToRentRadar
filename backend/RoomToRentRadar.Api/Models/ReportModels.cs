using System.ComponentModel.DataAnnotations;

namespace RoomToRentRadar.Api.Models
{
    // ============================================================================
    // US13 / T13.1 — MVC Request/Response DTOs for ReportsController.
    // ============================================================================

    /// <summary>Body of POST /api/reports.</summary>
    public sealed record SubmitReportRequest(
        [Range(1, int.MaxValue, ErrorMessage = "RoomId không hợp lệ.")]
        int RoomId,

        [Required(ErrorMessage = "Vui lòng chọn lý do báo cáo.")]
        [StringLength(120, ErrorMessage = "Lý do tối đa 120 ký tự.")]
        string Reason,

        [StringLength(1000, ErrorMessage = "Ghi chú tối đa 1000 ký tự.")]
        string? Note);

    /// <summary>Response representing a queued listing report.</summary>
    public sealed record ReportResponse(
        int Id,
        int RoomId,
        int ReporterUserId,
        string Reason,
        string Note,
        string Status,
        string CreatedAt);
}
