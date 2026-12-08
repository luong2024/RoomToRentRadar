using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Moderation.Core;

/// <summary>Segmented tabs of SCR-ADM-01 (US08/T08.5, UC-40..42). Landlords is the default tab.</summary>
public enum ModerationHubTab
{
    Landlords = 0,
    Listings = 1,
    Changes = 2,
    Reports = 3
}

/// <summary>Pending-landlord card of the Landlords queue (UC-40, BR-AUTH-03, US15).</summary>
public sealed partial class PendingLandlordItemModel : ObservableObject
{
    private const double RelativeDayLimit = 7;

    public PendingLandlordItemModel(PendingLandlordDto dto, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(dto);

        Id = dto.Id;
        FullName = dto.FullName ?? string.Empty;
        Email = dto.Email ?? string.Empty;
        PhoneNumber = dto.PhoneNumber ?? string.Empty;
        CreatedAtUtc = dto.CreatedAtUtc;
        Initials = BuildInitials(FullName);

        RefreshLocalizedText(utcNow);
    }

    public string Id { get; }

    public string FullName { get; }

    public string Email { get; }

    public string PhoneNumber { get; }

    public DateTime CreatedAtUtc { get; }

    public bool HasPhone => !string.IsNullOrWhiteSpace(PhoneNumber);

    /// <summary>First and last name initials, or "?" when the name is empty (design initials badge).</summary>
    public string Initials { get; }

    [ObservableProperty]
    public partial bool IsApproving { get; set; }

    [ObservableProperty]
    public partial string RegisteredText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AccessibilityText { get; set; } = string.Empty;

    /// <summary>Semantic description of the call button (the row itself stays a single accessible element).</summary>
    public string CallAccessibilityText => string.Format(Culture, L("AdminMod_Call_Description"), FullName);

    public void RefreshLocalizedText(DateTime utcNow)
    {
        RegisteredText = FormatRegistered(CreatedAtUtc, utcNow);
        AccessibilityText = string.Format(
            Culture,
            L("AdminMod_Item_AccessibilityFormat"),
            FullName,
            RegisteredText,
            HasPhone ? PhoneNumber : L("AdminMod_Phone_Missing"));
        OnPropertyChanged(nameof(CallAccessibilityText));
    }

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentCulture;

    private static string L(string key) => AppResources.GetString(key);

    private static string FormatRegistered(DateTime createdAtUtc, DateTime utcNow)
    {
        var elapsed = utcNow - createdAtUtc;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        if (elapsed.TotalHours < 1)
        {
            return L("AdminMod_Registered_JustNow");
        }

        if (elapsed.TotalDays < 1)
        {
            return string.Format(Culture, L("AdminMod_Registered_Hours"), (int)elapsed.TotalHours);
        }

        if (elapsed.TotalDays < 2)
        {
            return L("AdminMod_Registered_OneDay");
        }

        if (elapsed.TotalDays <= RelativeDayLimit)
        {
            return string.Format(Culture, L("AdminMod_Registered_Days"), (int)elapsed.TotalDays);
        }

        // ui-ux-spec §6 "relative ≤ 7 days, else absolute": CultureFormatting.FormatDate keeps its own
        // 7-day window and would answer "7 days ago" for a 7.1-day gap, so the absolute date is formatted directly.
        var localCreatedAt = createdAtUtc.Kind == DateTimeKind.Utc ? createdAtUtc.ToLocalTime() : createdAtUtc;
        return string.Format(
            Culture,
            L("AdminMod_Registered_Date"),
            CultureFormatting.FormatAbsoluteDate(localCreatedAt, Culture));
    }

    private static string BuildInitials(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return "?";
        }

        var first = char.ToUpperInvariant(parts[0][0]);
        if (parts.Length == 1)
        {
            return first.ToString();
        }

        return $"{first}{char.ToUpperInvariant(parts[^1][0])}";
    }
}

/// <summary>
/// Listing card shared by the Listings (pending review) and Changes (re-review) queues
/// (UC-41, BR-LST-04..05, BR-RPT-05, US15).
/// </summary>
public sealed partial class ModerationListingItemModel : ObservableObject
{
    private const double LongWaitHours = 12;
    private const double RelativeDayLimit = 7;

