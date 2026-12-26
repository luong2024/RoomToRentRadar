using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Chat.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.PageModels;

/// <summary>Selectable reason row rendered in SCR-ROOM-04 (US12 / T12.2, BR-RPT-01).</summary>
public sealed partial class ReportReasonOption : ObservableObject
{
    public ReportReason Reason { get; }
    public bool ShowDivider { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial string Label { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial bool IsSelected { get; set; }

    public string AccessibilityText => IsSelected
        ? $"{Label}, {AppResources.GetString("Campus_Row_Selected")}"
        : Label;

    public ReportReasonOption(ReportReason reason, string label, bool showDivider)
    {
        Reason = reason;
        Label = label;
        ShowDivider = showDivider;
    }

    public void RefreshLocalizedText() => OnPropertyChanged(nameof(AccessibilityText));
}

/// <summary>
/// Presentation PageModel for SCR-ROOM-04 (Report Listing &amp; User — US12 / T12.2, UC-15; US18 / T18.2, UC-19; BR-RPT-01..03, BR-RPT-06, BR-AUTH-07, US15).
/// </summary>
#if !UNIT_TESTS
[QueryProperty(nameof(RoomId), "roomId")]
[QueryProperty(nameof(LandlordId), "landlordId")]
[QueryProperty(nameof(UserId), "userId")]
[QueryProperty(nameof(TargetName), "targetName")]
[QueryProperty(nameof(TargetRole), "targetRole")]
[QueryProperty(nameof(TargetTypeParam), "targetType")]
[QueryProperty(nameof(ConversationId), "conversationId")]
#endif
public sealed partial class ReportListingPageModel : ObservableObject, IDisposable
{
    public const int MaxNoteLength = 500;

    private static readonly ReportReason[] ListingOrderedReasons =
    [
        ReportReason.Scam,
        ReportReason.IncorrectInformation,
        ReportReason.AlreadyRented,
        ReportReason.Duplicate,
        ReportReason.InappropriateContent,
        ReportReason.Other
    ];

    private static readonly ReportReason[] UserOrderedReasons =
    [
        ReportReason.Scam,
        ReportReason.Harassment,
        ReportReason.Spam,
        ReportReason.FakeProfile,
        ReportReason.InappropriateContent,
        ReportReason.Other
    ];

    private readonly IReportGateway _reportGateway;
    private readonly ISessionStore _sessionStore;
    private readonly INavigationService _navigation;
    private readonly IReportDraftStore? _draftStore;
    private readonly PropertyChangedEventHandler _cultureChangedHandler;

    private ReportTargetType _populatedTargetType = ReportTargetType.Listing;
    private string? _draftAuthorUserId;
    private string? _noteErrorKey;
    private Exception? _lastSubmitException;
    private bool _cultureSubscribed;
    private bool _disposed;

    [ObservableProperty]
    public partial string RoomId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LandlordId { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetType))]
    [NotifyPropertyChangedFor(nameof(IsUserTarget))]
    [NotifyPropertyChangedFor(nameof(HasTargetSummary))]
    [NotifyPropertyChangedFor(nameof(HasChatContext))]
    [NotifyPropertyChangedFor(nameof(TargetCardAccessibilityText))]
    public partial string UserId { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargetSummary))]
    [NotifyPropertyChangedFor(nameof(TargetDisplayName))]
    [NotifyPropertyChangedFor(nameof(TargetInitials))]
    [NotifyPropertyChangedFor(nameof(TargetCardAccessibilityText))]
    public partial string TargetName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetRoleText))]
    [NotifyPropertyChangedFor(nameof(HasTargetRole))]
    [NotifyPropertyChangedFor(nameof(TargetCardAccessibilityText))]
    public partial string TargetRole { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetType))]
    [NotifyPropertyChangedFor(nameof(IsUserTarget))]
    [NotifyPropertyChangedFor(nameof(HasTargetSummary))]
    [NotifyPropertyChangedFor(nameof(HasChatContext))]
    [NotifyPropertyChangedFor(nameof(TargetCardAccessibilityText))]
    public partial string TargetTypeParam { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChatContext))]
    public partial string ConversationId { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormVisible))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    public partial bool IsSelfReport { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(IsOtherSelected))]
    [NotifyPropertyChangedFor(nameof(NoteLabelText))]
    [NotifyPropertyChangedFor(nameof(SubmittedReasonText))]
    public partial ReportReason? SelectedReason { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoteLength))]
    [NotifyPropertyChangedFor(nameof(IsNoteOverLimit))]
    [NotifyPropertyChangedFor(nameof(NoteLengthText))]
    public partial string Note { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormVisible))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    public partial bool IsGuest { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormVisible))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    public partial bool IsInvalidRoom { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotSubmitting))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(SubmitButtonText))]
    public partial bool IsSubmitting { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormVisible))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    public partial bool IsSubmitted { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoteError))]
    public partial string NoteErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSubmitError))]
    public partial string SubmitErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ReportCreatedDto? CreatedReport { get; set; }

    public ObservableCollection<ReportReasonOption> Reasons { get; } = [];

    public ReportTargetType TargetType =>
        !string.IsNullOrWhiteSpace(UserId)
        || string.Equals(TargetTypeParam?.Trim(), nameof(ReportTargetType.User), StringComparison.OrdinalIgnoreCase)
            ? ReportTargetType.User
            : ReportTargetType.Listing;

    public bool IsUserTarget => TargetType == ReportTargetType.User;
    public bool HasChatContext => IsUserTarget && !string.IsNullOrWhiteSpace(ConversationId);
    public string ChatContextNoticeText => AppResources.GetString("ReportUser_ChatContextNotice");
    public string TargetDisplayName => (TargetName ?? string.Empty).Trim();
    public bool HasTargetSummary => IsUserTarget && !string.IsNullOrWhiteSpace(TargetDisplayName);
    public string TargetInitials => ChatNaming.Initials(TargetDisplayName);

    public string TargetRoleText
    {
        get
        {
            var trimmed = TargetRole?.Trim();
            if (string.Equals(trimmed, nameof(UserRole.Landlord), StringComparison.OrdinalIgnoreCase))
            {
                return AppResources.GetString("Auth_Role_Landlord");
            }

            if (string.Equals(trimmed, nameof(UserRole.Student), StringComparison.OrdinalIgnoreCase))
            {
                return AppResources.GetString("Auth_Role_Student");
            }

            return string.Empty;
        }
    }

    public bool HasTargetRole => !string.IsNullOrWhiteSpace(TargetRoleText);

    public string TargetCardAccessibilityText
    {
        get
        {
            if (!HasTargetSummary)
            {
                return string.Empty;
            }

            return HasTargetRole
                ? string.Format(
                    CultureInfo.CurrentCulture,
                    AppResources.GetString("ReportUser_TargetCard_Accessibility"),
                    TargetDisplayName,
                    TargetRoleText)
                : string.Format(
                    CultureInfo.CurrentCulture,
                    AppResources.GetString("ReportUser_TargetCard_NameOnly_Accessibility"),
                    TargetDisplayName);
        }
    }

    public bool IsFormVisible => !IsGuest && !IsInvalidRoom && !IsSelfReport && !IsSubmitted;
    public bool IsNotSubmitting => !IsSubmitting;
    public bool CanSubmit => IsFormVisible && SelectedReason.HasValue && !IsSubmitting;
    public bool IsOtherSelected => SelectedReason == ReportReason.Other;
    public bool HasNoteError => !string.IsNullOrWhiteSpace(NoteErrorMessage);
    public bool HasSubmitError => !string.IsNullOrWhiteSpace(SubmitErrorMessage);
    public int NoteLength => (Note ?? string.Empty).Length;
    public bool IsNoteOverLimit => NoteLength > MaxNoteLength;
    public string NoteLengthText => $"{NoteLength} / {MaxNoteLength}";
    public string PageTitle => AppResources.GetString(IsUserTarget ? "ReportUser_Title" : "Report_Title");
    public string NoteLabelText => AppResources.GetString(IsOtherSelected ? "Report_NoteRequired" : "Report_NoteOptional");
    public string NotePlaceholderText => AppResources.GetString(IsUserTarget ? "ReportUser_NotePlaceholder" : "Report_NotePlaceholder");
    public string GuestTitleText => AppResources.GetString(IsUserTarget ? "ReportUser_Guest_Title" : "Report_Guest_Title");
    public string GuestMessageText => AppResources.GetString(IsUserTarget ? "ReportUser_Guest_Message" : "Report_Guest_Message");
    public string InvalidTargetTitle => AppResources.GetString(IsUserTarget ? "ReportUser_InvalidTarget_Title" : "Report_InvalidRoom_Title");
    public string InvalidTargetMessage => AppResources.GetString(IsUserTarget ? "ReportUser_InvalidTarget_Message" : "Report_InvalidRoom_Message");
    public string SelfReportTitleText => AppResources.GetString(IsUserTarget ? "ReportUser_SelfReport_Title" : "Report_OwnListing_Title");
    public string SelfReportMessageText => AppResources.GetString(IsUserTarget ? "ReportUser_SelfReport_Message" : "Report_OwnListing_Message");
    public string SubmitButtonText => IsSubmitting ? string.Empty : AppResources.GetString("Report_SendButton");

    public string SubmittedReasonText => SelectedReason.HasValue
        ? string.Format(
            CultureInfo.CurrentCulture,
            AppResources.GetString("Report_Confirmation_ReasonLabel"),
            GetReasonLabel(SelectedReason.Value))
        : string.Empty;

    public ReportListingPageModel(
        IReportGateway reportGateway,
        ISessionStore sessionStore,
        INavigationService navigation,
        IReportDraftStore? draftStore = null)
    {
        _reportGateway = reportGateway ?? throw new ArgumentNullException(nameof(reportGateway));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _draftStore = draftStore;

        PopulateReasons();

        _cultureChangedHandler = (_, _) => OnCultureChanged();
        ResumeCultureUpdates();
    }

    partial void OnRoomIdChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && !IsUserTarget && IsInvalidRoom)
        {
            IsInvalidRoom = false;
        }
    }

    partial void OnLandlordIdChanged(string value)
    {
        if (!IsUserTarget && IsSelfReport)
        {
            IsSelfReport = false;
        }
    }

    partial void OnUserIdChanged(string value)
    {
        SyncTargetModeState();
        if (!string.IsNullOrWhiteSpace(value) && IsInvalidRoom)
        {
            IsInvalidRoom = false;
        }

        if (IsSelfReport)
        {
            IsSelfReport = false;
        }
    }

    partial void OnTargetTypeParamChanged(string value)
    {
        SyncTargetModeState();
    }

    partial void OnNoteChanged(string value)
    {
        var safeValue = value ?? string.Empty;

        if (_lastSubmitException is not null)
        {
            _lastSubmitException = null;
            SubmitErrorMessage = string.Empty;
        }

        if (_noteErrorKey == "Report_NoteRequiredError" && !string.IsNullOrWhiteSpace(safeValue))
        {
            _noteErrorKey = null;
            NoteErrorMessage = string.Empty;
        }
        else if (_noteErrorKey == "Report_NoteTooLongError" && safeValue.Trim().Length <= MaxNoteLength)
        {
            _noteErrorKey = null;
            NoteErrorMessage = string.Empty;
        }
    }

    [RelayCommand]
    public async Task InitializeAsync()
    {
        SyncTargetModeState();

        var activeTargetId = IsUserTarget ? UserId : RoomId;
        if (string.IsNullOrWhiteSpace(activeTargetId))
        {
            IsInvalidRoom = true;
            IsGuest = false;
            IsSelfReport = false;
            return;
        }

        IsInvalidRoom = false;

        if (IsSubmitted)
        {
            return;
        }

        // BR-AUTH-07 / UC-15 A1 / UC-19: reporting requires a signed-in user.
        var hasValidToken = await _sessionStore.HasValidTokenAsync();
        IsGuest = !hasValidToken;
        if (!hasValidToken)
        {
            IsSelfReport = false;
            return;
        }

        // BR-RPT-02 / BR-RPT-06 / US12 / US18 AC2 / GUARDRAILS §1.5.6: capture signed-in author before any
        // session loss, purge draft on account switch, and block self/own-listing reports.
        var profile = await _sessionStore.GetCachedUserProfileAsync();
        var currentUserId = profile?.Id?.Trim();
        if (!string.IsNullOrWhiteSpace(_draftAuthorUserId)
            && !string.Equals(_draftAuthorUserId, currentUserId, StringComparison.Ordinal))
        {
            ResetDraftInputs();
            _draftStore?.ClearAll();
        }

        _draftAuthorUserId = string.IsNullOrWhiteSpace(currentUserId) ? null : currentUserId;

        IsSelfReport = IsReportingSelf(profile);
        if (IsSelfReport)
        {
            _draftStore?.ClearForOtherUser(currentUserId);
            ClearPendingDraft();
            return;
        }

        TryRestorePendingDraft(currentUserId, activeTargetId.Trim());
    }

    [RelayCommand]
    public void SelectReason(ReportReasonOption? option)
    {
        if (option is null || IsSubmitting || IsSubmitted)
        {
            return;
        }

        SelectedReason = option.Reason;
        foreach (var item in Reasons)
        {
            item.IsSelected = item.Reason == option.Reason;
        }

        _lastSubmitException = null;
        SubmitErrorMessage = string.Empty;

        if (option.Reason != ReportReason.Other && _noteErrorKey == "Report_NoteRequiredError")
        {
            _noteErrorKey = null;
            NoteErrorMessage = string.Empty;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task SubmitAsync()
    {
        if (!CanSubmit)
        {
            return;
        }

        if (!await _sessionStore.HasValidTokenAsync())
        {
            ClearErrors();
            IsGuest = true;
            return;
        }

        var profile = await _sessionStore.GetCachedUserProfileAsync();
        var currentUserId = profile?.Id?.Trim();
        if (!string.IsNullOrWhiteSpace(currentUserId))
        {
            _draftAuthorUserId = currentUserId;
        }

        if (IsReportingSelf(profile))
        {
            ClearErrors();
            ClearPendingDraft();
            IsSelfReport = true;
            return;
        }

        ClearErrors();

        var reason = SelectedReason!.Value;
        var trimmedNote = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim();

        // BR-RPT-01 / UC-15 E2: note is required when reason is Other.
        if (reason == ReportReason.Other && trimmedNote is null)
        {
            _noteErrorKey = "Report_NoteRequiredError";
            NoteErrorMessage = AppResources.GetString(_noteErrorKey);
            return;
        }

        // BR-RPT-01: note max 500 characters.
        if (trimmedNote is not null && trimmedNote.Length > MaxNoteLength)
        {
            _noteErrorKey = "Report_NoteTooLongError";
            NoteErrorMessage = AppResources.GetString(_noteErrorKey);
            return;
        }

        try
        {
            IsSubmitting = true;
            // US20 AC2, BR-RPT-06, BR-CHT-02: attach conversationId only for user reports opened from chat.
            var conversationId = IsUserTarget && !string.IsNullOrWhiteSpace(ConversationId)
                ? ConversationId.Trim()
                : null;
            var request = new CreateReportRequest(reason, trimmedNote, conversationId);
            var created = IsUserTarget
                ? await _reportGateway.ReportUserAsync(UserId.Trim(), request)
                : await _reportGateway.ReportRoomAsync(RoomId.Trim(), request);

            CreatedReport = created;
            ClearPendingDraft();
            IsSubmitted = true;
        }
        catch (ApiException apiEx) when (
            apiEx.StatusCode == HttpStatusCode.Unauthorized
            || apiEx.ErrorCode is ProblemCodes.Unauthorized or ProblemCodes.InvalidToken)
        {
            // Session expired mid-flow: prompt sign-in while keeping the user's selected reason and note intact.
            ClearErrors();
            IsGuest = true;
        }
        catch (Exception ex)
        {
            // UC-15 E1/E3 & UC-19 E1-E4 (ALREADY_REPORTED, RATE_LIMITED, NOT_FOUND, VALIDATION_FAILED, offline, fallback).
            _lastSubmitException = ex;
            SubmitErrorMessage = MapSubmitError(ex);
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    public async Task SignInAsync()
    {
        // If the session is already valid (e.g. restored or refreshed), switch straight to the form
        // instead of leaving the Sign in CTA unresponsive.
        if (await _sessionStore.HasValidTokenAsync())
        {
            await InitializeAsync();
            return;
        }

        string returnRoute;
        if (IsUserTarget)
        {
            if (string.IsNullOrWhiteSpace(UserId))
            {
                returnRoute = "//" + AppRoutes.Explore;
            }
            else
            {
                returnRoute = $"//{AppRoutes.Explore}/{AppRoutes.UserReport}?targetType=User&userId={Uri.EscapeDataString(UserId.Trim())}";
                if (!string.IsNullOrWhiteSpace(TargetName))
                {
                    returnRoute += $"&targetName={Uri.EscapeDataString(TargetName.Trim())}";
                }

                if (!string.IsNullOrWhiteSpace(TargetRole))
                {
                    returnRoute += $"&targetRole={Uri.EscapeDataString(TargetRole.Trim())}";
                }

                if (!string.IsNullOrWhiteSpace(ConversationId))
                {
                    returnRoute += $"&conversationId={Uri.EscapeDataString(ConversationId.Trim())}";
                }
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(RoomId))
            {
                returnRoute = "//" + AppRoutes.Explore;
            }
            else
            {
                returnRoute = $"//{AppRoutes.Explore}/{AppRoutes.RoomReport}?roomId={Uri.EscapeDataString(RoomId.Trim())}";
                if (!string.IsNullOrWhiteSpace(LandlordId))
                {
                    returnRoute += $"&landlordId={Uri.EscapeDataString(LandlordId.Trim())}";
                }
            }
        }

        SavePendingDraftIfPresent();

        // Pop this guest ReportListingPage off the current tab stack before navigating to //login so
        // CompleteSignInAsync pushes a fresh authenticated page on Android Shell instead of reusing
        // the stale guest Fragment (which kept IsGuest=true and dropped top status-bar insets).
        await _navigation.GoBackAsync();

        if (await _navigation.RequireSignInAsync(returnRoute))
        {
            await InitializeAsync();
            ClearPendingDraft();
        }
    }

    [RelayCommand]
    public Task CreateAccountAsync() => _navigation.GoToAsync(AppRoutes.RoleSelection);

    [RelayCommand]
    public Task CloseAsync()
    {
        ClearPendingDraft();
        return _navigation.GoBackAsync();
    }

    [RelayCommand]
    public Task DoneAsync()
    {
        ClearPendingDraft();
        return _navigation.GoBackAsync();
    }

    [RelayCommand]
    public Task ViewMyReportsAsync()
    {
        var reportId = CreatedReport?.Id;
        var route = string.IsNullOrWhiteSpace(reportId)
            ? AppRoutes.MyReports
            : $"{AppRoutes.MyReports}?reportId={Uri.EscapeDataString(reportId.Trim())}";

        return _navigation.GoToAsync(route);
    }

    /// <summary>Subscribes to live language changes while the page is visible and refreshes displayed strings.</summary>
    public void ResumeCultureUpdates()
    {
        if (_disposed)
        {
            return;
        }

        if (!_cultureSubscribed)
        {
            LocalizedStrings.Instance.PropertyChanged += _cultureChangedHandler;
            _cultureSubscribed = true;
            OnCultureChanged();
        }
    }

    /// <summary>Detaches from language change notifications while the page is hidden to avoid memory leaks.</summary>
    public void PauseCultureUpdates()
    {
        if (!_cultureSubscribed)
        {
            return;
        }

        LocalizedStrings.Instance.PropertyChanged -= _cultureChangedHandler;
        _cultureSubscribed = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        PauseCultureUpdates();
        _disposed = true;
    }

    private void PopulateReasons()
    {
        var orderedReasons = IsUserTarget ? UserOrderedReasons : ListingOrderedReasons;
        _populatedTargetType = TargetType;
        Reasons.Clear();
        for (var i = 0; i < orderedReasons.Length; i++)
        {
            var reason = orderedReasons[i];
            var showDivider = i < orderedReasons.Length - 1;
            Reasons.Add(new ReportReasonOption(reason, GetReasonLabel(reason), showDivider));
        }

        if (SelectedReason.HasValue && !orderedReasons.Contains(SelectedReason.Value))
        {
            SelectedReason = null;
        }
        else if (SelectedReason.HasValue)
        {
            foreach (var item in Reasons)
            {
                item.IsSelected = item.Reason == SelectedReason.Value;
            }
        }
    }

    private void SyncTargetModeState()
    {
        if (_populatedTargetType != TargetType)
        {
            PopulateReasons();
        }

        NotifyTargetContextTextChanged();
    }

    private bool IsReportingSelf(RoomToRentRadar.Ports.Contracts.Responses.Auth.UserProfileDto? profile)
    {
        var ownerOrSelfId = IsUserTarget ? UserId : LandlordId;
        if (string.IsNullOrWhiteSpace(ownerOrSelfId))
        {
            return false;
        }

        return profile is not null
            && string.Equals(profile.Id, ownerOrSelfId.Trim(), StringComparison.Ordinal);
    }

    private void SavePendingDraftIfPresent()
    {
        if (_draftStore is null || string.IsNullOrWhiteSpace(_draftAuthorUserId))
        {
            return;
        }

        var activeTargetId = IsUserTarget ? UserId : RoomId;
        if (string.IsNullOrWhiteSpace(activeTargetId))
        {
            return;
        }

        if (!SelectedReason.HasValue && string.IsNullOrWhiteSpace(Note))
        {
            return;
        }

        _draftStore.Save(new ReportDraft(
            _draftAuthorUserId,
            TargetType,
            activeTargetId.Trim(),
            SelectedReason,
            Note ?? string.Empty));
    }

    private void TryRestorePendingDraft(string? currentUserId, string activeTargetId)
    {
        if (_draftStore is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(currentUserId))
        {
            _draftStore.ClearAll();
            return;
        }

        if (SelectedReason.HasValue || !string.IsNullOrEmpty(Note))
        {
            _draftStore.ClearForOtherUser(currentUserId);
            return;
        }

        if (!_draftStore.TryConsume(currentUserId, TargetType, activeTargetId, out var draft) || draft is null)
        {
            return;
        }

        if (draft.SelectedReason.HasValue)
        {
            var match = Reasons.FirstOrDefault(r => r.Reason == draft.SelectedReason.Value);
            if (match is not null)
            {
                SelectReason(match);
            }
        }

        if (!string.IsNullOrEmpty(draft.Note))
        {
            Note = draft.Note;
        }
    }

    private void ResetDraftInputs()
    {
        SelectedReason = null;
        foreach (var item in Reasons)
        {
            item.IsSelected = false;
        }

        Note = string.Empty;
        ClearErrors();
    }

    private void ClearPendingDraft()
    {
        if (_draftStore is null)
        {
            return;
        }

        var activeTargetId = IsUserTarget ? UserId : RoomId;
        if (string.IsNullOrWhiteSpace(activeTargetId))
        {
            return;
        }

        _draftStore.Clear(TargetType, activeTargetId);
    }

    private string MapSubmitError(Exception ex)
    {
        if (IsUserTarget && ex is ApiException apiEx && !apiEx.IsNetworkError)
        {
            if (string.Equals(apiEx.ErrorCode, ProblemCodes.AlreadyReported, StringComparison.Ordinal))
            {
                return AppResources.GetString("ReportUser_Error_AlreadyReported");
            }

            if (string.Equals(apiEx.ErrorCode, ProblemCodes.NotFound, StringComparison.Ordinal))
            {
                return AppResources.GetString("ReportUser_Error_NotFound");
            }
        }

        return ErrorMessageMapper.Map(ex, AppResources.Culture);
    }

    private void NotifyTargetContextTextChanged()
    {
        OnPropertyChanged(nameof(PageTitle));
        OnPropertyChanged(nameof(NotePlaceholderText));
        OnPropertyChanged(nameof(GuestTitleText));
        OnPropertyChanged(nameof(GuestMessageText));
        OnPropertyChanged(nameof(InvalidTargetTitle));
        OnPropertyChanged(nameof(InvalidTargetMessage));
        OnPropertyChanged(nameof(TargetRoleText));
        OnPropertyChanged(nameof(HasTargetRole));
        OnPropertyChanged(nameof(TargetCardAccessibilityText));
        OnPropertyChanged(nameof(SelfReportTitleText));
        OnPropertyChanged(nameof(SelfReportMessageText));
        OnPropertyChanged(nameof(ChatContextNoticeText));
    }

    private void ClearErrors()
    {
        _noteErrorKey = null;
        NoteErrorMessage = string.Empty;
        _lastSubmitException = null;
        SubmitErrorMessage = string.Empty;
    }

    private void OnCultureChanged()
    {
        foreach (var item in Reasons)
        {
            item.Label = GetReasonLabel(item.Reason);
            item.RefreshLocalizedText();
        }

        NotifyTargetContextTextChanged();
        OnPropertyChanged(nameof(NoteLabelText));
        OnPropertyChanged(nameof(SubmitButtonText));
        OnPropertyChanged(nameof(SubmittedReasonText));

        if (_noteErrorKey is not null)
        {
            NoteErrorMessage = AppResources.GetString(_noteErrorKey);
        }

        if (_lastSubmitException is not null)
        {
            SubmitErrorMessage = MapSubmitError(_lastSubmitException);
        }
    }

    private static string GetReasonLabel(ReportReason reason) => reason switch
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
}
