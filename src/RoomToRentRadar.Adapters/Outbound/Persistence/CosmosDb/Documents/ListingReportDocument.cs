using Newtonsoft.Json;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed class ListingReportDocument
{
    public const string ReportDocumentType = "report";
    public const string ActiveLockDocumentType = "active-lock";

    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("documentType")]
    public string DocumentType { get; set; } = ReportDocumentType;

    [JsonProperty("roomId")]
    public string RoomId { get; set; } = string.Empty;

    [JsonProperty("roomTitleSnapshot")]
    public string RoomTitleSnapshot { get; set; } = string.Empty;

    [JsonProperty("roomLandlordId")]
    public Guid? RoomLandlordId { get; set; }

    [JsonProperty("reporterUserId")]
    public Guid ReporterUserId { get; set; }

    [JsonProperty("reason")]
    public int Reason { get; set; }

    [JsonProperty("note")]
    public string? Note { get; set; }

    [JsonProperty("status")]
    public int Status { get; set; }

    [JsonProperty("createdAtUtc")]
    public DateTimeOffset CreatedAtUtc { get; set; }

    [JsonProperty("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; set; }

    [JsonProperty("reviewedByUserId")]
    public Guid? ReviewedByUserId { get; set; }

    [JsonProperty("reviewedAtUtc")]
    public DateTimeOffset? ReviewedAtUtc { get; set; }

    [JsonProperty("resolutionNote")]
    public string? ResolutionNote { get; set; }

    [JsonProperty("_etag")]
    public string? ETag { get; set; }

    public static ListingReportDocument FromDomain(ListingReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        return new ListingReportDocument
        {
            Id = report.Id,
            DocumentType = ReportDocumentType,
            RoomId = report.RoomId,
            RoomTitleSnapshot = report.RoomTitleSnapshot,
            RoomLandlordId = report.RoomLandlordId,
            ReporterUserId = report.ReporterUserId,
            Reason = (int)report.Reason,
            Note = report.Note,
            Status = (int)report.Status,
            CreatedAtUtc = report.CreatedAtUtc,
            UpdatedAtUtc = report.UpdatedAtUtc,
            ReviewedByUserId = report.ReviewedByUserId,
            ReviewedAtUtc = report.ReviewedAtUtc,
            ResolutionNote = report.ResolutionNote,
            ETag = report.ETag
        };
    }

    public ListingReport ToDomain() =>
        ListingReport.Rehydrate(
            Id,
            RoomId,
            RoomTitleSnapshot,
            RoomLandlordId,
            ReporterUserId,
            (ReportReason)Reason,
            Note,
            (ReportStatus)Status,
            CreatedAtUtc,
            UpdatedAtUtc,
            ReviewedByUserId,
            ReviewedAtUtc,
            ResolutionNote,
            ETag);

    public static string BuildActiveLockId(string roomId, Guid reporterUserId) =>
        $"report-lock:{roomId.Trim()}:{reporterUserId:N}";

    public static ListingReportDocument CreateActiveLock(
        string roomId,
        Guid reporterUserId,
        string reportId,
        DateTimeOffset utcNow) =>
        new()
        {
            Id = BuildActiveLockId(roomId, reporterUserId),
            DocumentType = ActiveLockDocumentType,
            RoomId = roomId.Trim(),
            RoomTitleSnapshot = string.Empty,
            ReporterUserId = reporterUserId,
            Note = reportId,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
}