    public ModerationListingItemModel(ModerationRoomSummaryDto dto, bool isReReviewQueue, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(dto);

        Id = dto.Id;
        Title = dto.Title ?? string.Empty;
        LandlordName = dto.LandlordName ?? string.Empty;
        CoverThumbUrl = dto.CoverThumbUrl;
        IsReReviewQueue = isReReviewQueue;
        OpenReportCount = dto.OpenReportCount;
        Status = dto.Status;

        // The Changes queue is waiting on the latest edit; new listings wait since submission.
        WaitingBasisUtc = isReReviewQueue ? dto.LastUpdatedAtUtc : dto.CreatedAtUtc;

        RefreshLocalizedText(utcNow);
    }

    public string Id { get; }

    public string Title { get; }

    public string LandlordName { get; }

    public string? CoverThumbUrl { get; }

    public bool HasCover => !string.IsNullOrWhiteSpace(CoverThumbUrl);

    public bool IsReReviewQueue { get; }

    public int OpenReportCount { get; }

    public bool HasOpenReports => OpenReportCount > 0;

    public ListingStatus Status { get; }

    public DateTime WaitingBasisUtc { get; }

    [ObservableProperty]
    public partial string WaitingText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsLongWait { get; set; }

    [ObservableProperty]
    public partial string OpenReportsBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusBadgeText { get; set; } = string.Empty;

    public void RefreshLocalizedText(DateTime utcNow)
    {
        var elapsed = utcNow - WaitingBasisUtc;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        WaitingText = FormatWaiting(elapsed, WaitingBasisUtc);
        IsLongWait = elapsed.TotalHours >= LongWaitHours;
        OpenReportsBadgeText = OpenReportCount switch
        {
            0 => string.Empty,
            1 => L("AdminMod_OpenReports_One"),
            _ => string.Format(Culture, L("AdminMod_OpenReports_Many"), OpenReportCount)
        };
        StatusBadgeText = GetStatusLabel(Status);
    }

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentCulture;

    private static string L(string key) => AppResources.GetString(key);

    private static string FormatWaiting(TimeSpan elapsed, DateTime waitingBasisUtc)
    {
        if (elapsed.TotalHours < 1)
        {
            return L("AdminMod_Waiting_JustNow");
        }

        if (elapsed.TotalDays < 1)
        {
            return string.Format(Culture, L("AdminMod_Waiting_Hours"), (int)elapsed.TotalHours);
        }

        if (elapsed.TotalDays < 2)
        {
            return L("AdminMod_Waiting_OneDay");
        }

        if (elapsed.TotalDays > RelativeDayLimit)
        {
            // ui-ux-spec §6 "relative ≤ 7 days, else absolute": outside the window the absolute date is shown.
            var localWaitingBasis = waitingBasisUtc.Kind == DateTimeKind.Utc
                ? waitingBasisUtc.ToLocalTime()
                : waitingBasisUtc;
            return string.Format(
                Culture,
                L("AdminMod_Waiting_Since"),
                CultureFormatting.FormatAbsoluteDate(localWaitingBasis, Culture));

        }

        return string.Format(Culture, L("AdminMod_Waiting_Days"), (int)elapsed.TotalDays);
    }

    // Same AdminReport_ListingStatus_* labels as AdminReportDetailPageModel (ui-ux-spec §6 enum labels).
    private static string GetStatusLabel(ListingStatus status) => status switch
    {
        ListingStatus.Available => L("AdminReport_ListingStatus_Available"),
        ListingStatus.PendingReview => L("AdminReport_ListingStatus_PendingReview"),
        ListingStatus.Rented => L("AdminReport_ListingStatus_Rented"),
        ListingStatus.Rejected => L("AdminReport_ListingStatus_Rejected"),
        ListingStatus.Suspended => L("AdminReport_ListingStatus_Suspended"),
        ListingStatus.Unpublished => L("AdminReport_ListingStatus_Unpublished"),
        _ => status.ToString()
    };
}

