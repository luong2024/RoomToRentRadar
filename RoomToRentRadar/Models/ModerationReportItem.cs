using System.Globalization;
using RoomToRentRadar.Shared.Moderation;
using RoomToRentRadar.Shared.Reports;

namespace RoomToRentRadar.Models;

public sealed class ModerationReportItem
{
    public ModerationReportItem(ModerationReportDetailDto report)
    {
        Id = report.Id;
        ReasonText = ModerationReportText.ForReason(report.Reason);
        Status = report.Status;
        StatusText = ModerationReportText.ForReportStatus(report.Status);
        IsActive = report.Status is ListingReportStatus.Open or ListingReportStatus.InReview;
        Details = string.IsNullOrWhiteSpace(report.Details)
            ? "Không có mô tả thêm"
            : report.Details.Trim();
        CreatedText = string.Create(
            CultureInfo.InvariantCulture,
            $"Gửi lúc {report.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm}");
        ReporterText = $"Người báo cáo: {report.ReporterId.ToString("N")[..8]}";
        ClaimedByUserId = report.ClaimedByUserId;
        ClaimedUntilUtc = report.ClaimedUntilUtc;
    }

    public Guid Id { get; }

    public string ReasonText { get; }

    public ListingReportStatus Status { get; }

    public string StatusText { get; }

    public bool IsActive { get; }

    public string Details { get; }

    public string CreatedText { get; }

    public string ReporterText { get; }

    public Guid? ClaimedByUserId { get; }

    public DateTime? ClaimedUntilUtc { get; }
}