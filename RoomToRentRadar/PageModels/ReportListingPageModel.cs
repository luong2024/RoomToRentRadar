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
/// Presentation PageModel for SCR-ROOM-04 (Report Listing &amp; Confirmation — US12 / T12.2, UC-15, BR-RPT-01..03, BR-AUTH-07, US15).
/// </summary>
#if !UNIT_TESTS
[QueryProperty(nameof(RoomId), "roomId")]
#endif
public sealed partial class ReportListingPageModel : ObservableObject, IDisposable
{
    public const int MaxNoteLength = 500;

    private static readonly ReportReason[] OrderedReasons =
    [
        ReportReason.Scam,
        ReportReason.IncorrectInformation,
        ReportReason.AlreadyRented,
        ReportReason.Duplicate,
        ReportReason.InappropriateContent,
        ReportReason.Other
    ];

    private readonly IReportGateway _reportGateway;
    private readonly ISessionStore _sessionStore;
    private readonly INavigationService _navigation;
    private readonly PropertyChangedEventHandler _cultureChangedHandler;

    private string? _noteErrorKey;
    private Exception? _lastSubmitException;
    private bool _cultureSubscribed;
    private bool _disposed;

    [ObservableProperty]
    public partial string RoomId { get; set; } = string.Empty;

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

    public bool IsFormVisible => !IsGuest && !IsInvalidRoom && !IsSubmitted;
    public bool IsNotSubmitting => !IsSubmitting;
    public bool CanSubmit => IsFormVisible && SelectedReason.HasValue && !IsSubmitting;
    public bool IsOtherSelected => SelectedReason == ReportReason.Other;
    public bool HasNoteError => !string.IsNullOrWhiteSpace(NoteErrorMessage);
    public bool HasSubmitError => !string.IsNullOrWhiteSpace(SubmitErrorMessage);
    public int NoteLength => (Note ?? string.Empty).Length;
    public bool IsNoteOverLimit => (Note ?? string.Empty).Trim().Length > MaxNoteLength;
    public string NoteLengthText => $"{NoteLength} / {MaxNoteLength}";
    public string NoteLabelText => AppResources.GetString(IsOtherSelected ? "Report_NoteRequired" : "Report_NoteOptional");
    public string NotePlaceholderText => AppResources.GetString("Report_NotePlaceholder");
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
        INavigationService navigation)
    {
        _reportGateway = reportGateway ?? throw new ArgumentNullException(nameof(reportGateway));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));

        PopulateReasons();

        _cultureChangedHandler = (_, _) => OnCultureChanged();
        ResumeCultureUpdates();
    }

    partial void OnRoomIdChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && IsInvalidRoom)
        {
            IsInvalidRoom = false;
        }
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
        if (string.IsNullOrWhiteSpace(RoomId))
        {
            IsInvalidRoom = true;
            IsGuest = false;
            return;
        }

        IsInvalidRoom = false;

        if (IsSubmitted)
        {
            return;
        }

        // BR-AUTH-07 / UC-15 A1: reporting requires a signed-in user.
        var hasValidToken = await _sessionStore.HasValidTokenAsync();
        IsGuest = !hasValidToken;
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
            var created = await _reportGateway.ReportRoomAsync(
                RoomId.Trim(),
                new CreateReportRequest(reason, trimmedNote));

            CreatedReport = created;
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
            // UC-15 E1 (ALREADY_REPORTED), E3 (RATE_LIMITED), 404 (ROOM_NOT_FOUND), network error, fallback.
            _lastSubmitException = ex;
            SubmitErrorMessage = ErrorMessageMapper.Map(ex, AppResources.Culture);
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

        var returnRoute = string.IsNullOrWhiteSpace(RoomId)
            ? "//" + AppRoutes.Explore
            : $"//{AppRoutes.Explore}/{AppRoutes.RoomReport}?roomId={Uri.EscapeDataString(RoomId.Trim())}";

        // Pop this guest ReportListingPage off the current tab stack before navigating to //login so
        // CompleteSignInAsync pushes a fresh authenticated page on Android Shell instead of reusing
        // the stale guest Fragment (which kept IsGuest=true and dropped top status-bar insets).
        await _navigation.GoBackAsync();

        if (await _navigation.RequireSignInAsync(returnRoute))
        {
            await InitializeAsync();
        }
    }

    [RelayCommand]
    public Task CreateAccountAsync() => _navigation.GoToAsync(AppRoutes.RoleSelection);

    [RelayCommand]
    public Task CloseAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    public Task DoneAsync() => _navigation.GoBackAsync();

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
        Reasons.Clear();
        for (var i = 0; i < OrderedReasons.Length; i++)
        {
            var reason = OrderedReasons[i];
            var showDivider = i < OrderedReasons.Length - 1;
            Reasons.Add(new ReportReasonOption(reason, GetReasonLabel(reason), showDivider));
        }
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

        OnPropertyChanged(nameof(NoteLabelText));
        OnPropertyChanged(nameof(NotePlaceholderText));
        OnPropertyChanged(nameof(SubmitButtonText));
        OnPropertyChanged(nameof(SubmittedReasonText));

        if (_noteErrorKey is not null)
        {
            NoteErrorMessage = AppResources.GetString(_noteErrorKey);
        }

        if (_lastSubmitException is not null)
        {
            SubmitErrorMessage = ErrorMessageMapper.Map(_lastSubmitException, AppResources.Culture);
        }
    }

    private static string GetReasonLabel(ReportReason reason) => reason switch
    {
        ReportReason.Scam => AppResources.GetString("ReportReason_Scam"),
        ReportReason.IncorrectInformation => AppResources.GetString("ReportReason_IncorrectInformation"),
        ReportReason.AlreadyRented => AppResources.GetString("ReportReason_AlreadyRented"),
        ReportReason.Duplicate => AppResources.GetString("ReportReason_Duplicate"),
        ReportReason.InappropriateContent => AppResources.GetString("ReportReason_InappropriateContent"),
        ReportReason.Other => AppResources.GetString("ReportReason_Other"),
        _ => reason.ToString()
    };
}
