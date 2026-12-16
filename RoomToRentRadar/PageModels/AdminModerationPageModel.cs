using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// Active tab in SCR-ADM-01 Moderation Hub: Users (UC-40 + UC-45 merged) and Reports (UC-42).
/// Listing approval queues (Listings/Changes) are retired.
/// </summary>
public enum AdminModerationTab
{
    Users = 0,
    Reports = 1
}

/// <summary>
/// Display item for a user row in SCR-ADM-01 › Users (UC-40 pending-landlord approval &amp; UC-45 account management).
/// </summary>
public sealed partial class AdminUserListItemModel : ObservableObject
{
    public string Id { get; }
    public string FullName { get; }
    public string Email { get; }
    public string? PhoneNumber { get; }
    public UserRole Role { get; }
    public bool IsVerified { get; }
    public LandlordVerificationStatus? LandlordVerificationStatus { get; }
    public bool IsLocked { get; }
    public bool IsLockedByAdmin { get; }
    public DateTime CreatedAtUtc { get; }
    public int Version { get; }

    public bool HasPhoneNumber => !string.IsNullOrWhiteSpace(PhoneNumber);

    public bool IsPendingLandlord =>
        Role == UserRole.Landlord
        && (LandlordVerificationStatus == Domain.Enums.LandlordVerificationStatus.Pending
            || (!IsVerified && LandlordVerificationStatus is null));

    public bool CanCallPendingLandlord => IsPendingLandlord && HasPhoneNumber;

    public bool IsPendingWithoutPhone => IsPendingLandlord && !HasPhoneNumber;

    public string Initials { get; }

    public string FormattedPhoneNumber { get; }

    public bool IsVerifiedLandlord =>
        !IsLocked
        && Role == UserRole.Landlord
        && !IsPendingLandlord
        && LandlordVerificationStatus != Domain.Enums.LandlordVerificationStatus.Rejected;

    public bool IsRejectedLandlord =>
        !IsLocked
        && Role == UserRole.Landlord
        && LandlordVerificationStatus == Domain.Enums.LandlordVerificationStatus.Rejected;

    public bool IsDangerStatus => IsLocked || IsRejectedLandlord;

    [ObservableProperty]
    public partial string RoleLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CreatedDateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RegisteredDateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RelativeRegisteredText { get; set; } = string.Empty;

    public AdminUserListItemModel(AdminUserSummaryDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        Id = dto.Id;
        FullName = dto.FullName;
        Email = dto.Email;
        PhoneNumber = dto.PhoneNumber;
        Initials = AdminFormatting.GetInitials(dto.FullName);
        FormattedPhoneNumber = AdminFormatting.FormatPhoneNumber(dto.PhoneNumber);
        Role = dto.Role;
        IsVerified = dto.IsVerified;
        LandlordVerificationStatus = dto.LandlordVerificationStatus;
        IsLocked = dto.IsLocked;
        IsLockedByAdmin = dto.IsLockedByAdmin;
        CreatedAtUtc = dto.CreatedAtUtc;
        Version = dto.Version;
        RefreshLocalizedText();
    }

    public AdminUserListItemModel(AdminUserDetailDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        Id = dto.Id;
        FullName = dto.FullName;
        Email = dto.Email;
        PhoneNumber = dto.PhoneNumber;
        Initials = AdminFormatting.GetInitials(dto.FullName);
        FormattedPhoneNumber = AdminFormatting.FormatPhoneNumber(dto.PhoneNumber);
        Role = dto.Role;
        IsVerified = dto.IsVerified;
        LandlordVerificationStatus = dto.LandlordVerificationStatus;
        IsLocked = dto.IsLocked;
        IsLockedByAdmin = dto.IsLockedByAdmin;
        CreatedAtUtc = dto.CreatedAtUtc;
        Version = dto.Version;
        RefreshLocalizedText();
    }

    public void RefreshLocalizedText()
    {
        RoleLabel = AdminFormatting.GetRoleLabel(Role);
        StatusLabel = AdminFormatting.GetUserStatusLabel(IsLocked, Role, LandlordVerificationStatus, IsVerified);
        CreatedDateText = AdminFormatting.FormatDate(CreatedAtUtc);
        RegisteredDateText = string.Format(
            CultureInfo.CurrentCulture,
            AppResources.GetString("AdminMod_RegisteredOn"),
            CreatedDateText);
        RelativeRegisteredText = AdminFormatting.FormatRelativeRegisteredText(CreatedAtUtc);
    }
}

/// <summary>
/// Selectable string-parameterized filter chip (Status / TargetType) in SCR-ADM-01 › Reports (US20 AC1, UC-42).
/// </summary>
public sealed partial class AdminReportFilterChip : ObservableObject
{
    private readonly string _resourceKey;