/// <summary>Open-report card of the Reports queue (UC-42, BR-RPT-05, US15).</summary>
public sealed partial class ModerationReportGroupItemModel : ObservableObject
{
    public ModerationReportGroupItemModel(ReportDto dto, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(dto);

        Id = dto.Id;
        RoomId = dto.RoomId;
        RoomTitle = dto.RoomTitle ?? string.Empty;
        IsHighPriority = dto.IsHighPriority;
        CreatedAtUtc = dto.CreatedAtUtc;
        Reason = dto.Reason;
        ReporterName = dto.ReporterName ?? string.Empty;

        RefreshLocalizedText(utcNow);
    }

    public string Id { get; }

    public string RoomId { get; }

    public string RoomTitle { get; }

    public bool IsHighPriority { get; }

    public DateTime CreatedAtUtc { get; }

    public ReportReason Reason { get; }

    public string ReporterName { get; }

    [ObservableProperty]
    public partial string ReasonLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RelativeTimeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReporterDisplayText { get; set; } = string.Empty;

    public void RefreshLocalizedText(DateTime utcNow)
    {
        ReasonLabel = GetReasonLabel(Reason);
        RelativeTimeText = FormatRelativeTime(CreatedAtUtc, utcNow);
        ReporterDisplayText = string.Format(Culture, L("AdminReport_ByReporterFormat"), ReporterName);
    }

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentCulture;

    private static string L(string key) => AppResources.GetString(key);

    // Same ReportReason_* labels as AdminReportDetailPageModel (ui-ux-spec §6 enum labels).
    private static string GetReasonLabel(ReportReason reason) => reason switch
    {
        ReportReason.Scam => L("ReportReason_Scam"),
        ReportReason.IncorrectInformation => L("ReportReason_IncorrectInformation"),
        ReportReason.AlreadyRented => L("ReportReason_AlreadyRented"),
        ReportReason.Duplicate => L("ReportReason_Duplicate"),
        ReportReason.InappropriateContent => L("ReportReason_InappropriateContent"),
        ReportReason.Other => L("ReportReason_Other"),
        _ => reason.ToString()
    };

    // Same relative-time wording as AdminReportDetailPageModel (ui-ux-spec §6 dates).
    private static string FormatRelativeTime(DateTime createdAtUtc, DateTime utcNow)
    {
        var elapsed = utcNow - createdAtUtc;
        if (elapsed.TotalMinutes < 1)
        {
            return L("AdminReport_Time_JustNow");
        }

        if (elapsed.TotalHours < 1)
        {
            return string.Format(Culture, L("AdminReport_Time_MinutesAgo"), (int)elapsed.TotalMinutes);
        }

        if (elapsed.TotalHours < 24)
        {
            return string.Format(Culture, L("AdminReport_Time_HoursAgo"), (int)elapsed.TotalHours);
        }

        var days = (int)elapsed.TotalDays;
        if (days == 1)
        {
            return L("AdminReport_Time_Yesterday");
        }

        // ui-ux-spec §6 "relative ≤ 7 days, else absolute": compare the exact gap, not the whole-day count,
        // so 7 days 2 hours is already outside the relative window.
        if (elapsed.TotalDays <= 7)
        {
            return string.Format(Culture, L("AdminReport_Time_DaysAgo"), days);
        }

        var localCreatedAt = createdAtUtc.Kind == DateTimeKind.Utc ? createdAtUtc.ToLocalTime() : createdAtUtc;
        return CultureFormatting.FormatAbsoluteDate(localCreatedAt, Culture);
    }
}

