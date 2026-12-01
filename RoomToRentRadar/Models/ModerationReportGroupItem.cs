using System.Globalization;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Moderation;

namespace RoomToRentRadar.Models;

public sealed record ModerationReasonItem(string Label, string CountText);

public sealed class ModerationReportGroupItem
{
    public ModerationReportGroupItem(ModerationReportGroupDto group)
        : this(group, DateTime.UtcNow)
    {
    }

    public ModerationReportGroupItem(ModerationReportGroupDto group, DateTime nowUtc)
    {
        ListingId = group.ListingId;
        Title = group.Title;
        Status = group.Status;
        StatusText = ModerationReportText.ForListingStatus(group.Status);
        TotalReportsText = string.Create(
            CultureInfo.InvariantCulture,
            $"{group.TotalReports} báo cáo");
        Reasons = group.Reasons
            .Select(reason => new ModerationReasonItem(
                ModerationReportText.ForReason(reason.Reason),
                $"×{reason.Count}"))
            .ToArray();
        OldestReportAt = group.OldestReportAt;
        OldestReportText = string.Create(
            CultureInfo.InvariantCulture,
            $"Báo cáo sớm nhất {group.OldestReportAt.ToLocalTime():dd/MM/yyyy HH:mm}");
        ReportIds = group.ReportIds;

        var claimUntil = group.ClaimedUntilUtc;
        HasActiveClaim = group.ClaimedByUserId is not null
            && claimUntil is { } until
            && until > nowUtc;
        ClaimText = HasActiveClaim
            ? $"Đang được xử lý · còn {RemainingMinutes(claimUntil!.Value - nowUtc)} phút"
            : "Chưa có ai nhận xử lý";
    }

    public Guid ListingId { get; }

    public string Title { get; }

    public ListingStatus Status { get; }

    public string StatusText { get; }

    public bool IsPublishedListing => Status == ListingStatus.Published;

    public bool IsHiddenOrRemovedListing
        => Status is ListingStatus.Hidden or ListingStatus.Removed;

    public string TotalReportsText { get; }

    public IReadOnlyList<ModerationReasonItem> Reasons { get; }

    public DateTime OldestReportAt { get; }

    public string OldestReportText { get; }

    public IReadOnlyList<Guid> ReportIds { get; }

    public bool HasActiveClaim { get; }

    public string ClaimText { get; }

    private static int RemainingMinutes(TimeSpan remaining)
        => Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
}