    public string Parameter { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial string Label { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial bool IsSelected { get; set; }

    public string AccessibilityText => IsSelected
        ? $"{Label}, {AppResources.GetString("Campus_Row_Selected")}"
        : Label;

    public AdminReportFilterChip(string parameter, string resourceKey, bool isSelected)
    {
        Parameter = parameter;
        _resourceKey = resourceKey;
        IsSelected = isSelected;
        RefreshLocalizedText();
    }

    public void RefreshLocalizedText()
    {
        Label = AppResources.GetString(_resourceKey);
        OnPropertyChanged(nameof(AccessibilityText));
    }
}

/// <summary>
/// Selectable reason filter chip in SCR-ADM-01 › Reports (US20 AC1, UC-42, BR-RPT-01, BR-RPT-09).
/// </summary>
public sealed partial class AdminReportReasonChip : ObservableObject
{
    public ReportReason? Reason { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial string Label { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial bool IsSelected { get; set; }

    public string AccessibilityText => IsSelected
        ? $"{Label}, {AppResources.GetString("Campus_Row_Selected")}"
        : Label;

    public AdminReportReasonChip(ReportReason? reason, bool isSelected)
    {
        Reason = reason;
        IsSelected = isSelected;
        RefreshLocalizedText();
    }

    public void RefreshLocalizedText()
    {
        Label = Reason.HasValue
            ? AdminFormatting.GetReportReasonLabel(Reason.Value)
            : AppResources.GetString("AdminMod_Filter_All");
        OnPropertyChanged(nameof(AccessibilityText));
    }
}

/// <summary>
/// Display item for a unified Listing or User report row in SCR-ADM-01 › Reports (UC-42, US12, US18, US20 AC1).
/// </summary>
public sealed partial class AdminReportQueueItemModel : ObservableObject
{
    public string Id { get; }
    public ReportTargetType TargetType { get; }
    public string RoomId { get; }
    public string TargetUserId { get; }
    public UserRole? TargetUserRole { get; }
    public string RoomTitle { get; }
    public string ReporterName { get; }
    public ReportReason Reason { get; }
    public ReportStatus Status { get; }
    public ReportEnforcementAction? EnforcementAction { get; }
    public string? ConversationId { get; }
    public string? Note { get; }
    public bool IsHighPriority { get; }
    public DateTime CreatedAtUtc { get; }
    public DateTime? ResolvedAtUtc { get; }
    public int Version { get; }

    public bool IsListingTarget => TargetType == ReportTargetType.Listing;
    public bool IsUserTarget => TargetType == ReportTargetType.User;
    public string TargetTypeGlyph => IsUserTarget ? FluentUI.person_20_regular : FluentUI.home_20_regular;
    public bool IsStatusOpen => Status == ReportStatus.Open;
    public bool IsStatusActionTaken => Status == ReportStatus.ActionTaken;
    public bool IsStatusDismissed => Status == ReportStatus.Dismissed;
    public bool HasChatContext => !string.IsNullOrWhiteSpace(ConversationId);
    public bool HasEnforcementAction => EnforcementAction.HasValue;
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);

    [ObservableProperty]
    public partial string ReasonLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReporterMetaText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string HighPriorityLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetTypeLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EnforcementActionLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ChatBadgeLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AccessibilityText { get; set; } = string.Empty;

    public AdminReportQueueItemModel(ReportDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        Id = dto.Id;
        TargetType = dto.TargetType;
        RoomId = dto.RoomId ?? string.Empty;
        TargetUserId = dto.TargetUserId ?? string.Empty;
        TargetUserRole = dto.TargetUserRole;
        RoomTitle = dto.TargetType == ReportTargetType.User
            ? dto.TargetUserName ?? dto.RoomTitle ?? string.Empty
            : dto.RoomTitle ?? dto.TargetUserName ?? string.Empty;
        ReporterName = dto.ReporterName;
        Reason = dto.Reason;
        Status = dto.Status;
        EnforcementAction = dto.EnforcementAction;
        ConversationId = dto.ConversationId;
        Note = dto.Note;
        IsHighPriority = dto.IsHighPriority;
        CreatedAtUtc = dto.CreatedAtUtc;
        ResolvedAtUtc = dto.ResolvedAtUtc;
        Version = dto.Version;
        RefreshLocalizedText();
    }

    public void RefreshLocalizedText()
    {
        ReasonLabel = AdminFormatting.GetReportReasonLabel(Reason);
        ReporterMetaText = string.Format(
            CultureInfo.CurrentCulture,
            AppResources.GetString("AdminMod_Report_ReportedBy"),
            ReporterName,
            AdminFormatting.FormatDate(CreatedAtUtc));
        HighPriorityLabel = AppResources.GetString("AdminMod_Report_HighPriority");
        TargetTypeLabel = AdminFormatting.GetReportTargetTypeLabel(TargetType);
        StatusLabel = AdminFormatting.GetReportStatusLabel(Status);
        EnforcementActionLabel = EnforcementAction.HasValue
            ? AdminFormatting.GetEnforcementActionLabel(EnforcementAction.Value)
            : string.Empty;
        ChatBadgeLabel = AppResources.GetString("AdminMod_Reports_ChatBadge");
        AccessibilityText = $"{TargetTypeLabel}, {RoomTitle}, {StatusLabel}, {ReasonLabel}";
    }
}

internal static class AdminFormatting
{
    public static string GetInitials(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return "?";
        }

        var parts = fullName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return "?";
        }

        var culture = CultureInfo.CurrentCulture;
        if (parts.Length == 1)
        {
            var single = parts[0];
            return single.Length >= 2
                ? single[..2].ToUpper(culture)
                : single[..1].ToUpper(culture);
        }

        var first = parts[0][0];
        var last = parts[^1][0];
        return string.Create(2, (first, last, culture), static (span, state) =>
        {
            span[0] = char.ToUpper(state.first, state.culture);
            span[1] = char.ToUpper(state.last, state.culture);
        });
    }

    public static string FormatPhoneNumber(string? phoneNumber)
    {
        if (string.IsNullOrWhiteSpace(phoneNumber))
        {
            return string.Empty;
        }

        var trimmed = phoneNumber.Trim();
        var digitsOnly = true;
        foreach (var ch in trimmed)
        {
            if (!char.IsAsciiDigit(ch))
            {
                digitsOnly = false;
                break;
            }
        }

        if (digitsOnly && trimmed.Length == 10)
        {
            return $"{trimmed[..4]} {trimmed[4..7]} {trimmed[7..]}";
        }

        return trimmed;
    }

    public static string FormatRelativeRegisteredText(DateTime utcDate, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var createdUtc = utcDate.Kind == DateTimeKind.Utc ? utcDate : utcDate.ToUniversalTime();
        var elapsed = now - createdUtc;

        if (elapsed.TotalMinutes >= -5 && elapsed.TotalHours < 1)
        {
            return AppResources.GetString("AdminMod_RegisteredJustNow");
        }

        if (elapsed.TotalHours >= 1 && elapsed.TotalHours < 24)
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                AppResources.GetString("AdminMod_RegisteredHoursAgo"),
                (int)elapsed.TotalHours);
        }

