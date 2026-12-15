using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// Display item for a chat evidence message inside SCR-ADM-03 (US20 AC2, BR-CHT-02, BR-RPT-09).
/// </summary>
public sealed partial class AdminReportChatMessageItemModel : ObservableObject
{
    public string Id { get; }
    public string SenderId { get; }
    public string SenderName { get; }
    public UserRole SenderRole { get; }
    public string Body { get; }
    public DateTime SentAtUtc { get; }
    public bool IsFromReportedUser { get; }

    [ObservableProperty]
    public partial string SenderTagText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SenderRoleLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SentAtText { get; set; } = string.Empty;

    public AdminReportChatMessageItemModel(ReportChatMessageDto dto, bool isFromReportedUser)
    {
        ArgumentNullException.ThrowIfNull(dto);

        Id = dto.Id;
        SenderId = dto.SenderId;
        SenderName = dto.SenderName;
        SenderRole = dto.SenderRole;
        Body = dto.Body;
        SentAtUtc = dto.SentAtUtc;
        IsFromReportedUser = isFromReportedUser;

        RefreshLocalizedText();
    }

    public void RefreshLocalizedText()
    {
        SenderTagText = AppResources.GetString(
            IsFromReportedUser ? "AdminReport_Chat_ReportedUserTag" : "AdminReport_Chat_ReporterTag");
        SenderRoleLabel = AdminFormatting.GetRoleLabel(SenderRole);
        SentAtText = AdminFormatting.FormatDateTime(SentAtUtc);
    }
}

/// <summary>
/// Selectable target-scoped enforcement option in SCR-ADM-03 (US20 AC3, BR-RPT-04, BR-RPT-08).
/// </summary>
public sealed partial class AdminReportEnforcementOption : ObservableObject
{
    private readonly ReportTargetType _targetType;

    public ReportEnforcementAction Action { get; }
    public bool IsDestructive => Action is ReportEnforcementAction.SuspendListing or ReportEnforcementAction.LockUser;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelectedDestructive))]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial bool IsSelected { get; set; }

    public bool IsSelectedDestructive => IsSelected && IsDestructive;

    public string AccessibilityText => IsSelected
        ? $"{Title}, {AppResources.GetString("Campus_Row_Selected")}"
        : Title;

    public AdminReportEnforcementOption(ReportTargetType targetType, ReportEnforcementAction action, bool isSelected)
    {
        _targetType = targetType;
        Action = action;
        IsSelected = isSelected;
        RefreshLocalizedText();
    }

    public void RefreshLocalizedText()
    {
        (Title, Description) = (_targetType, Action) switch
        {
            (ReportTargetType.Listing, ReportEnforcementAction.WarnUser) => (
                AppResources.GetString("AdminReport_Action_WarnLandlord"),
                AppResources.GetString("AdminReport_Action_WarnLandlord_Desc")),
            (ReportTargetType.Listing, ReportEnforcementAction.SuspendListing) => (
                AppResources.GetString("AdminReport_Action_SuspendListing"),
                AppResources.GetString("AdminReport_Action_SuspendListing_Desc")),
            (ReportTargetType.User, ReportEnforcementAction.WarnUser) => (
                AppResources.GetString("AdminReport_Action_WarnUser"),
                AppResources.GetString("AdminReport_Action_WarnUser_Desc")),
            (ReportTargetType.User, ReportEnforcementAction.LockUser) => (
                AppResources.GetString("AdminReport_Action_LockUser"),
                AppResources.GetString("AdminReport_Action_LockUser_Desc")),
            _ => (AdminFormatting.GetEnforcementActionLabel(Action), string.Empty)
        };
        OnPropertyChanged(nameof(AccessibilityText));
    }
}

/// <summary>
/// Presentation PageModel for SCR-ADM-03 (Unified Admin Report Detail &amp; Resolution — US12, US18, US20 AC2–AC4, UC-42, BR-RPT-04..09, BR-LST-04, BR-CHT-02, US15).
/// Backed exclusively by <see cref="IAdminGateway.GetReportDetailAsync"/> with ETag optimistic concurrency on resolve.
/// </summary>
#if !UNIT_TESTS
[QueryProperty(nameof(RoomId), "roomId")]
[QueryProperty(nameof(ReportId), "reportId")]
#endif
public sealed partial class AdminReportDetailPageModel : BasePageModel
{
    public const int MaxNoteLength = 500;
    public const int MinSuspendReasonLength = 5;

    private readonly IAdminGateway _adminGateway;
    private readonly ISessionStore _sessionStore;
    private readonly INavigationService _navigation;
    private readonly IDeviceActions? _deviceActions;
    private readonly IAppSession? _appSession;
    private readonly Func<DateTime> _utcNow;

    private ReportDetailDto? _detail;
    private string? _noteErrorKey;
    private string? _actionErrorKey;
    private string? _errorResourceKey;
    private string? _submitErrorResourceKey;
    private Exception? _lastSubmitException;
    private bool _isNavigating;

