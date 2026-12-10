using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Models;

/// <summary>
/// US12 / T12.1 — báo cáo tin đăng sai sự thật, lưu trong container ModerationReports
/// (Partition Key: /listingId) cạnh <see cref="ModerationAuditDocument"/>, phân biệt bằng <see cref="DocumentType"/>.
/// </summary>
public sealed class ListingReportDocument
{
    public const string Type = "ListingReport";

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string ListingId { get; set; } = string.Empty;

    public string DocumentType { get; set; } = Type;

    public string ReporterId { get; set; } = string.Empty;

    public string Reason { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;

    public string Status { get; set; } = ListingReportStatus.Open;

    public DateTimeOffset CreatedAt { get; set; }

    public string? ResolvedBy { get; set; }

    public string? ResolutionNote { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }
}