/// <summary>
/// One queue of the moderation hub: its items plus the paging/loading state the tab view needs.
/// The single justified generic keeps the four independent queues free of copy-paste.
/// </summary>
public sealed partial class ModerationTabState<T> : ObservableObject
    where T : class
{
    public ObservableCollection<T> Items { get; } = [];

    [ObservableProperty]
    public partial bool IsLoading { get; set; } = true;

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial bool IsOffline { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int CurrentPage { get; set; }

    [ObservableProperty]
    public partial int? TotalCount { get; set; }

    [ObservableProperty]
    public partial bool HasNextPage { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingMore { get; set; }

    [ObservableProperty]
    public partial bool IsLoadMoreFailed { get; set; }
}

/// <summary>What SCR-ADM-02 (US08/T08.5, UC-41) may do with the listing it shows.</summary>
public enum ReviewModerationMode
{
    PendingApproval = 0,
    ReReviewChanges = 1,
    ReadOnly = 2
}

/// <summary>BR-LST-04..05: a PendingReview listing can be approved/rejected; a re-review edit can be acknowledged/suspended.</summary>
public static class ReviewModerationModeMapper
{
    public static ReviewModerationMode Resolve(ListingStatus status, bool needsReReview)
    {
        if (status == ListingStatus.PendingReview)
        {
            return ReviewModerationMode.PendingApproval;
        }

        if (needsReReview && status is ListingStatus.Available or ListingStatus.Rented)
        {
            return ReviewModerationMode.ReReviewChanges;
        }

        return ReviewModerationMode.ReadOnly;
    }
}

/// <summary>
/// One row of the safety checklist on SCR-ADM-02 (US08/T08.5, UC-41, BR-LST-08).
/// The Admin can confirm only features the landlord declared; undeclared and read-only rows stay unticked.
/// </summary>
public sealed partial class SafetyChecklistItemModel : ObservableObject
{
    public SafetyChecklistItemModel(SafetyFeature feature, bool isDeclared, bool isReadOnly)
    {
        Feature = feature;
        IsDeclared = isDeclared;
        IsReadOnly = isReadOnly;
        RefreshLocalizedText();
    }

    public SafetyFeature Feature { get; }

    public bool IsDeclared { get; }

    [ObservableProperty]
    public partial bool IsConfirmed { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    public partial bool IsReadOnly { get; set; }

    [ObservableProperty]
    public partial string TagText { get; set; } = string.Empty;

    public string Label => Feature switch
    {
        SafetyFeature.Cctv => AppResources.GetString("Safety_Cctv"),
        SafetyFeature.SecureEntrance => AppResources.GetString("Safety_SecureEntrance"),
        SafetyFeature.FireSafety => AppResources.GetString("Safety_FireExtinguisher"),
        SafetyFeature.OwnerOrGuardOnSite => AppResources.GetString("Safety_OwnerLivesOnSite"),
        SafetyFeature.WellLitAccess => AppResources.GetString("Safety_WellLitAccessPath"),
        _ => Feature.ToString()
    };

    public bool CanToggle => IsDeclared && !IsReadOnly;

    public void Toggle()
    {
        if (!CanToggle)
        {
            return;
        }

        IsConfirmed = !IsConfirmed;
    }

    public void RefreshLocalizedText()
    {
        TagText = AppResources.GetString(IsDeclared ? "AdminReview_Safety_Declared" : "AdminReview_Safety_NotDeclared");
        OnPropertyChanged(nameof(Label));
    }

    partial void OnIsReadOnlyChanged(bool value)
    {
        if (value)
        {
            IsConfirmed = false;
        }
    }
}

/// <summary>Preview tile on SCR-ADM-02; only the fourth tile can carry the "+N" overflow overlay (US08/T08.5).</summary>
public sealed class ReviewPhotoPreviewItem
{
    public ReviewPhotoPreviewItem(PhotoDto photo, int index1Based, int overflowCount)
    {
        ArgumentNullException.ThrowIfNull(photo);

        PhotoId = photo.Id;
        ThumbUrl = photo.ThumbUrl;
        Index1Based = index1Based;
        IsPanorama = photo.Kind == PhotoKind.Panorama;
        HasOverflowOverlay = overflowCount > 0;
        OverflowText = $"+{overflowCount}";
    }

    public string PhotoId { get; }

    public string ThumbUrl { get; }

    public int Index1Based { get; }

    public bool IsPanorama { get; }

    public bool HasOverflowOverlay { get; }

    public string OverflowText { get; }
}