    [ObservableProperty]
    public partial string RoomId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReportId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsOffline { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderTitle))]
    public partial bool IsHighPriority { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListingTarget))]
    [NotifyPropertyChangedFor(nameof(IsUserTarget))]
    [NotifyPropertyChangedFor(nameof(TargetTypeGlyph))]
    [NotifyPropertyChangedFor(nameof(SubjectUserAccessibilityText))]
    [NotifyPropertyChangedFor(nameof(CallSubjectAccessibilityText))]
    public partial ReportTargetType TargetType { get; set; } = ReportTargetType.Listing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    [NotifyPropertyChangedFor(nameof(IsResolved))]
    [NotifyPropertyChangedFor(nameof(IsStatusActionTaken))]
    [NotifyPropertyChangedFor(nameof(IsStatusDismissed))]
    [NotifyPropertyChangedFor(nameof(ShowStickyResolveBar))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(IsDestructiveSubmitEnabled))]
    public partial ReportStatus Status { get; set; } = ReportStatus.Open;

    [ObservableProperty]
    public partial string TargetTypeLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int OpenReportsCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPriorViolations))]
    public partial int ViolationHistoryCount { get; set; }

    [ObservableProperty]
    public partial string OpenReportsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ViolationHistoryText { get; set; } = string.Empty;

    // Listing target context (AC2)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListingSummaryAccessibilityText))]
    public partial string ListingTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ListingMetaLine { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasListingAddress))]
    public partial string ListingAddress { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasListingThumbnail))]
    public partial string? ListingThumbnailUrl { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IdempotentHintText))]
    [NotifyPropertyChangedFor(nameof(HasIdempotentHint))]
    public partial bool IsListingSuspended { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubjectUserAccessibilityText))]
    [NotifyPropertyChangedFor(nameof(CallSubjectAccessibilityText))]
    public partial string LandlordName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LandlordInitials { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LandlordEmail { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLandlordPhone))]
    [NotifyPropertyChangedFor(nameof(CallSubjectAccessibilityText))]
    public partial string LandlordPhoneNumber { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FormattedLandlordPhone { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LandlordStatusLabel { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLandlordVerifiedBadge))]
    public partial bool IsLandlordLocked { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLandlordVerifiedBadge))]
    public partial bool IsLandlordVerified { get; set; }

    // User target context (AC2)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubjectUserAccessibilityText))]
    [NotifyPropertyChangedFor(nameof(CallSubjectAccessibilityText))]
    public partial string TargetUserName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetUserInitials { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetUserEmail { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargetUserPhone))]
    [NotifyPropertyChangedFor(nameof(CallSubjectAccessibilityText))]
    public partial string TargetUserPhoneNumber { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FormattedTargetUserPhone { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetUserRoleLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetUserStatusLabel { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTargetUserVerifiedBadge))]
    public partial bool IsTargetUserLocked { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IdempotentHintText))]
    [NotifyPropertyChangedFor(nameof(HasIdempotentHint))]
    public partial bool IsTargetUserLockedByAdmin { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTargetUserVerifiedBadge))]
    public partial bool IsTargetUserVerified { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargetUserLockReason))]
    public partial string TargetUserLockReason { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetUserCreatedAtText { get; set; } = string.Empty;

    // Report & Reporter context (AC2)
    [ObservableProperty]
    public partial string ReasonLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReportCreatedAtText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReportRelativeTimeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReporterName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReporterEmail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReporterRoleLabel { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReportNote))]
    [NotifyPropertyChangedFor(nameof(ReportNoteDisplayText))]
    public partial string ReportNote { get; set; } = string.Empty;

    // Chat snippet evidence (AC2, BR-CHT-02)
    [ObservableProperty]
    public partial bool HasChatSnippet { get; set; }

    [ObservableProperty]
    public partial bool HasChatMessages { get; set; }

    [ObservableProperty]
    public partial string ChatRoomContextText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasChatRoomLink { get; set; }

    // Read-only resolution summary (when Status != Open)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResolvedAction))]
    public partial string ResolvedActionLabel { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResolvedByText))]
    public partial string ResolvedByText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResolvedNote))]
    public partial string ResolvedNote { get; set; } = string.Empty;

    // Resolution form state (when Status == Open, AC3)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDismissSelected))]
    [NotifyPropertyChangedFor(nameof(IsTakeActionSelected))]
    [NotifyPropertyChangedFor(nameof(IsDestructiveActionSelected))]
    [NotifyPropertyChangedFor(nameof(IsDestructiveSubmitEnabled))]
    [NotifyPropertyChangedFor(nameof(ShowImpactWarning))]
    [NotifyPropertyChangedFor(nameof(ImpactWarningText))]
    [NotifyPropertyChangedFor(nameof(IdempotentHintText))]
    [NotifyPropertyChangedFor(nameof(HasIdempotentHint))]
    [NotifyPropertyChangedFor(nameof(NoteLabelText))]
    [NotifyPropertyChangedFor(nameof(NotePlaceholderText))]
    [NotifyPropertyChangedFor(nameof(ResolveButtonText))]
    [NotifyPropertyChangedFor(nameof(ResolveButtonAccessibilityText))]
    [NotifyPropertyChangedFor(nameof(DismissAccessibilityText))]
    [NotifyPropertyChangedFor(nameof(TakeActionAccessibilityText))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    public partial ReportResolution? SelectedResolution { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDestructiveActionSelected))]
    [NotifyPropertyChangedFor(nameof(IsDestructiveSubmitEnabled))]
    [NotifyPropertyChangedFor(nameof(ShowImpactWarning))]
    [NotifyPropertyChangedFor(nameof(ImpactWarningText))]
    [NotifyPropertyChangedFor(nameof(IdempotentHintText))]
    [NotifyPropertyChangedFor(nameof(HasIdempotentHint))]
    [NotifyPropertyChangedFor(nameof(NoteLabelText))]
    [NotifyPropertyChangedFor(nameof(NotePlaceholderText))]
    [NotifyPropertyChangedFor(nameof(ResolveButtonText))]
    [NotifyPropertyChangedFor(nameof(ResolveButtonAccessibilityText))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    public partial ReportEnforcementAction? SelectedEnforcementAction { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoteLength))]
    [NotifyPropertyChangedFor(nameof(IsNoteOverLimit))]
    [NotifyPropertyChangedFor(nameof(NoteLengthText))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(IsDestructiveSubmitEnabled))]
    public partial string ResolutionNote { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActionError))]
    public partial string ActionErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoteError))]
    public partial string NoteErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSubmitError))]
    public partial string SubmitErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotSubmitting))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(IsDestructiveSubmitEnabled))]
    [NotifyPropertyChangedFor(nameof(ResolveButtonText))]
    public partial bool IsSubmitting { get; set; }

    public ObservableCollection<AdminReportChatMessageItemModel> ChatMessages { get; } = [];
    public ObservableCollection<AdminReportEnforcementOption> EnforcementOptions { get; } = [];

    public bool IsListingTarget => TargetType == ReportTargetType.Listing;
    public bool IsUserTarget => TargetType == ReportTargetType.User;
    public string TargetTypeGlyph => IsUserTarget ? FluentUI.person_20_regular : FluentUI.home_20_regular;
    public bool IsOpen => Status == ReportStatus.Open;
    public bool IsResolved => Status != ReportStatus.Open;
    public bool IsStatusActionTaken => Status == ReportStatus.ActionTaken;
    public bool IsStatusDismissed => Status == ReportStatus.Dismissed;
    public bool HasPriorViolations => ViolationHistoryCount > 0;
    public bool HasListingAddress => !string.IsNullOrWhiteSpace(ListingAddress);
    public bool HasListingThumbnail => !string.IsNullOrWhiteSpace(ListingThumbnailUrl);
    public bool IsLandlordVerifiedBadge => !IsLandlordLocked && IsLandlordVerified;
    public bool IsTargetUserVerifiedBadge => !IsTargetUserLocked && IsTargetUserVerified;
    public bool HasLandlordPhone => !string.IsNullOrWhiteSpace(LandlordPhoneNumber);
    public bool HasTargetUserPhone => !string.IsNullOrWhiteSpace(TargetUserPhoneNumber);
    public bool HasTargetUserLockReason => !string.IsNullOrWhiteSpace(TargetUserLockReason);
    public bool HasReportNote => !string.IsNullOrWhiteSpace(ReportNote);
    public bool HasResolvedAction => !string.IsNullOrWhiteSpace(ResolvedActionLabel);
    public bool HasResolvedByText => !string.IsNullOrWhiteSpace(ResolvedByText);
    public bool HasResolvedNote => !string.IsNullOrWhiteSpace(ResolvedNote);

    public bool IsDismissSelected => SelectedResolution == ReportResolution.Dismissed;
    public bool IsTakeActionSelected => SelectedResolution == ReportResolution.ActionTaken;
    public bool IsDestructiveActionSelected =>
        SelectedResolution == ReportResolution.ActionTaken
        && SelectedEnforcementAction is ReportEnforcementAction.SuspendListing or ReportEnforcementAction.LockUser;
    public bool IsDestructiveSubmitEnabled => IsDestructiveActionSelected && CanSubmit;
    public bool ShowImpactWarning => IsDestructiveActionSelected;
    public bool IsNotSubmitting => !IsSubmitting;
    public int NoteLength => (ResolutionNote ?? string.Empty).Length;
    public bool IsNoteOverLimit => (ResolutionNote ?? string.Empty).Trim().Length > MaxNoteLength;
    public string NoteLengthText => $"{NoteLength} / {MaxNoteLength}";
    public bool HasActionError => !string.IsNullOrWhiteSpace(ActionErrorMessage);
    public bool HasNoteError => !string.IsNullOrWhiteSpace(NoteErrorMessage);
    public bool HasSubmitError => !string.IsNullOrWhiteSpace(SubmitErrorMessage);
    public bool ShowStickyResolveBar => State == ViewState.Content && HasContent && IsOpen;

    public int MinimumNoteLength => SelectedResolution switch
    {
        ReportResolution.Dismissed => 0,
        ReportResolution.ActionTaken when SelectedEnforcementAction == ReportEnforcementAction.SuspendListing => MinSuspendReasonLength,
        ReportResolution.ActionTaken => 1,
        _ => 1
    };

    public bool CanSubmit =>
        State == ViewState.Content &&
        HasContent &&
        IsOpen &&
        SelectedResolution.HasValue &&
        !IsSubmitting &&
        !IsNoteOverLimit &&
        (SelectedResolution == ReportResolution.Dismissed
            || (SelectedEnforcementAction.HasValue
                && (ResolutionNote ?? string.Empty).Trim().Length >= MinimumNoteLength));

    public string HeaderTitle => AppResources.GetString(
        IsHighPriority ? "AdminReport_Title_HighPriority" : "AdminReport_Title");

    public string ReportNoteDisplayText => HasReportNote
        ? ReportNote
        : AppResources.GetString("AdminReport_NoNote");

    public string ImpactWarningText => SelectedEnforcementAction switch
    {
        ReportEnforcementAction.SuspendListing => AppResources.GetString("AdminReport_Impact_Suspend"),
        ReportEnforcementAction.LockUser => AppResources.GetString("AdminReport_Impact_Lock"),
        _ => string.Empty
    };

    public string IdempotentHintText
    {
        get
        {
            if (SelectedResolution != ReportResolution.ActionTaken)
            {
                return string.Empty;
            }

            if (SelectedEnforcementAction == ReportEnforcementAction.SuspendListing && IsListingSuspended)
            {
                return AppResources.GetString("AdminReport_Hint_AlreadySuspended");
            }

            if (SelectedEnforcementAction == ReportEnforcementAction.LockUser && IsTargetUserLockedByAdmin)
            {
                return AppResources.GetString("AdminReport_Hint_AlreadyLocked");
            }

            return string.Empty;
        }
    }

    public bool HasIdempotentHint => !string.IsNullOrWhiteSpace(IdempotentHintText);

    public string NoteLabelText => SelectedResolution == ReportResolution.Dismissed
        ? AppResources.GetString("AdminReport_Note_OptionalLabel")
        : AppResources.GetString("AdminReport_Note_RequiredLabel");

    public string NotePlaceholderText => SelectedResolution switch
    {
        ReportResolution.Dismissed => AppResources.GetString("AdminReport_Note_OptionalPlaceholder"),
        ReportResolution.ActionTaken when SelectedEnforcementAction == ReportEnforcementAction.SuspendListing =>
            AppResources.GetString("AdminReport_Note_SuspendPlaceholder"),
        ReportResolution.ActionTaken => AppResources.GetString("AdminReport_Note_RequiredPlaceholder"),
        _ => AppResources.GetString("AdminReport_Note_Placeholder")
    };

    public string ResolveButtonText => IsSubmitting ? string.Empty : ResolveButtonAccessibilityText;

    public string ResolveButtonAccessibilityText
    {
        get
        {
            if (SelectedResolution == ReportResolution.Dismissed)
            {
                return AppResources.GetString("AdminReport_Button_Dismiss");
            }

            if (SelectedResolution == ReportResolution.ActionTaken)
            {
                return SelectedEnforcementAction switch
                {
                    ReportEnforcementAction.SuspendListing => AppResources.GetString("AdminReport_Button_Suspend"),
                    ReportEnforcementAction.LockUser => AppResources.GetString("AdminReport_Button_Lock"),
                    ReportEnforcementAction.WarnUser => AppResources.GetString("AdminReport_Button_Warn"),
                    _ => AppResources.GetString("AdminReport_ResolveButton")
                };
            }

            return AppResources.GetString("AdminReport_ResolveButton");
        }
    }

    public string ListingSummaryAccessibilityText => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("AdminReport_OpenListing_Description"),
        ListingTitle);

    public string SubjectUserAccessibilityText => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("AdminReport_OpenUser_Description"),
        IsUserTarget ? TargetUserName : LandlordName);

    public string CallSubjectAccessibilityText => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("AdminReport_CallSubject_Description"),
        IsUserTarget ? TargetUserName : LandlordName);

    public string DismissAccessibilityText => IsDismissSelected
        ? $"{AppResources.GetString("AdminReport_Option_Dismiss")}, {AppResources.GetString("Campus_Row_Selected")}"
        : AppResources.GetString("AdminReport_Option_Dismiss");

    public string TakeActionAccessibilityText => IsTakeActionSelected
        ? $"{AppResources.GetString("AdminReport_Option_TakeAction")}, {AppResources.GetString("Campus_Row_Selected")}"
        : AppResources.GetString("AdminReport_Option_TakeAction");

    public AdminReportDetailPageModel(
        IAdminGateway adminGateway,
        ISessionStore sessionStore,
        INavigationService navigation,
        Func<DateTime>? utcNow = null,
        IDeviceActions? deviceActions = null,
        IAppSession? appSession = null)
    {
        ArgumentNullException.ThrowIfNull(adminGateway);
        ArgumentNullException.ThrowIfNull(sessionStore);
        ArgumentNullException.ThrowIfNull(navigation);

        _adminGateway = adminGateway;
        _sessionStore = sessionStore;
        _navigation = navigation;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _deviceActions = deviceActions;
        _appSession = appSession;

        if (_appSession is not null)
        {
            _ = new WeakAdminSessionSubscription<AdminReportDetailPageModel>(
                this,
                _appSession,
                static (target, sessionEnded) => target.OnSessionChanged(sessionEnded));
        }

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(State) or nameof(HasContent))
            {
                NotifyStickyAndSubmitState();
            }
        };
    }

    public Task InitializeAsync(string? reportId, CancellationToken ct = default)
    {
        ReportId = reportId?.Trim() ?? string.Empty;
        return InitializeAsync(ct);
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await RunAsync(() => LoadCoreAsync(resetForm: true, ct));
        if (_errorResourceKey is not null)
        {
            ErrorMessage = AppResources.GetString(_errorResourceKey);
        }

        NotifyStickyAndSubmitState();
    }

    /// <summary>
    /// Refreshes report detail silently on page re-appear (e.g., returning from AdminUserDetail or RoomDetail)
    /// without clearing an open resolution draft or showing a blocking spinner.
    /// </summary>
    public async Task RefreshSilentlyAsync(CancellationToken ct = default)
    {
        if (IsSubmitting || IsLoading || IsRefreshing || string.IsNullOrWhiteSpace(ReportId))
        {
            return;
        }

        await RunAsync(() => LoadCoreAsync(resetForm: false, ct), isRefresh: true, showSpinner: false);
        if (_errorResourceKey is not null)
        {
            ErrorMessage = AppResources.GetString(_errorResourceKey);
        }

        NotifyStickyAndSubmitState();
    }

    public new IAsyncRelayCommand RetryCommand => RetryLoadCommand;

    [RelayCommand]
    private Task RetryLoadAsync(CancellationToken ct = default) => InitializeAsync(ct);

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken ct = default)
    {
        if (IsSubmitting)
        {
            return;
        }

        ClearSubmitErrors();
        await RunAsync(() => LoadCoreAsync(resetForm: false, ct), isRefresh: true);
        if (_errorResourceKey is not null)
        {
            ErrorMessage = AppResources.GetString(_errorResourceKey);
        }

        NotifyStickyAndSubmitState();
    }

    [RelayCommand]
    private void SelectDismiss()
    {
        if (!IsOpen || IsSubmitting)
        {
            return;
        }

        SelectedResolution = ReportResolution.Dismissed;
        SelectedEnforcementAction = null;
        SyncEnforcementOptionSelection();
        ClearSubmitErrors();
        RevalidateNoteLengthIfNeeded();
    }

    [RelayCommand]
    private void SelectTakeAction()
    {
        if (!IsOpen || IsSubmitting)
        {
            return;
        }

        SelectedResolution = ReportResolution.ActionTaken;
        ClearSubmitErrors();
        RevalidateNoteLengthIfNeeded();
    }

    [RelayCommand]
    private void SelectEnforcementAction(AdminReportEnforcementOption? option)
    {
        if (!IsOpen || IsSubmitting || option is null || _detail is null)
        {
            return;
        }

        if (!IsEnforcementActionAllowedForTarget(_detail.TargetType, option.Action))
        {
            return;
        }

        SelectedResolution = ReportResolution.ActionTaken;
        SelectedEnforcementAction = option.Action;
        SyncEnforcementOptionSelection();
        ClearActionError();
        ClearSubmitErrors();
        RevalidateNoteLengthIfNeeded();
    }

    [RelayCommand]
    private async Task ResolveReportAsync(CancellationToken ct = default)
    {
        if (IsSubmitting || _detail is null || !IsOpen || !SelectedResolution.HasValue)
        {
            return;
        }

        ClearSubmitErrors();

        var resolution = SelectedResolution.Value;
        var trimmedNote = (ResolutionNote ?? string.Empty).Trim();

        if (trimmedNote.Length > MaxNoteLength)
        {
            SetNoteError("AdminReport_Note_TooLongError");
            return;
        }

        ReportEnforcementAction? action = null;
        string? payloadNote;

        if (resolution == ReportResolution.Dismissed)
        {
            // US20 AC3, BR-RPT-04: Dismissed allows optional note (0-500 chars; blank -> null) and action must be null.
            payloadNote = trimmedNote.Length == 0 ? null : trimmedNote;
        }
        else
        {
            if (!SelectedEnforcementAction.HasValue
                || !IsEnforcementActionAllowedForTarget(_detail.TargetType, SelectedEnforcementAction.Value))
            {
                SetActionError("AdminReport_Action_RequiredError");
                return;
            }

            action = SelectedEnforcementAction.Value;

            if (string.IsNullOrEmpty(trimmedNote))
            {
                SetNoteError("AdminReport_Note_RequiredError");
                return;
            }

            // BR-LST-04 / BR-RPT-04: Room.Suspend requires 5-500 characters.
            if (action == ReportEnforcementAction.SuspendListing && trimmedNote.Length < MinSuspendReasonLength)
            {
                SetNoteError("AdminReport_Note_MinSuspendError");
                return;
            }

            payloadNote = trimmedNote;
        }

        IsSubmitting = true;
        IsOffline = false;

        try
        {
            var request = new ResolveReportRequest(resolution, action, payloadNote);
            await _adminGateway.ResolveReportAsync(_detail.Id, request, _detail.Version, ct);

            if (_deviceActions is not null)
            {
                await _deviceActions.DisplayToastAsync(GetSuccessToastMessage(resolution, action));
            }

            await _navigation.GoBackAsync();
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation on back navigation.
        }
        catch (ApiException ex)
        {
            if (ex.StatusCode == HttpStatusCode.Unauthorized
                || string.Equals(ex.ErrorCode, "UNAUTHORIZED", StringComparison.Ordinal)
                || string.Equals(ex.ErrorCode, "INVALID_TOKEN", StringComparison.Ordinal))
            {
                _lastSubmitException = null;
                _submitErrorResourceKey = "AdminReport_SessionExpired";
                SubmitErrorMessage = AppResources.GetString(_submitErrorResourceKey);
            }
            else
            {
                _submitErrorResourceKey = null;
                _lastSubmitException = ex;
                SubmitErrorMessage = ErrorMessageMapper.Map(ex, AppResources.Culture);
            }

            if (AdminFormatting.IsConcurrencyOrStateError(ex))
            {
                await ReloadAfterConcurrencyConflictAsync(ct);
            }
        }
        catch (Exception ex)
        {
            _submitErrorResourceKey = null;
            _lastSubmitException = ex;
            SubmitErrorMessage = ErrorMessageMapper.Map(ex, AppResources.Culture);
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    private async Task BackAsync()
    {
        if (_isNavigating)
        {
            return;
        }

        _isNavigating = true;
        try
        {
            await _navigation.GoBackAsync();
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [RelayCommand]
    private async Task OpenListingDetailAsync()
    {
        var roomId = _detail?.Listing?.RoomId;
        if (IsSubmitting || _isNavigating || string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        _isNavigating = true;
        try
        {
            await _navigation.GoToAsync(
                AppRoutes.RoomDetail,
                new Dictionary<string, object> { ["roomId"] = roomId });
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [RelayCommand]
    private async Task OpenChatRoomAsync()
    {
        var roomId = _detail?.ChatSnippet?.RoomId;
        if (IsSubmitting || _isNavigating || string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        _isNavigating = true;
        try
        {
            await _navigation.GoToAsync(
                AppRoutes.RoomDetail,
                new Dictionary<string, object> { ["roomId"] = roomId });
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [RelayCommand]
    private async Task OpenSubjectUserDetailAsync()
    {
        var userId = IsUserTarget
            ? _detail?.TargetUser?.UserId
            : _detail?.Listing?.LandlordId;

        if (IsSubmitting || _isNavigating || string.IsNullOrWhiteSpace(userId))
        {
            return;
        }

        _isNavigating = true;
        try
        {
            await _navigation.GoToAsync($"{AppRoutes.AdminUser}?userId={Uri.EscapeDataString(userId)}");
        }
        finally
        {
            _isNavigating = false;
        }
    }

    [RelayCommand]
    private async Task CallSubjectPhoneAsync()
    {
        if (IsSubmitting || _isNavigating || _deviceActions is null)
        {
            return;
        }

        var phone = IsUserTarget
            ? _detail?.TargetUser?.PhoneNumber
            : _detail?.Listing?.LandlordPhoneNumber;

        if (string.IsNullOrWhiteSpace(phone))
        {
            return;
        }

        _isNavigating = true;
        try
        {
            await _deviceActions.DialPhoneAsync(phone.Trim());
        }
        finally
        {
            _isNavigating = false;
        }
    }

    partial void OnResolutionNoteChanged(string value)
    {
        RevalidateNoteLengthIfNeeded();
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();

        if (_detail is not null)
        {
            ApplyLocalizedPresentation(_detail);
        }

        foreach (var msg in ChatMessages)
        {
            msg.RefreshLocalizedText();
        }

        foreach (var option in EnforcementOptions)
        {
            option.RefreshLocalizedText();
        }

        OnPropertyChanged(nameof(HeaderTitle));
        OnPropertyChanged(nameof(ReportNoteDisplayText));
        OnPropertyChanged(nameof(ImpactWarningText));
        OnPropertyChanged(nameof(IdempotentHintText));
        OnPropertyChanged(nameof(NoteLabelText));
        OnPropertyChanged(nameof(NotePlaceholderText));
        OnPropertyChanged(nameof(ResolveButtonText));
        OnPropertyChanged(nameof(ResolveButtonAccessibilityText));
        OnPropertyChanged(nameof(ListingSummaryAccessibilityText));
        OnPropertyChanged(nameof(SubjectUserAccessibilityText));
        OnPropertyChanged(nameof(CallSubjectAccessibilityText));
        OnPropertyChanged(nameof(DismissAccessibilityText));
        OnPropertyChanged(nameof(TakeActionAccessibilityText));

        if (_errorResourceKey is not null)
        {
            ErrorMessage = AppResources.GetString(_errorResourceKey);
        }

        if (_actionErrorKey is not null)
        {
            ActionErrorMessage = AppResources.GetString(_actionErrorKey);
        }

        if (_noteErrorKey is not null)
        {
            NoteErrorMessage = AppResources.GetString(_noteErrorKey);
        }

        if (_submitErrorResourceKey is not null)
        {
            SubmitErrorMessage = AppResources.GetString(_submitErrorResourceKey);
        }
        else if (_lastSubmitException is not null)
        {
            SubmitErrorMessage = ErrorMessageMapper.Map(_lastSubmitException, AppResources.Culture);
        }
    }

    private async Task<bool> LoadCoreAsync(bool resetForm, CancellationToken ct)
    {
        _errorResourceKey = null;
        IsOffline = false;

        if (string.IsNullOrWhiteSpace(ReportId))
        {
            _detail = null;
            _errorResourceKey = "AdminReport_InvalidParams";
            throw new InvalidOperationException("Missing reportId.");
        }

        if (!await _sessionStore.HasValidTokenAsync(ct))
        {
            _detail = null;
            _errorResourceKey = "AdminReport_SessionExpired";
            throw new UnauthorizedAccessException("Admin session is missing or expired.");
        }

        try
        {
            var detail = await _adminGateway.GetReportDetailAsync(ReportId.Trim(), ct);
            ApplyDetail(detail, resetForm: resetForm);
            return true;
        }
        catch (ApiException ex) when (ex.IsNetworkError)
        {
            IsOffline = true;
            throw;
        }
        catch (ApiException ex) when (
            ex.StatusCode == HttpStatusCode.NotFound
            || string.Equals(ex.ErrorCode, ProblemCodes.NotFound, StringComparison.Ordinal))
        {
            _detail = null;
            ChatMessages.Clear();
            HasChatMessages = false;
            EnforcementOptions.Clear();
            return false;
        }
    }

    private async Task ReloadAfterConcurrencyConflictAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ReportId))
        {
            return;
        }

        try
        {
            var refreshed = await _adminGateway.GetReportDetailAsync(ReportId.Trim(), ct);
            var shouldResetForm = refreshed.Status != ReportStatus.Open;
            ApplyDetail(refreshed, resetForm: shouldResetForm);
            HasContent = true;
            State = ViewState.Content;
        }
        catch (ApiException ex) when (
            ex.StatusCode == HttpStatusCode.NotFound
            || string.Equals(ex.ErrorCode, ProblemCodes.NotFound, StringComparison.Ordinal))
        {
            _detail = null;
            ChatMessages.Clear();
            HasChatMessages = false;
            EnforcementOptions.Clear();
            HasContent = false;
            State = ViewState.Empty;
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation.
        }
        catch
        {
            // Best-effort refresh; keep existing conflict banner visible.
        }
    }

    private void ApplyDetail(ReportDetailDto detail, bool resetForm)
    {
        var previousTargetType = _detail?.TargetType;
        var previousId = _detail?.Id;
        _detail = detail;

        TargetType = detail.TargetType;
        Status = detail.Status;
        IsHighPriority = detail.IsHighPriority;
        OpenReportsCount = Math.Max(0, detail.OpenReportsCount);
        ViolationHistoryCount = Math.Max(0, detail.ViolationHistoryCount);

        if (detail.Listing is not null)
        {
            RoomId = detail.Listing.RoomId;
            ListingTitle = detail.Listing.Title;
            ListingAddress = detail.Listing.AddressDisplay;
            ListingThumbnailUrl = detail.Listing.CoverThumbUrl;
            IsListingSuspended = detail.Listing.Status == ListingStatus.Suspended;

            LandlordName = detail.Listing.LandlordName;
            LandlordInitials = AdminFormatting.GetInitials(detail.Listing.LandlordName);
            LandlordEmail = detail.Listing.LandlordEmail;
            LandlordPhoneNumber = detail.Listing.LandlordPhoneNumber ?? string.Empty;
            FormattedLandlordPhone = AdminFormatting.FormatPhoneNumber(detail.Listing.LandlordPhoneNumber);
            IsLandlordLocked = detail.Listing.LandlordIsLocked;
            IsLandlordVerified = detail.Listing.LandlordIsVerified;
        }
        else
        {
            ListingTitle = string.Empty;
            ListingAddress = string.Empty;
            ListingThumbnailUrl = null;
            IsListingSuspended = false;
            LandlordName = string.Empty;
            LandlordInitials = string.Empty;
            LandlordEmail = string.Empty;
            LandlordPhoneNumber = string.Empty;
            FormattedLandlordPhone = string.Empty;
            IsLandlordLocked = false;
            IsLandlordVerified = false;
        }

        if (detail.TargetUser is not null)
        {
            TargetUserName = detail.TargetUser.FullName;
            TargetUserInitials = AdminFormatting.GetInitials(detail.TargetUser.FullName);
            TargetUserEmail = detail.TargetUser.Email;
            TargetUserPhoneNumber = detail.TargetUser.PhoneNumber ?? string.Empty;
            FormattedTargetUserPhone = AdminFormatting.FormatPhoneNumber(detail.TargetUser.PhoneNumber);
            IsTargetUserLocked = detail.TargetUser.IsLocked;
            IsTargetUserLockedByAdmin = detail.TargetUser.IsLockedByAdmin;
            IsTargetUserVerified = detail.TargetUser.IsVerified;
            TargetUserLockReason = detail.TargetUser.AdminLockReason ?? string.Empty;
        }
        else
        {
            TargetUserName = string.Empty;
            TargetUserInitials = string.Empty;
            TargetUserEmail = string.Empty;
            TargetUserPhoneNumber = string.Empty;
            FormattedTargetUserPhone = string.Empty;
            IsTargetUserLocked = false;
            IsTargetUserLockedByAdmin = false;
            IsTargetUserVerified = false;
            TargetUserLockReason = string.Empty;
        }

        ReporterName = detail.Reporter.FullName;
        ReporterEmail = detail.Reporter.Email;
        ReportNote = detail.Note ?? string.Empty;

        ChatMessages.Clear();
        if (detail.ChatSnippet is not null)
        {
            HasChatSnippet = true;
            HasChatRoomLink = !string.IsNullOrWhiteSpace(detail.ChatSnippet.RoomId);
            var reportedUserId = detail.TargetUser?.UserId ?? detail.Listing?.LandlordId;
            foreach (var msg in detail.ChatSnippet.Messages)
            {
                var isFromReported = !string.IsNullOrWhiteSpace(reportedUserId)
                    && string.Equals(msg.SenderId, reportedUserId, StringComparison.Ordinal);
                ChatMessages.Add(new AdminReportChatMessageItemModel(msg, isFromReported));
            }
        }
        else
        {
            HasChatSnippet = false;
            HasChatRoomLink = false;
        }

        HasChatMessages = ChatMessages.Count > 0;

        ResolvedNote = detail.ResolutionNote ?? string.Empty;

        if (resetForm
            || detail.Status != ReportStatus.Open
            || !string.Equals(previousId, detail.Id, StringComparison.Ordinal)
            || previousTargetType != detail.TargetType)
        {
            SelectedResolution = null;
            SelectedEnforcementAction = null;
            ResolutionNote = string.Empty;
            ClearActionError();
            ClearNoteError();
        }

        RebuildEnforcementOptions(detail.TargetType);
        ApplyLocalizedPresentation(detail);
    }

    private void ApplyLocalizedPresentation(ReportDetailDto detail)
    {
        var culture = CultureInfo.CurrentCulture;

        TargetTypeLabel = AdminFormatting.GetReportTargetTypeLabel(detail.TargetType);
        StatusLabel = AdminFormatting.GetReportStatusLabel(detail.Status);

        OpenReportsText = detail.OpenReportsCount == 1
            ? AppResources.GetString("AdminReport_Metric_OpenReports_One")
            : string.Format(culture, AppResources.GetString("AdminReport_Metric_OpenReports_Many"), detail.OpenReportsCount);

        ViolationHistoryText = detail.ViolationHistoryCount switch
        {
            <= 0 => AppResources.GetString("AdminReport_Metric_Violations_Zero"),
            1 => AppResources.GetString("AdminReport_Metric_Violations_One"),
            _ => string.Format(culture, AppResources.GetString("AdminReport_Metric_Violations_Many"), detail.ViolationHistoryCount)
        };

        if (detail.Listing is not null)
        {
            var priceText = CultureFormatting.FormatMonthlyPrice(detail.Listing.MonthlyRentVnd, culture);
            var listingStatusText = GetListingStatusLabel(detail.Listing.Status);
            ListingMetaLine = $"{priceText} · {listingStatusText}";
            LandlordStatusLabel = AdminFormatting.GetUserStatusLabel(
                detail.Listing.LandlordIsLocked,
                UserRole.Landlord,
                verificationStatus: null,
                isVerified: detail.Listing.LandlordIsVerified);
        }
        else
        {
            ListingMetaLine = string.Empty;
            LandlordStatusLabel = string.Empty;
        }

        if (detail.TargetUser is not null)
        {
            TargetUserRoleLabel = AdminFormatting.GetRoleLabel(detail.TargetUser.Role);
            TargetUserStatusLabel = AdminFormatting.GetUserStatusLabel(
                detail.TargetUser.IsLocked,
                detail.TargetUser.Role,
                verificationStatus: null,
                isVerified: detail.TargetUser.IsVerified);
            TargetUserCreatedAtText = string.Format(
                culture,
                AppResources.GetString("AdminReport_MemberSinceFormat"),
                AdminFormatting.FormatDate(detail.TargetUser.CreatedAtUtc));
        }
        else
        {
            TargetUserRoleLabel = string.Empty;
            TargetUserStatusLabel = string.Empty;
            TargetUserCreatedAtText = string.Empty;
        }

        ReasonLabel = AdminFormatting.GetReportReasonLabel(detail.Reason);
        ReportCreatedAtText = AdminFormatting.FormatDateTime(detail.CreatedAtUtc);
        ReportRelativeTimeText = FormatRelativeTime(detail.CreatedAtUtc, _utcNow());
        ReporterRoleLabel = AdminFormatting.GetRoleLabel(detail.Reporter.Role);

        ChatRoomContextText = detail.ChatSnippet is not null && !string.IsNullOrWhiteSpace(detail.ChatSnippet.RoomTitle)
            ? string.Format(culture, AppResources.GetString("AdminReport_Chat_RoomContextFormat"), detail.ChatSnippet.RoomTitle)
            : string.Empty;

        ResolvedActionLabel = detail.EnforcementAction.HasValue
            ? AdminFormatting.GetEnforcementActionLabel(detail.EnforcementAction.Value)
            : string.Empty;

        if (detail.Status != ReportStatus.Open)
        {
            var resolvedAtText = detail.ResolvedAtUtc.HasValue
                ? AdminFormatting.FormatDateTime(detail.ResolvedAtUtc.Value)
                : string.Empty;
            var hasResolvedBy = !string.IsNullOrWhiteSpace(detail.ResolvedByUserName);
            var hasResolvedAt = !string.IsNullOrEmpty(resolvedAtText);

            ResolvedByText = (hasResolvedBy, hasResolvedAt) switch
            {
                (true, true) => string.Format(culture, AppResources.GetString("AdminReport_ResolvedByFormat"), detail.ResolvedByUserName, resolvedAtText),
                (true, false) => detail.ResolvedByUserName!,
                (false, true) => string.Format(culture, AppResources.GetString("AdminReport_ResolvedOnFormat"), resolvedAtText),
                (false, false) => string.Empty
            };
        }
        else
        {
            ResolvedByText = string.Empty;
        }

        OnPropertyChanged(nameof(HeaderTitle));
        OnPropertyChanged(nameof(ReportNoteDisplayText));
        OnPropertyChanged(nameof(IdempotentHintText));
        OnPropertyChanged(nameof(HasIdempotentHint));
    }

    private void RebuildEnforcementOptions(ReportTargetType targetType)
    {
        EnforcementOptions.Clear();
        ReportEnforcementAction[] actions = targetType == ReportTargetType.Listing
            ? [ReportEnforcementAction.WarnUser, ReportEnforcementAction.SuspendListing]
            : [ReportEnforcementAction.WarnUser, ReportEnforcementAction.LockUser];

        foreach (var action in actions)
        {
            EnforcementOptions.Add(new AdminReportEnforcementOption(targetType, action, SelectedEnforcementAction == action));
        }
    }

    private void SyncEnforcementOptionSelection()
    {
        foreach (var option in EnforcementOptions)
        {
            option.IsSelected = SelectedResolution == ReportResolution.ActionTaken
                && SelectedEnforcementAction == option.Action;
        }
    }

    private void RevalidateNoteLengthIfNeeded()
    {
        var trimmed = (ResolutionNote ?? string.Empty).Trim();

        if (trimmed.Length > MaxNoteLength)
        {
            SetNoteError("AdminReport_Note_TooLongError");
            return;
        }

        // BR-LST-04 / BR-RPT-04: provide live feedback when SuspendListing reason is between 1 and 4 characters.
        if (SelectedResolution == ReportResolution.ActionTaken
            && SelectedEnforcementAction == ReportEnforcementAction.SuspendListing
            && trimmed.Length is > 0 and < MinSuspendReasonLength)
        {
            SetNoteError("AdminReport_Note_MinSuspendError");
            return;
        }

        if (_noteErrorKey == "AdminReport_Note_TooLongError")
        {
            ClearNoteError();
        }
        else if (_noteErrorKey == "AdminReport_Note_RequiredError"
            && (SelectedResolution == ReportResolution.Dismissed || trimmed.Length > 0))
        {
            ClearNoteError();
        }
        else if (_noteErrorKey == "AdminReport_Note_MinSuspendError"
            && (SelectedResolution != ReportResolution.ActionTaken
                || SelectedEnforcementAction != ReportEnforcementAction.SuspendListing
                || trimmed.Length == 0
                || trimmed.Length >= MinSuspendReasonLength))
        {
            ClearNoteError();
        }
    }

    private void NotifyStickyAndSubmitState()
    {
        OnPropertyChanged(nameof(ShowStickyResolveBar));
        OnPropertyChanged(nameof(CanSubmit));
        OnPropertyChanged(nameof(IsDestructiveSubmitEnabled));
    }

    private static bool IsEnforcementActionAllowedForTarget(ReportTargetType targetType, ReportEnforcementAction action) =>
        targetType switch
        {
            ReportTargetType.Listing => action is ReportEnforcementAction.SuspendListing or ReportEnforcementAction.WarnUser,
            ReportTargetType.User => action is ReportEnforcementAction.WarnUser or ReportEnforcementAction.LockUser,
            _ => false
        };

    private static string GetSuccessToastMessage(ReportResolution resolution, ReportEnforcementAction? action)
    {
        if (resolution == ReportResolution.Dismissed)
        {
            return AppResources.GetString("AdminReport_Toast_Dismissed");
        }

        return action switch
        {
            ReportEnforcementAction.SuspendListing => AppResources.GetString("AdminReport_Toast_Suspended"),
            ReportEnforcementAction.LockUser => AppResources.GetString("AdminReport_Toast_Locked"),
            ReportEnforcementAction.WarnUser => AppResources.GetString("AdminReport_Toast_Warned"),
            _ => AppResources.GetString("AdminReport_Success_Toast")
        };
    }

    private void OnSessionChanged(bool sessionEnded)
    {
        if (sessionEnded || !string.Equals(_appSession?.CurrentRole, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            ClearSensitiveData();
        }
    }

    private void ClearSensitiveData()
    {
        _detail = null;
        _errorResourceKey = null;
        IsOffline = false;
        RoomId = string.Empty;
        ReportId = string.Empty;
        TargetType = ReportTargetType.Listing;
        Status = ReportStatus.Open;
        IsHighPriority = false;
        OpenReportsCount = 0;
        ViolationHistoryCount = 0;
        OpenReportsText = string.Empty;
        ViolationHistoryText = string.Empty;
        ListingTitle = string.Empty;
        ListingMetaLine = string.Empty;
        ListingAddress = string.Empty;
        ListingThumbnailUrl = null;
        IsListingSuspended = false;
        LandlordName = string.Empty;
        LandlordInitials = string.Empty;
        LandlordEmail = string.Empty;
        LandlordPhoneNumber = string.Empty;
        FormattedLandlordPhone = string.Empty;
        LandlordStatusLabel = string.Empty;
        IsLandlordLocked = false;
        IsLandlordVerified = false;
        TargetUserName = string.Empty;
        TargetUserInitials = string.Empty;
        TargetUserEmail = string.Empty;
        TargetUserPhoneNumber = string.Empty;
        FormattedTargetUserPhone = string.Empty;
        TargetUserRoleLabel = string.Empty;
        TargetUserStatusLabel = string.Empty;
        IsTargetUserLocked = false;
        IsTargetUserLockedByAdmin = false;
        IsTargetUserVerified = false;
        TargetUserLockReason = string.Empty;
        TargetUserCreatedAtText = string.Empty;
        ReasonLabel = string.Empty;
        ReportCreatedAtText = string.Empty;
        ReportRelativeTimeText = string.Empty;
        ReporterName = string.Empty;
        ReporterEmail = string.Empty;
        ReporterRoleLabel = string.Empty;
        ReportNote = string.Empty;
        HasChatSnippet = false;
        HasChatRoomLink = false;
        ChatRoomContextText = string.Empty;
        ChatMessages.Clear();
        HasChatMessages = false;
        EnforcementOptions.Clear();
        ResolvedActionLabel = string.Empty;
        ResolvedByText = string.Empty;
        ResolvedNote = string.Empty;
        SelectedResolution = null;
        SelectedEnforcementAction = null;
        ResolutionNote = string.Empty;
        ClearSubmitErrors();
        HasContent = false;
        State = ViewState.Empty;
    }

    private void SetActionError(string key)
    {
        _actionErrorKey = key;
        ActionErrorMessage = AppResources.GetString(key);
    }

    private void ClearActionError()
    {
        _actionErrorKey = null;
        ActionErrorMessage = string.Empty;
    }

    private void SetNoteError(string key)
    {
        _noteErrorKey = key;
        NoteErrorMessage = AppResources.GetString(key);
    }

    private void ClearNoteError()
    {
        _noteErrorKey = null;
        NoteErrorMessage = string.Empty;
    }

    private void ClearSubmitErrors()
    {
        ClearActionError();
        ClearNoteError();
        _submitErrorResourceKey = null;
        _lastSubmitException = null;
        SubmitErrorMessage = string.Empty;
    }

    internal static string GetReasonLabel(ReportReason reason) => AdminFormatting.GetReportReasonLabel(reason);

    internal static string GetListingStatusLabel(ListingStatus status) => status switch
    {
        ListingStatus.Available => AppResources.GetString("AdminReport_ListingStatus_Available"),
        ListingStatus.PendingReview => AppResources.GetString("AdminReport_ListingStatus_PendingReview"),
        ListingStatus.Rented => AppResources.GetString("AdminReport_ListingStatus_Rented"),
        ListingStatus.Rejected => AppResources.GetString("AdminReport_ListingStatus_Rejected"),
        ListingStatus.Suspended => AppResources.GetString("AdminReport_ListingStatus_Suspended"),
        ListingStatus.Unpublished => AppResources.GetString("AdminReport_ListingStatus_Unpublished"),
        _ => status.ToString()
    };

    internal static string FormatRelativeTime(DateTime createdAtUtc, DateTime utcNow)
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
}