        if (elapsed.TotalDays >= 1 && elapsed.TotalDays < 7)
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                AppResources.GetString("AdminMod_RegisteredDaysAgo"),
                (int)elapsed.TotalDays);
        }

        return string.Format(
            CultureInfo.CurrentCulture,
            AppResources.GetString("AdminMod_RegisteredOn"),
            FormatDate(utcDate));
    }

    public static string FormatDate(DateTime utcDate)
    {
        var culture = CultureInfo.CurrentCulture;
        var local = utcDate.Kind == DateTimeKind.Utc ? utcDate.ToLocalTime() : utcDate;
        return culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
            ? local.ToString("dd/MM/yyyy", culture)
            : local.ToString("dd MMM yyyy", culture);
    }

    public static string FormatDateTime(DateTime utcDate)
    {
        var culture = CultureInfo.CurrentCulture;
        var local = utcDate.Kind == DateTimeKind.Utc ? utcDate.ToLocalTime() : utcDate;
        return culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
            ? local.ToString("dd/MM/yyyy HH:mm", culture)
            : local.ToString("dd MMM yyyy HH:mm", culture);
    }

    public static string GetAuthProviderLabel(AuthProvider provider) => provider switch
    {
        AuthProvider.Local => AppResources.GetString("AdminUser_AuthProvider_Local"),
        AuthProvider.Google => AppResources.GetString("AdminUser_AuthProvider_Google"),
        _ => provider.ToString()
    };

    public static string GetRoleLabel(UserRole role) => role switch
    {
        UserRole.Student => AppResources.GetString("AdminMod_Filter_Role_Student"),
        UserRole.Landlord => AppResources.GetString("AdminMod_Filter_Role_Landlord"),
        UserRole.Admin => AppResources.GetString("AdminMod_Filter_Role_Admin"),
        _ => role.ToString()
    };

    public static string GetReportReasonLabel(ReportReason reason) => reason switch
    {
        ReportReason.Scam => AppResources.GetString("ReportReason_Scam"),
        ReportReason.IncorrectInformation => AppResources.GetString("ReportReason_IncorrectInformation"),
        ReportReason.AlreadyRented => AppResources.GetString("ReportReason_AlreadyRented"),
        ReportReason.Duplicate => AppResources.GetString("ReportReason_Duplicate"),
        ReportReason.InappropriateContent => AppResources.GetString("ReportReason_InappropriateContent"),
        ReportReason.Harassment => AppResources.GetString("ReportReason_Harassment"),
        ReportReason.Spam => AppResources.GetString("ReportReason_Spam"),
        ReportReason.FakeProfile => AppResources.GetString("ReportReason_FakeProfile"),
        ReportReason.Other => AppResources.GetString("ReportReason_Other"),
        _ => reason.ToString()
    };

    public static string GetReportTargetTypeLabel(ReportTargetType targetType) => targetType switch
    {
        ReportTargetType.Listing => AppResources.GetString("AdminMod_Reports_Target_Listing"),
        ReportTargetType.User => AppResources.GetString("AdminMod_Reports_Target_User"),
        _ => targetType.ToString()
    };

    public static string GetReportStatusLabel(ReportStatus status) => status switch
    {
        ReportStatus.Open => AppResources.GetString("AdminMod_Reports_Status_Open"),
        ReportStatus.ActionTaken => AppResources.GetString("AdminMod_Reports_Status_ActionTaken"),
        ReportStatus.Dismissed => AppResources.GetString("AdminMod_Reports_Status_Dismissed"),
        _ => status.ToString()
    };

    public static string GetEnforcementActionLabel(ReportEnforcementAction action) => action switch
    {
        ReportEnforcementAction.SuspendListing => AppResources.GetString("AdminMod_Enforcement_SuspendListing"),
        ReportEnforcementAction.WarnUser => AppResources.GetString("AdminMod_Enforcement_WarnUser"),
        ReportEnforcementAction.LockUser => AppResources.GetString("AdminMod_Enforcement_LockUser"),
        _ => action.ToString()
    };

    public static string GetListingStatusLabel(ListingStatus status) => status switch
    {
        ListingStatus.Available => AppResources.GetString("AdminReport_ListingStatus_Available"),
        ListingStatus.PendingReview => AppResources.GetString("AdminReport_ListingStatus_PendingReview"),
        ListingStatus.Rented => AppResources.GetString("AdminReport_ListingStatus_Rented"),
        ListingStatus.Rejected => AppResources.GetString("AdminReport_ListingStatus_Rejected"),
        ListingStatus.Suspended => AppResources.GetString("AdminReport_ListingStatus_Suspended"),
        ListingStatus.Unpublished => AppResources.GetString("AdminReport_ListingStatus_Unpublished"),
        _ => status.ToString()
    };

    public static string FormatReportRelativeTime(DateTime createdAtUtc, DateTime utcNow)
    {
        var elapsed = utcNow - createdAtUtc;
        if (elapsed.TotalMinutes < 1)
        {
            return AppResources.GetString("AdminReport_Time_JustNow");
        }

        if (elapsed.TotalHours < 1)
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                AppResources.GetString("AdminReport_Time_MinutesAgo"),
                (int)elapsed.TotalMinutes);
        }

        if (elapsed.TotalHours < 24)
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                AppResources.GetString("AdminReport_Time_HoursAgo"),
                (int)elapsed.TotalHours);
        }

        var days = (int)elapsed.TotalDays;
        if (days == 1)
        {
            return AppResources.GetString("AdminReport_Time_Yesterday");
        }

        if (days <= 7)
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                AppResources.GetString("AdminReport_Time_DaysAgo"),
                days);
        }

        return createdAtUtc.ToLocalTime().ToString("d", CultureInfo.CurrentCulture);
    }

    public static string GetUserStatusLabel(
        bool isLocked,
        UserRole role,
        LandlordVerificationStatus? verificationStatus,
        bool isVerified)
    {
        if (isLocked)
        {
            return AppResources.GetString("AdminMod_Status_Locked");
        }

        if (role == UserRole.Landlord)
        {
            if (verificationStatus == LandlordVerificationStatus.Pending || (!isVerified && verificationStatus is null))
            {
                return AppResources.GetString("AdminMod_Status_Pending");
            }

            if (verificationStatus == LandlordVerificationStatus.Rejected)
            {
                return AppResources.GetString("AdminMod_Status_Rejected");
            }

            return AppResources.GetString("AdminMod_Status_Verified");
        }

        return AppResources.GetString("AdminMod_Status_Active");
    }

    public static bool IsConcurrencyOrStateError(ApiException ex) =>
        ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict
        || string.Equals(ex.ErrorCode, "ETAG_MISMATCH", StringComparison.Ordinal)
        || string.Equals(ex.ErrorCode, "CONCURRENCY_CONFLICT", StringComparison.Ordinal)
        || string.Equals(ex.ErrorCode, "INVALID_STATE_TRANSITION", StringComparison.Ordinal);
}

internal sealed class WeakAdminSessionSubscription<TTarget> where TTarget : class
{
    private readonly WeakReference<TTarget> _target;
    private readonly IAppSession _session;
    private readonly Action<TTarget, bool> _onSessionChanged;
    private readonly SynchronizationContext? _syncContext;

    public WeakAdminSessionSubscription(
        TTarget target,
        IAppSession session,
        Action<TTarget, bool> onSessionChanged)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(onSessionChanged);

        _target = new WeakReference<TTarget>(target);
        _session = session;
        _onSessionChanged = onSessionChanged;
        _syncContext = SynchronizationContext.Current;
        _session.RoleChanged += OnRoleChanged;
        _session.SessionEnded += OnSessionEnded;
    }

    private void OnRoleChanged(object? sender, EventArgs e) => Dispatch(sessionEnded: false);

    private void OnSessionEnded(object? sender, EventArgs e) => Dispatch(sessionEnded: true);

    private void Dispatch(bool sessionEnded)
    {
        if (!_target.TryGetTarget(out var target))
        {
            _session.RoleChanged -= OnRoleChanged;
            _session.SessionEnded -= OnSessionEnded;
            return;
        }

        if (_syncContext is not null && SynchronizationContext.Current != _syncContext)
        {
            _syncContext.Post(_ =>
            {
                if (_target.TryGetTarget(out var liveTarget))
                {
                    _onSessionChanged(liveTarget, sessionEnded);
                }
            }, null);
            return;
        }

        _onSessionChanged(target, sessionEnded);
    }
}

/// <summary>
/// SCR-ADM-01 Admin Moderation Hub PageModel (Users [UC-40 + UC-45] &amp; Reports [UC-42], BR-ADM-01..04, US15).
/// </summary>
public sealed partial class AdminModerationPageModel : BasePageModel
{
    public const int DefaultPageSize = 20;
    public const int MaxReasonLength = 500;

    private static readonly string?[] RoleValues = [null, "Student", "Landlord", "Admin"];
    private static readonly string?[] StatusValues = [null, "PendingLandlord", "Active", "Locked", "RejectedLandlord"];

    private static readonly ReportReason[] AllReportReasons =
    [
        ReportReason.Scam,
        ReportReason.Harassment,
        ReportReason.Spam,
        ReportReason.FakeProfile,
        ReportReason.IncorrectInformation,
        ReportReason.AlreadyRented,
        ReportReason.Duplicate,
        ReportReason.InappropriateContent,
        ReportReason.Other
    ];

    private static readonly ReportReason[] ListingReportReasons =
    [
        ReportReason.Scam,
        ReportReason.IncorrectInformation,
        ReportReason.AlreadyRented,
        ReportReason.Duplicate,
        ReportReason.InappropriateContent,
        ReportReason.Other
    ];

    private static readonly ReportReason[] UserReportReasons =
    [
        ReportReason.Scam,
        ReportReason.Harassment,
        ReportReason.Spam,
        ReportReason.FakeProfile,
        ReportReason.InappropriateContent,
        ReportReason.Other
    ];

    private readonly IAdminGateway _adminGateway;
    private readonly INavigationService _navigation;
    private readonly IDeviceActions _deviceActions;
    private readonly IAppSession? _appSession;

    private bool _isLoadingOrRefreshing;
    private bool _suppressFilterReload;
    private bool _isNavigating;

    public ObservableCollection<AdminUserListItemModel> Users { get; } = [];
    public ObservableCollection<AdminReportQueueItemModel> Reports { get; } = [];
    public ObservableCollection<AdminReportFilterChip> ReportStatusChips { get; } = [];
    public ObservableCollection<AdminReportFilterChip> ReportTargetTypeChips { get; } = [];
    public ObservableCollection<AdminReportReasonChip> AvailableReportReasons { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUsersTab))]
    [NotifyPropertyChangedFor(nameof(IsReportsTab))]
    [NotifyPropertyChangedFor(nameof(ShowLandlordCallHint))]
    [NotifyPropertyChangedFor(nameof(EmptyTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyMessage))]
    [NotifyPropertyChangedFor(nameof(EmptyActionCommand))]
    public partial AdminModerationTab ActiveTab { get; set; } = AdminModerationTab.Users;

    public bool IsUsersTab => ActiveTab == AdminModerationTab.Users;
    public bool IsReportsTab => ActiveTab == AdminModerationTab.Reports;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReportsTabTitle))]
    [NotifyPropertyChangedFor(nameof(ReportsCountText))]
    public partial int OpenReportsCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReportsTotalPages))]
    [NotifyPropertyChangedFor(nameof(HasMultipleReportPages))]
    [NotifyPropertyChangedFor(nameof(CanGoNextReportsPage))]
    [NotifyPropertyChangedFor(nameof(ReportsPageIndicatorText))]
    [NotifyPropertyChangedFor(nameof(ReportsTotalSummaryText))]
    public partial int ReportsTotalCount { get; set; }

    public string UsersTabTitle => AppResources.GetString("AdminMod_Tab_Users");

    public string UsersCountText => TotalUsersCount.ToString(CultureInfo.CurrentCulture);

    public string ReportsCountText => OpenReportsCount.ToString(CultureInfo.CurrentCulture);

    public bool ShowLandlordCallHint =>
        IsUsersTab && (IsStatusPendingLandlord || Users.Any(static u => u.IsPendingLandlord));

    public string ReportsTabTitle => OpenReportsCount > 0
        ? string.Format(CultureInfo.CurrentCulture, AppResources.GetString("AdminMod_Tab_ReportsCount"), OpenReportsCount)
        : AppResources.GetString("AdminMod_Tab_Reports");

    public string EmptyTitle => IsUsersTab
        ? AppResources.GetString("AdminMod_Users_EmptyTitle")
        : HasActiveReportFilters
            ? AppResources.GetString("AdminMod_Reports_FilteredEmpty_Title")
            : AppResources.GetString("AdminMod_Reports_EmptyTitle");

    public string EmptyMessage => IsUsersTab
        ? AppResources.GetString("AdminMod_Users_EmptyMessage")
        : HasActiveReportFilters
            ? AppResources.GetString("AdminMod_Reports_FilteredEmpty_Message")
            : AppResources.GetString("AdminMod_Reports_EmptyMessage");

    public string EmptyActionText => AppResources.GetString("AdminMod_Filter_Reset");

    public ICommand? EmptyActionCommand => IsReportsTab
        ? (HasActiveReportFilters ? ResetReportFiltersCommand : null)
        : (HasActiveFilters ? ResetFiltersCommand : null);

    public bool IsOffline => State == ViewState.Offline;

    // Users explicit pagination state
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoPreviousUsersPage))]
    [NotifyPropertyChangedFor(nameof(CanGoNextUsersPage))]
    [NotifyPropertyChangedFor(nameof(UsersPageIndicatorText))]
    public partial int UsersCurrentPage { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsersCountText))]
    [NotifyPropertyChangedFor(nameof(UsersTotalPages))]
    [NotifyPropertyChangedFor(nameof(HasMultipleUserPages))]
    [NotifyPropertyChangedFor(nameof(CanGoNextUsersPage))]
    [NotifyPropertyChangedFor(nameof(UsersPageIndicatorText))]
    [NotifyPropertyChangedFor(nameof(UsersTotalSummaryText))]
    public partial int TotalUsersCount { get; set; }

    public int UsersTotalPages => Math.Max(1, (int)Math.Ceiling((double)TotalUsersCount / DefaultPageSize));
    public bool HasMultipleUserPages => UsersTotalPages > 1;
    public bool CanGoPreviousUsersPage => UsersCurrentPage > 1 && !IsBusyAction;
    public bool CanGoNextUsersPage => UsersCurrentPage < UsersTotalPages && !IsBusyAction;

    public string UsersPageIndicatorText => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("AdminMod_Page_Indicator"),
        UsersCurrentPage,
        UsersTotalPages);

    public string UsersTotalSummaryText => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("AdminMod_Users_TotalCount"),
        TotalUsersCount);

    // Reports explicit pagination state
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoPreviousReportsPage))]
    [NotifyPropertyChangedFor(nameof(CanGoNextReportsPage))]
    [NotifyPropertyChangedFor(nameof(ReportsPageIndicatorText))]
    public partial int ReportsCurrentPage { get; set; } = 1;

    public int ReportsTotalPages => Math.Max(1, (int)Math.Ceiling((double)ReportsTotalCount / DefaultPageSize));
    public bool HasMultipleReportPages => ReportsTotalPages > 1;
    public bool CanGoPreviousReportsPage => ReportsCurrentPage > 1 && !IsBusyAction;
    public bool CanGoNextReportsPage => ReportsCurrentPage < ReportsTotalPages && !IsBusyAction;

    public string ReportsPageIndicatorText => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("AdminMod_Page_Indicator"),
        ReportsCurrentPage,
        ReportsTotalPages);

    public string ReportsTotalSummaryText => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("AdminMod_Reports_TotalCount"),
        ReportsTotalCount);

    // Reports 3-way filters (US20 AC1, UC-42, BR-RPT-01, BR-RPT-09)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReportStatusOpen))]
    [NotifyPropertyChangedFor(nameof(IsReportStatusActionTaken))]
    [NotifyPropertyChangedFor(nameof(IsReportStatusDismissed))]
    [NotifyPropertyChangedFor(nameof(IsReportStatusAll))]
    [NotifyPropertyChangedFor(nameof(HasActiveReportFilters))]
    [NotifyPropertyChangedFor(nameof(EmptyTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyMessage))]
    [NotifyPropertyChangedFor(nameof(EmptyActionCommand))]
    public partial ReportStatus? SelectedReportStatus { get; set; } = ReportStatus.Open;

    public bool IsReportStatusOpen => SelectedReportStatus == ReportStatus.Open;
    public bool IsReportStatusActionTaken => SelectedReportStatus == ReportStatus.ActionTaken;
    public bool IsReportStatusDismissed => SelectedReportStatus == ReportStatus.Dismissed;
    public bool IsReportStatusAll => !SelectedReportStatus.HasValue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReportTargetAll))]
    [NotifyPropertyChangedFor(nameof(IsReportTargetListing))]
    [NotifyPropertyChangedFor(nameof(IsReportTargetUser))]
    [NotifyPropertyChangedFor(nameof(HasActiveReportFilters))]
    [NotifyPropertyChangedFor(nameof(EmptyTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyMessage))]
    [NotifyPropertyChangedFor(nameof(EmptyActionCommand))]
    public partial ReportTargetType? SelectedReportTargetType { get; set; }

    public bool IsReportTargetAll => !SelectedReportTargetType.HasValue;
    public bool IsReportTargetListing => SelectedReportTargetType == ReportTargetType.Listing;
    public bool IsReportTargetUser => SelectedReportTargetType == ReportTargetType.User;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveReportFilters))]
    [NotifyPropertyChangedFor(nameof(EmptyTitle))]
    [NotifyPropertyChangedFor(nameof(EmptyMessage))]
    [NotifyPropertyChangedFor(nameof(EmptyActionCommand))]
    public partial ReportReason? SelectedReportReason { get; set; }

    public bool HasActiveReportFilters =>
        SelectedReportStatus != ReportStatus.Open
        || SelectedReportTargetType.HasValue
        || SelectedReportReason.HasValue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoPreviousUsersPage))]
    [NotifyPropertyChangedFor(nameof(CanGoNextUsersPage))]
    [NotifyPropertyChangedFor(nameof(CanGoPreviousReportsPage))]
    [NotifyPropertyChangedFor(nameof(CanGoNextReportsPage))]
    public partial bool IsBusyAction { get; set; }

    // Inline Reject Panel state for pending landlords inside Users tab (AC2, BR-ADM-01)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRejectPanelVisible))]
    public partial AdminUserListItemModel? RejectingLandlord { get; set; }

    public bool IsRejectPanelVisible => RejectingLandlord is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RejectReasonCounter))]
    public partial string RejectReason { get; set; } = string.Empty;

    public string RejectReasonCounter => $"{(RejectReason?.Trim().Length ?? 0)}/{MaxReasonLength}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRejectReasonError))]
    public partial string RejectReasonError { get; set; } = string.Empty;

    public bool HasRejectReasonError => !string.IsNullOrWhiteSpace(RejectReasonError);

    // Users Search & Compact Dropdown Filters (AC3, UC-40 + UC-45)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    [NotifyPropertyChangedFor(nameof(EmptyActionCommand))]
    public partial string SearchText { get; set; } = string.Empty;

    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

    [ObservableProperty]
    public partial IReadOnlyList<string> RoleFilterOptions { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> StatusFilterOptions { get; set; } = [];

    [ObservableProperty]
    public partial int SelectedRoleIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedStatusIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRoleAll))]
    [NotifyPropertyChangedFor(nameof(IsRoleStudent))]
    [NotifyPropertyChangedFor(nameof(IsRoleLandlord))]
    [NotifyPropertyChangedFor(nameof(IsRoleAdmin))]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    [NotifyPropertyChangedFor(nameof(EmptyActionCommand))]
    public partial string? SelectedRole { get; set; }

    public bool IsRoleAll => string.IsNullOrEmpty(SelectedRole);
    public bool IsRoleStudent => string.Equals(SelectedRole, "Student", StringComparison.Ordinal);
    public bool IsRoleLandlord => string.Equals(SelectedRole, "Landlord", StringComparison.Ordinal);
    public bool IsRoleAdmin => string.Equals(SelectedRole, "Admin", StringComparison.Ordinal);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusAll))]
    [NotifyPropertyChangedFor(nameof(IsStatusActive))]
    [NotifyPropertyChangedFor(nameof(IsStatusLocked))]
    [NotifyPropertyChangedFor(nameof(IsStatusPendingLandlord))]
    [NotifyPropertyChangedFor(nameof(IsStatusRejectedLandlord))]
    [NotifyPropertyChangedFor(nameof(ShowLandlordCallHint))]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    [NotifyPropertyChangedFor(nameof(EmptyActionCommand))]
    public partial string? SelectedStatus { get; set; }

    public bool IsStatusAll => string.IsNullOrEmpty(SelectedStatus);
    public bool IsStatusActive => string.Equals(SelectedStatus, "Active", StringComparison.Ordinal);
    public bool IsStatusLocked => string.Equals(SelectedStatus, "Locked", StringComparison.Ordinal);
    public bool IsStatusPendingLandlord => string.Equals(SelectedStatus, "PendingLandlord", StringComparison.Ordinal);
    public bool IsStatusRejectedLandlord => string.Equals(SelectedStatus, "RejectedLandlord", StringComparison.Ordinal);

    public bool HasActiveFilters => HasSearchText || !IsRoleAll || !IsStatusAll;

    // Inline feedback banner
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFeedback))]
    public partial string FeedbackMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsFeedbackError { get; set; }

    public bool HasFeedback => !string.IsNullOrWhiteSpace(FeedbackMessage);

    public AdminModerationPageModel(
        IAdminGateway adminGateway,
        INavigationService navigation,
        IDeviceActions deviceActions,
        IAppSession? appSession = null)
    {
        ArgumentNullException.ThrowIfNull(adminGateway);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(deviceActions);

        _adminGateway = adminGateway;
        _navigation = navigation;
        _deviceActions = deviceActions;
        _appSession = appSession;

        _suppressFilterReload = true;
        try
        {
            RoleFilterOptions = BuildRoleFilterOptions();
            StatusFilterOptions = BuildStatusFilterOptions();
            SelectedRoleIndex = 0;
            SelectedStatusIndex = 0;
            InitializeReportFilterChips();
            RebuildAvailableReportReasons();
        }
        finally
        {
            _suppressFilterReload = false;
        }

        if (_appSession is not null)
        {
            _ = new WeakAdminSessionSubscription<AdminModerationPageModel>(
                this,
                _appSession,
                static (target, sessionEnded) => target.OnSessionChanged(sessionEnded));
        }

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(State))
            {
                OnPropertyChanged(nameof(IsOffline));
            }
        };

        Users.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ShowLandlordCallHint));
    }

    partial void OnSelectedRoleIndexChanged(int value)
    {
        if (_suppressFilterReload || value < 0 || value >= RoleValues.Length)
        {
            return;
        }

        if (IsBusyAction)
        {
            SyncFilterIndices();
            return;
        }

        var nextRole = RoleValues[value];
        if (string.Equals(SelectedRole, nextRole, StringComparison.Ordinal))
        {
            return;
        }

        SelectedRole = nextRole;
        _ = LoadUsersPageAsync(page: 1, showSpinner: false);
    }

    partial void OnSelectedStatusIndexChanged(int value)
    {
        if (_suppressFilterReload || value < 0 || value >= StatusValues.Length)
        {
            return;
        }

        if (IsBusyAction)
        {
            SyncFilterIndices();
            return;
        }

        var nextStatus = StatusValues[value];
        if (string.Equals(SelectedStatus, nextStatus, StringComparison.Ordinal))
        {
            return;
        }

        SelectedStatus = nextStatus;
        _ = LoadUsersPageAsync(page: 1, showSpinner: false);
    }

    public async Task InitializeAsync()
    {
        await LoadActiveTabAsync(isRefresh: false, showSpinner: false);
        if (ActiveTab == AdminModerationTab.Users)
        {
            await PreloadOpenReportsCountAsync();
        }
    }

    /// <summary>
    /// Refreshes the active tab without toggling RefreshView.IsRefreshing (prevents WinUI 3 refresh loops).
    /// </summary>
    public Task RefreshSilentlyAsync() =>
        _isLoadingOrRefreshing || IsBusyAction
            ? Task.CompletedTask
            : LoadActiveTabAsync(isRefresh: true, showSpinner: false);

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusyAction || _isLoadingOrRefreshing)
        {
            IsRefreshing = false;
            return;
        }

        await LoadActiveTabAsync(isRefresh: true, showSpinner: false);
    }

    [RelayCommand]
    private async Task SelectUsersTabAsync()
    {
        if (IsBusyAction || (ActiveTab == AdminModerationTab.Users && Users.Count > 0))
        {
            return;
        }

        ActiveTab = AdminModerationTab.Users;
        ClearFeedback();
        await LoadUsersPageAsync(page: UsersCurrentPage, showSpinner: false);
    }

    [RelayCommand]
    private async Task SelectReportsTabAsync()
    {
        if (IsBusyAction || (ActiveTab == AdminModerationTab.Reports && Reports.Count > 0))
        {
            return;
        }

        ActiveTab = AdminModerationTab.Reports;
        CancelReject();
        ClearFeedback();
        await LoadReportsPageAsync(page: ReportsCurrentPage, showSpinner: false);
    }

    [RelayCommand]
    private Task PreviousUsersPageAsync() =>
        CanGoPreviousUsersPage
            ? LoadUsersPageAsync(page: UsersCurrentPage - 1, showSpinner: false)
            : Task.CompletedTask;

    [RelayCommand]
    private Task NextUsersPageAsync() =>
        CanGoNextUsersPage
            ? LoadUsersPageAsync(page: UsersCurrentPage + 1, showSpinner: false)
            : Task.CompletedTask;

    [RelayCommand]
    private Task PreviousReportsPageAsync() =>
        CanGoPreviousReportsPage
            ? LoadReportsPageAsync(page: ReportsCurrentPage - 1, showSpinner: false)
            : Task.CompletedTask;

    [RelayCommand]
    private Task NextReportsPageAsync() =>
        CanGoNextReportsPage
            ? LoadReportsPageAsync(page: ReportsCurrentPage + 1, showSpinner: false)
            : Task.CompletedTask;

    [RelayCommand]
    private async Task CallUserAsync(AdminUserListItemModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.PhoneNumber))
        {
            return;
        }

        await _deviceActions.DialPhoneAsync(item.PhoneNumber);
    }

    [RelayCommand]
    private async Task ApproveLandlordAsync(AdminUserListItemModel? item)
    {
        if (item is null || !item.IsPendingLandlord || IsBusyAction)
        {
            return;
        }

        IsBusyAction = true;
        ClearFeedback();
        try
        {
            var updated = await _adminGateway.ApproveLandlordAdminAsync(item.Id, item.Version);
            if (RejectingLandlord?.Id == item.Id)
            {
                CancelReject();
            }

            await ApplyUpdatedUserAsync(item, updated);
            SetFeedback(
                string.Format(CultureInfo.CurrentCulture, AppResources.GetString("AdminMod_ApprovedSuccess"), updated.FullName),
                isError: false);
        }
        catch (ApiException ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
            if (AdminFormatting.IsConcurrencyOrStateError(ex))
            {
                await LoadUsersPageAsync(page: UsersCurrentPage, showSpinner: false);
            }
        }
        catch (Exception ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
        }
        finally
        {
            IsBusyAction = false;
        }
    }

    [RelayCommand]
    private void BeginRejectLandlord(AdminUserListItemModel? item)
    {
        if (item is null || !item.IsPendingLandlord || IsBusyAction)
        {
            return;
        }

        RejectingLandlord = item;
        RejectReason = string.Empty;
        RejectReasonError = string.Empty;
        ClearFeedback();
    }

    [RelayCommand]
    private void CancelReject()
    {
        RejectingLandlord = null;
        RejectReason = string.Empty;
        RejectReasonError = string.Empty;
    }

    [RelayCommand]
    private async Task ConfirmRejectLandlordAsync()
    {
        var target = RejectingLandlord;
        if (target is null || IsBusyAction)
        {
            return;
        }

        var trimmed = RejectReason?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            RejectReasonError = AppResources.GetString("AdminMod_Reason_Required");
            return;
        }

        if (trimmed.Length > MaxReasonLength)
        {
            RejectReasonError = AppResources.GetString("AdminMod_Reason_TooLong");
            return;
        }

        RejectReasonError = string.Empty;
        IsBusyAction = true;
        ClearFeedback();
        try
        {
            var updated = await _adminGateway.RejectLandlordAsync(target.Id, new ReasonRequest(trimmed), target.Version);
            CancelReject();
            await ApplyUpdatedUserAsync(target, updated);
            SetFeedback(
                string.Format(CultureInfo.CurrentCulture, AppResources.GetString("AdminMod_RejectedSuccess"), updated.FullName),
                isError: false);
        }
        catch (ApiException ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
            if (AdminFormatting.IsConcurrencyOrStateError(ex))
            {
                CancelReject();
                await LoadUsersPageAsync(page: UsersCurrentPage, showSpinner: false);
            }
        }
        catch (Exception ex)
        {
            SetFeedback(ErrorMessageMapper.Map(ex, null), isError: true);
        }
        finally
        {
            IsBusyAction = false;
        }
    }

    [RelayCommand]
    private Task SearchUsersAsync()
    {
        if (IsBusyAction)
        {
            return Task.CompletedTask;
        }

        ActiveTab = AdminModerationTab.Users;
        ClearFeedback();
        return LoadUsersPageAsync(page: 1, showSpinner: false);
    }

    [RelayCommand]
    private Task ClearSearchAsync()
    {
        if (IsBusyAction)
        {
            return Task.CompletedTask;
        }

        SearchText = string.Empty;
        return SearchUsersAsync();
    }

    [RelayCommand]
    private Task FilterRoleAsync(string? role)
    {
        if (IsBusyAction)
        {
            return Task.CompletedTask;
        }

        SelectedRole = string.IsNullOrWhiteSpace(role) || string.Equals(role.Trim(), "All", StringComparison.OrdinalIgnoreCase)
            ? null
            : role.Trim();
        SyncFilterIndices();
        return LoadUsersPageAsync(page: 1, showSpinner: false);
    }

    [RelayCommand]
    private Task FilterStatusAsync(string? status)
    {
        if (IsBusyAction)
        {
            return Task.CompletedTask;
        }

        SelectedStatus = string.IsNullOrWhiteSpace(status) || string.Equals(status.Trim(), "All", StringComparison.OrdinalIgnoreCase)
            ? null
            : status.Trim();
        SyncFilterIndices();
        return LoadUsersPageAsync(page: 1, showSpinner: false);
    }

    [RelayCommand]
    private Task ResetFiltersAsync()
    {
        if (IsBusyAction)
        {
            return Task.CompletedTask;
        }

        _suppressFilterReload = true;
        try
        {
            SearchText = string.Empty;
            SelectedRole = null;
            SelectedStatus = null;
            SelectedRoleIndex = 0;
            SelectedStatusIndex = 0;
        }
        finally
        {
            _suppressFilterReload = false;
        }

        ClearFeedback();
        return LoadUsersPageAsync(page: 1, showSpinner: false);
    }

    [RelayCommand]
    private async Task OpenUserDetailAsync(AdminUserListItemModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Id) || _isNavigating)
        {
            return;
        }

        _isNavigating = true;
        try
        {
            await _navigation.GoToAsync($"{AppRoutes.AdminUser}?userId={Uri.EscapeDataString(item.Id)}");
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [RelayCommand]
    private Task FilterReportStatusAsync(string? status)
    {
        if (IsBusyAction)
        {
            return Task.CompletedTask;
        }

        ReportStatus? nextStatus;
        if (string.IsNullOrWhiteSpace(status) || string.Equals(status.Trim(), "All", StringComparison.OrdinalIgnoreCase))
        {
            nextStatus = null;
        }
        else if (Enum.TryParse<ReportStatus>(status.Trim(), ignoreCase: true, out var parsed))
        {
            nextStatus = parsed;
        }
        else
        {
            return Task.CompletedTask;
        }

        SelectedReportStatus = nextStatus;
        ActiveTab = AdminModerationTab.Reports;
        ClearFeedback();
        return LoadReportsPageAsync(page: 1, showSpinner: false);
    }

    [RelayCommand]
    private Task FilterReportTargetTypeAsync(string? targetType)
    {
        if (IsBusyAction)
        {
            return Task.CompletedTask;
        }

        ReportTargetType? nextTarget;
        if (string.IsNullOrWhiteSpace(targetType) || string.Equals(targetType.Trim(), "All", StringComparison.OrdinalIgnoreCase))
        {
            nextTarget = null;
        }
        else if (Enum.TryParse<ReportTargetType>(targetType.Trim(), ignoreCase: true, out var parsed))
        {
            nextTarget = parsed;
        }
        else
        {
            return Task.CompletedTask;
        }

        SelectedReportTargetType = nextTarget;
        if (SelectedReportReason.HasValue && !GetReasonsForTargetType(nextTarget).Contains(SelectedReportReason.Value))
        {
            SelectedReportReason = null;
        }

        RebuildAvailableReportReasons();
        ActiveTab = AdminModerationTab.Reports;
        ClearFeedback();
        return LoadReportsPageAsync(page: 1, showSpinner: false);
    }

    [RelayCommand]
    private Task SelectReportReasonAsync(AdminReportReasonChip? chip)
    {
        if (IsBusyAction || chip is null)
        {
            return Task.CompletedTask;
        }

        SelectedReportReason = chip.Reason;
        foreach (var item in AvailableReportReasons)
        {
            item.IsSelected = item.Reason == chip.Reason;
        }

        ActiveTab = AdminModerationTab.Reports;
        ClearFeedback();
        return LoadReportsPageAsync(page: 1, showSpinner: false);
    }

    [RelayCommand]
    private Task ResetReportFiltersAsync()
    {
        if (IsBusyAction)
        {
            return Task.CompletedTask;
        }

        SelectedReportStatus = ReportStatus.Open;
        SelectedReportTargetType = null;
        SelectedReportReason = null;
        RebuildAvailableReportReasons();
        ActiveTab = AdminModerationTab.Reports;
        ClearFeedback();
        return LoadReportsPageAsync(page: 1, showSpinner: false);
    }

    [RelayCommand]
    private async Task OpenReportDetailAsync(AdminReportQueueItemModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Id) || _isNavigating)
        {
            return;
        }

        _isNavigating = true;
        try
        {
            await _navigation.GoToAsync($"{AppRoutes.AdminReport}?reportId={Uri.EscapeDataString(item.Id)}");
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [RelayCommand]
    private Task OpenAdminDashboardAsync() => _navigation.GoToAsync(AppRoutes.AdminDashboard);

    [RelayCommand]
    private Task OpenAdminCampusesAsync() => _navigation.GoToAsync(AppRoutes.AdminCampuses);

    [RelayCommand]
    private Task OpenAdminAuditLogsAsync() => _navigation.GoToAsync(AppRoutes.AdminAuditLogs);

    protected override void OnLanguageChanged()
    {
        foreach (var user in Users)
        {
            user.RefreshLocalizedText();
        }

        foreach (var report in Reports)
        {
            report.RefreshLocalizedText();
        }

        foreach (var chip in ReportStatusChips)
        {
            chip.RefreshLocalizedText();
        }

        foreach (var chip in ReportTargetTypeChips)
        {
            chip.RefreshLocalizedText();
        }

        foreach (var chip in AvailableReportReasons)
        {
            chip.RefreshLocalizedText();
        }

        var savedRoleIndex = SelectedRoleIndex;
        var savedStatusIndex = SelectedStatusIndex;
        _suppressFilterReload = true;
        try
        {
            RoleFilterOptions = BuildRoleFilterOptions();
            StatusFilterOptions = BuildStatusFilterOptions();
            SelectedRoleIndex = savedRoleIndex;
            SelectedStatusIndex = savedStatusIndex;
        }
        finally
        {
            _suppressFilterReload = false;
        }

        OnPropertyChanged(nameof(UsersTabTitle));
        OnPropertyChanged(nameof(UsersCountText));
        OnPropertyChanged(nameof(ReportsTabTitle));
        OnPropertyChanged(nameof(ReportsCountText));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(EmptyActionText));
        OnPropertyChanged(nameof(UsersPageIndicatorText));
        OnPropertyChanged(nameof(UsersTotalSummaryText));
        OnPropertyChanged(nameof(ReportsPageIndicatorText));
        OnPropertyChanged(nameof(ReportsTotalSummaryText));
    }

    private Task LoadActiveTabAsync(bool isRefresh, bool showSpinner) =>
        ActiveTab == AdminModerationTab.Users
            ? LoadUsersPageAsync(page: UsersCurrentPage, isRefresh: isRefresh, showSpinner: showSpinner)
            : LoadReportsPageAsync(page: ReportsCurrentPage, isRefresh: isRefresh, showSpinner: showSpinner);

    private async Task LoadUsersPageAsync(int page, bool isRefresh = false, bool showSpinner = false)
    {
        var targetPage = Math.Max(1, page);
        _isLoadingOrRefreshing = true;
        try
        {
            await RunAsync(async () =>
            {
                var result = await _adminGateway.ListAdminUsersAsync(
                    search: string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
                    role: SelectedRole,
                    status: SelectedStatus,
                    pageNumber: targetPage,
                    pageSize: DefaultPageSize);

                Users.Clear();
                foreach (var dto in result.Items)
                {
                    Users.Add(new AdminUserListItemModel(dto));
                }

                UsersCurrentPage = Math.Max(1, result.PageNumber);
                TotalUsersCount = Math.Max(0, result.TotalCount);
                return Users.Count > 0;
            }, isRefresh: isRefresh, showSpinner: showSpinner);
        }
        finally
        {
            IsRefreshing = false;
            _isLoadingOrRefreshing = false;
        }
    }

    private async Task LoadReportsPageAsync(int page, bool isRefresh = false, bool showSpinner = false)
    {
        var targetPage = Math.Max(1, page);
        var executed = false;
        var loadedUnfilteredOpen = false;
        _isLoadingOrRefreshing = true;
        try
        {
            await RunAsync(async () =>
            {
                executed = true;

                // Snapshot active filters inside the RunAsync callback so queued filter changes
                // cannot race and overwrite the global OpenReportsCount KPI with a filtered count.
                var statusFilter = SelectedReportStatus;
                var targetTypeFilter = SelectedReportTargetType;
                var reasonFilter = SelectedReportReason;
                var isUnfilteredOpen = statusFilter == ReportStatus.Open
                    && !targetTypeFilter.HasValue
                    && !reasonFilter.HasValue;

                var result = await FetchReportsWithPageClampAsync(
                    statusFilter, targetTypeFilter, reasonFilter, targetPage);

                Reports.Clear();
                foreach (var dto in result.Items)
                {
                    Reports.Add(new AdminReportQueueItemModel(dto));
                }

                ReportsCurrentPage = Math.Max(1, result.PageNumber);
                ReportsTotalCount = Math.Max(0, result.TotalCount);
                loadedUnfilteredOpen = isUnfilteredOpen;
                if (isUnfilteredOpen)
                {
                    OpenReportsCount = ReportsTotalCount;
                }

                return Reports.Count > 0;
            }, isRefresh: isRefresh, showSpinner: showSpinner);

            if (executed && !loadedUnfilteredOpen && isRefresh && State is ViewState.Content or ViewState.Empty)
            {
                await PreloadOpenReportsCountAsync();
            }
        }
        finally
        {
            if (executed)
            {
                IsRefreshing = false;
            }

            _isLoadingOrRefreshing = IsLoading || IsRefreshing;
        }
    }

    private async Task<PagedResult<ReportDto>> FetchReportsWithPageClampAsync(
        ReportStatus? status,
        ReportTargetType? targetType,
        ReportReason? reason,
        int targetPage)
    {
        var result = await _adminGateway.ListReportsAsync(
            status: status,
            pageNumber: targetPage,
            pageSize: DefaultPageSize,
            targetType: targetType,
            reason: reason);

        // If the last item on page > 1 was resolved, clamp back to the last valid page
        // instead of showing a misleading empty state when earlier pages still have reports.
        if (result.Items.Count == 0 && result.TotalCount > 0 && targetPage > 1)
        {
            var lastValidPage = Math.Max(1, (int)Math.Ceiling((double)result.TotalCount / DefaultPageSize));
            var clampedPage = Math.Min(targetPage - 1, lastValidPage);
            result = await _adminGateway.ListReportsAsync(
                status: status,
                pageNumber: clampedPage,
                pageSize: DefaultPageSize,
                targetType: targetType,
                reason: reason);
        }

        return result;
    }

    partial void OnSelectedReportStatusChanged(ReportStatus? value) => SyncReportStatusChips();

    partial void OnSelectedReportTargetTypeChanged(ReportTargetType? value) => SyncReportTargetTypeChips();

    private void InitializeReportFilterChips()
    {
        ReportStatusChips.Clear();
        ReportStatusChips.Add(new AdminReportFilterChip("Open", "AdminMod_Reports_Status_Open", IsReportStatusOpen));
        ReportStatusChips.Add(new AdminReportFilterChip("ActionTaken", "AdminMod_Reports_Status_ActionTaken", IsReportStatusActionTaken));
        ReportStatusChips.Add(new AdminReportFilterChip("Dismissed", "AdminMod_Reports_Status_Dismissed", IsReportStatusDismissed));
        ReportStatusChips.Add(new AdminReportFilterChip("All", "AdminMod_Filter_All", IsReportStatusAll));

        ReportTargetTypeChips.Clear();
        ReportTargetTypeChips.Add(new AdminReportFilterChip("All", "AdminMod_Filter_All", IsReportTargetAll));
        ReportTargetTypeChips.Add(new AdminReportFilterChip("Listing", "AdminMod_Reports_Target_Listing", IsReportTargetListing));
        ReportTargetTypeChips.Add(new AdminReportFilterChip("User", "AdminMod_Reports_Target_User", IsReportTargetUser));
    }

    private void SyncReportStatusChips()
    {
        var activeParam = SelectedReportStatus?.ToString() ?? "All";
        foreach (var chip in ReportStatusChips)
        {
            chip.IsSelected = string.Equals(chip.Parameter, activeParam, StringComparison.Ordinal);
        }
    }

    private void SyncReportTargetTypeChips()
    {
        var activeParam = SelectedReportTargetType?.ToString() ?? "All";
        foreach (var chip in ReportTargetTypeChips)
        {
            chip.IsSelected = string.Equals(chip.Parameter, activeParam, StringComparison.Ordinal);
        }
    }

    private static ReportReason[] GetReasonsForTargetType(ReportTargetType? targetType) => targetType switch
    {
        ReportTargetType.Listing => ListingReportReasons,
        ReportTargetType.User => UserReportReasons,
        _ => AllReportReasons
    };

    private void RebuildAvailableReportReasons()
    {
        AvailableReportReasons.Clear();
        AvailableReportReasons.Add(new AdminReportReasonChip(null, !SelectedReportReason.HasValue));
        foreach (var reason in GetReasonsForTargetType(SelectedReportTargetType))
        {
            AvailableReportReasons.Add(new AdminReportReasonChip(reason, SelectedReportReason == reason));
        }
    }

    private async Task PreloadOpenReportsCountAsync()
    {
        try
        {
            var result = await _adminGateway.ListReportsAsync(
                status: ReportStatus.Open,
                pageNumber: 1,
                pageSize: 1);
            if (result is not null)
            {
                OpenReportsCount = Math.Max(0, result.TotalCount);
            }
        }
        catch
        {
            // Best-effort badge count preload; never block Users tab initialization.
        }
    }

    private async Task ApplyUpdatedUserAsync(AdminUserListItemModel existing, AdminUserDetailDto updated)
    {
        var index = Users.IndexOf(existing);
        if (IsStatusPendingLandlord)
        {
            if (index >= 0)
            {
                Users.RemoveAt(index);
            }

            TotalUsersCount = Math.Max(0, TotalUsersCount - 1);
            if (Users.Count == 0 && TotalUsersCount > 0)
            {
                var fallbackPage = Math.Min(UsersCurrentPage, UsersTotalPages);
                await LoadUsersPageAsync(page: fallbackPage, isRefresh: true, showSpinner: false);
                return;
            }

            HasContent = Users.Count > 0;
            State = HasContent ? ViewState.Content : ViewState.Empty;
            return;
        }

        if (index >= 0)
        {
            Users[index] = new AdminUserListItemModel(updated);
        }
    }

    private void SyncFilterIndices()
    {
        _suppressFilterReload = true;
        try
        {
            var roleIdx = Array.FindIndex(RoleValues, r => string.Equals(r, SelectedRole, StringComparison.OrdinalIgnoreCase));
            SelectedRoleIndex = roleIdx >= 0 ? roleIdx : 0;

            var statusIdx = Array.FindIndex(StatusValues, s => string.Equals(s, SelectedStatus, StringComparison.OrdinalIgnoreCase));
            SelectedStatusIndex = statusIdx >= 0 ? statusIdx : 0;
        }
        finally
        {
            _suppressFilterReload = false;
        }
    }

    private static IReadOnlyList<string> BuildRoleFilterOptions() =>
    [
        $"{AppResources.GetString("AdminMod_Filter_RoleLabel")}: {AppResources.GetString("AdminMod_Filter_All")}",
        AppResources.GetString("AdminMod_Filter_Role_Student"),
        AppResources.GetString("AdminMod_Filter_Role_Landlord"),
        AppResources.GetString("AdminMod_Filter_Role_Admin")
    ];

    private static IReadOnlyList<string> BuildStatusFilterOptions() =>
    [
        $"{AppResources.GetString("AdminMod_Filter_StatusLabel")}: {AppResources.GetString("AdminMod_Filter_All")}",
        AppResources.GetString("AdminMod_Filter_Status_PendingLandlord"),
        AppResources.GetString("AdminMod_Filter_Status_Active"),
        AppResources.GetString("AdminMod_Filter_Status_Locked"),
        AppResources.GetString("AdminMod_Filter_Status_RejectedLandlord")
    ];

    private void OnSessionChanged(bool sessionEnded)
    {
        if (sessionEnded || !string.Equals(_appSession?.CurrentRole, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            ClearSensitiveData();
        }
    }

    private void ClearSensitiveData()
    {
        _suppressFilterReload = true;
        try
        {
            Users.Clear();
            Reports.Clear();
            UsersCurrentPage = 1;
            TotalUsersCount = 0;
            ReportsCurrentPage = 1;
            ReportsTotalCount = 0;
            OpenReportsCount = 0;
            SearchText = string.Empty;
            SelectedRole = null;
            SelectedStatus = null;
            SelectedRoleIndex = 0;
            SelectedStatusIndex = 0;
            SelectedReportStatus = ReportStatus.Open;
            SelectedReportTargetType = null;
            SelectedReportReason = null;
            RebuildAvailableReportReasons();
            CancelReject();
            ClearFeedback();
            HasContent = false;
            State = ViewState.Empty;
        }
        finally
        {
            _suppressFilterReload = false;
        }
    }

    private void SetFeedback(string message, bool isError)
    {
        FeedbackMessage = message;
        IsFeedbackError = isError;
    }

    private void ClearFeedback()
    {
        FeedbackMessage = string.Empty;
        IsFeedbackError = false;
    }
}
