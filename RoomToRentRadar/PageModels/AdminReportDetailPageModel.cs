using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// Display item for an individual open report card in SCR-ADM-03 (US12 / T12.3).
/// </summary>
public sealed partial class AdminReportItemModel : ObservableObject
{
    public string Id { get; }
    public ReportReason Reason { get; }
    public string ReporterName { get; }
    public string? Note { get; }
    public DateTime CreatedAtUtc { get; }
    public bool IsHighPriority { get; }
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);

    [ObservableProperty]
    public partial string ReasonLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RelativeTimeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReporterDisplayText { get; set; } = string.Empty;

    public AdminReportItemModel(ReportDto dto, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(dto);

        Id = dto.Id;
        Reason = dto.Reason;
        ReporterName = dto.ReporterName;
        Note = dto.Note;
        CreatedAtUtc = dto.CreatedAtUtc;
        IsHighPriority = dto.IsHighPriority;

        RefreshLocalizedText(utcNow);
    }

    public void RefreshLocalizedText(DateTime utcNow)
    {
        ReasonLabel = AdminReportDetailPageModel.GetReasonLabel(Reason);
        RelativeTimeText = AdminReportDetailPageModel.FormatRelativeTime(CreatedAtUtc, utcNow);
        ReporterDisplayText = string.Format(
            CultureInfo.CurrentCulture,
            AppResources.GetString("AdminReport_ByReporterFormat"),
            ReporterName);
    }
}

/// <summary>
/// Presentation PageModel for SCR-ADM-03 (Admin Report Resolution — US12 / T12.3, UC-42, BR-RPT-04..05, US15).
/// </summary>
#if !UNIT_TESTS
[QueryProperty(nameof(RoomId), "roomId")]
[QueryProperty(nameof(ReportId), "reportId")]
#endif
public sealed partial class AdminReportDetailPageModel : BasePageModel
{
    public const int MaxNoteLength = 500;
    public const int MaxReportPages = 10;
    private const int ReportPageSize = 50;

    private readonly IAdminGateway _adminGateway;
    private readonly ISessionStore _sessionStore;
    private readonly INavigationService _navigation;
    private readonly IDeviceActions? _deviceActions;
    private readonly Func<DateTime> _utcNow;

    private readonly List<ReportDto> _loadedReports = [];
    private ModerationRoomDto? _moderationRoom;
    private string? _noteErrorKey;
    private string? _errorResourceKey;
    private Exception? _lastSubmitException;

    [ObservableProperty]
    public partial string RoomId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReportId { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderTitle))]
    public partial bool IsHighPriority { get; set; }

    [ObservableProperty]
    public partial bool IsOffline { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListingSummaryAccessibilityText))]
    public partial string RoomTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RoomMetaLine { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OpenReportsSummary { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThumbnail))]
    public partial string? ThumbnailUrl { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDismissSelected))]
    [NotifyPropertyChangedFor(nameof(IsTakeActionSelected))]
    [NotifyPropertyChangedFor(nameof(DismissAccessibilityText))]
    [NotifyPropertyChangedFor(nameof(TakeActionAccessibilityText))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    public partial ReportResolution? SelectedResolution { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SuspendListingAccessibilityText))]
    public partial bool SuspendListing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoteLength))]
    [NotifyPropertyChangedFor(nameof(IsNoteOverLimit))]
    [NotifyPropertyChangedFor(nameof(NoteLengthText))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    public partial string ResolutionNote { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoteError))]
    public partial string NoteErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSubmitError))]
    public partial string SubmitErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotSubmitting))]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(ResolveButtonText))]
    public partial bool IsSubmitting { get; set; }

    public ObservableCollection<AdminReportItemModel> Reports { get; } = [];

    public bool HasThumbnail => !string.IsNullOrWhiteSpace(ThumbnailUrl);
    public bool IsDismissSelected => SelectedResolution == ReportResolution.Dismissed;
    public bool IsTakeActionSelected => SelectedResolution == ReportResolution.ActionTaken;
    public bool IsNotSubmitting => !IsSubmitting;
    public int NoteLength => (ResolutionNote ?? string.Empty).Length;
    public bool IsNoteOverLimit => (ResolutionNote ?? string.Empty).Trim().Length > MaxNoteLength;
    public string NoteLengthText => $"{NoteLength} / {MaxNoteLength}";
    public bool HasNoteError => !string.IsNullOrWhiteSpace(NoteErrorMessage);
    public bool HasSubmitError => !string.IsNullOrWhiteSpace(SubmitErrorMessage);

    public bool CanSubmit =>
        State == ViewState.Content &&
        HasContent &&
        SelectedResolution.HasValue &&
        !string.IsNullOrWhiteSpace(ResolutionNote) &&
        !IsNoteOverLimit &&
        !IsSubmitting;

    public string HeaderTitle => AppResources.GetString(
        IsHighPriority ? "AdminReport_Title_HighPriority" : "AdminReport_Title");

    public string NotePlaceholderText => AppResources.GetString("AdminReport_Note_Placeholder");

    public string ResolveButtonText => IsSubmitting
        ? string.Empty
        : AppResources.GetString("AdminReport_ResolveButton");

    public string ListingSummaryAccessibilityText => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("AdminReport_OpenListing_Description"),
        RoomTitle);

    public string DismissAccessibilityText => IsDismissSelected
        ? $"{AppResources.GetString("AdminReport_Option_Dismiss")}, {AppResources.GetString("Campus_Row_Selected")}"
        : AppResources.GetString("AdminReport_Option_Dismiss");

    public string TakeActionAccessibilityText => IsTakeActionSelected
        ? $"{AppResources.GetString("AdminReport_Option_TakeAction")}, {AppResources.GetString("Campus_Row_Selected")}"
        : AppResources.GetString("AdminReport_Option_TakeAction");

    public string SuspendListingAccessibilityText =>
        $"{AppResources.GetString("AdminReport_SuspendListing")}, {AppResources.GetString(SuspendListing ? "AdminReport_Checkbox_Checked" : "AdminReport_Checkbox_Unchecked")}";

    public AdminReportDetailPageModel(
        IAdminGateway adminGateway,
        ISessionStore sessionStore,
        INavigationService navigation,
        Func<DateTime>? utcNow = null,
        IDeviceActions? deviceActions = null)
    {
        ArgumentNullException.ThrowIfNull(adminGateway);
        ArgumentNullException.ThrowIfNull(sessionStore);
        ArgumentNullException.ThrowIfNull(navigation);

        _adminGateway = adminGateway;
        _sessionStore = sessionStore;
        _navigation = navigation;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _deviceActions = deviceActions;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await RunAsync(() => LoadCoreAsync(ct));
        if (_errorResourceKey is not null)
        {
            ErrorMessage = AppResources.GetString(_errorResourceKey);
        }

        OnPropertyChanged(nameof(CanSubmit));
    }

    public new IAsyncRelayCommand RetryCommand => RetryLoadCommand;

    [RelayCommand]
    private Task RetryLoadAsync(CancellationToken ct = default) => InitializeAsync(ct);

    [RelayCommand]
    private void SelectDismiss()
    {
        SelectedResolution = ReportResolution.Dismissed;
        // BR-RPT-04 / ResolveReportRequest: suspendListing is only valid with ActionTaken.
        SuspendListing = false;
        ClearSubmitErrors();
    }

    [RelayCommand]
    private void SelectTakeAction()
    {
        SelectedResolution = ReportResolution.ActionTaken;
        ClearSubmitErrors();
    }

    [RelayCommand]
    private void ToggleSuspendListing()
    {
        if (!IsTakeActionSelected)
        {
            return;
        }

        SuspendListing = !SuspendListing;
    }

    [RelayCommand]
    private async Task ResolveReportAsync(CancellationToken ct = default)
    {
        if (IsSubmitting || !SelectedResolution.HasValue)
        {
            return;
        }

        ClearSubmitErrors();

        var trimmedNote = (ResolutionNote ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedNote))
        {
            SetNoteError("AdminReport_Note_RequiredError");
            return;
        }

        if (trimmedNote.Length > MaxNoteLength)
        {
            SetNoteError("AdminReport_Note_TooLongError");
            return;
        }

        var targetReportId = ResolveTargetReportId();
        if (string.IsNullOrWhiteSpace(targetReportId))
        {
            SubmitErrorMessage = AppResources.GetString("AdminReport_InvalidParams");
            return;
        }

        IsSubmitting = true;
        IsOffline = false;

        try
        {
            ReportEnforcementAction? action = SelectedResolution == ReportResolution.ActionTaken
                ? (SuspendListing ? ReportEnforcementAction.SuspendListing : ReportEnforcementAction.WarnUser)
                : null;
            var expectedVersion = _loadedReports
                .FirstOrDefault(r => string.Equals(r.Id, targetReportId, StringComparison.Ordinal))
                ?.Version ?? 1;
            var request = new ResolveReportRequest(SelectedResolution.Value, action, trimmedNote);
            await _adminGateway.ResolveReportAsync(targetReportId, request, expectedVersion, ct);
            if (_deviceActions is not null)
            {
                await _deviceActions.DisplayToastAsync(AppResources.GetString("AdminReport_Success_Toast"));
            }

            await _navigation.GoBackAsync();
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation on back navigation.
        }
        catch (ApiException ex)
        {
            _lastSubmitException = ex;
            SubmitErrorMessage = ErrorMessageMapper.Map(ex, AppResources.Culture);
        }
        catch (Exception ex)
        {
            _lastSubmitException = ex;
            SubmitErrorMessage = ErrorMessageMapper.Map(ex, AppResources.Culture);
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    private Task BackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private Task OpenListingDetailAsync()
    {
        if (string.IsNullOrWhiteSpace(RoomId))
        {
            return Task.CompletedTask;
        }

        return _navigation.GoToAsync(
            AppRoutes.RoomDetail,
            new Dictionary<string, object> { ["roomId"] = RoomId });
    }

    partial void OnResolutionNoteChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (_noteErrorKey == "AdminReport_Note_TooLongError")
            {
                ClearNoteError();
            }

            return;
        }

        if (value.Trim().Length > MaxNoteLength)
        {
            SetNoteError("AdminReport_Note_TooLongError");
        }
        else
        {
            ClearNoteError();
        }
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();

        var now = _utcNow();
        foreach (var item in Reports)
        {
            item.RefreshLocalizedText(now);
        }

        ApplySummaryText();
        OnPropertyChanged(nameof(HeaderTitle));
        OnPropertyChanged(nameof(NotePlaceholderText));
        OnPropertyChanged(nameof(ResolveButtonText));
        OnPropertyChanged(nameof(ListingSummaryAccessibilityText));
        OnPropertyChanged(nameof(DismissAccessibilityText));
        OnPropertyChanged(nameof(TakeActionAccessibilityText));
        OnPropertyChanged(nameof(SuspendListingAccessibilityText));

        if (_errorResourceKey is not null)
        {
            ErrorMessage = AppResources.GetString(_errorResourceKey);
        }

        if (_noteErrorKey is not null)
        {
            NoteErrorMessage = AppResources.GetString(_noteErrorKey);
        }

        if (_lastSubmitException is not null)
        {
            SubmitErrorMessage = ErrorMessageMapper.Map(_lastSubmitException, AppResources.Culture);
        }
    }

    private async Task<bool> LoadCoreAsync(CancellationToken ct)
    {
        _errorResourceKey = null;
        IsOffline = false;
        _loadedReports.Clear();
        Reports.Clear();
        _moderationRoom = null;

        if (string.IsNullOrWhiteSpace(RoomId) && string.IsNullOrWhiteSpace(ReportId))
        {
            _errorResourceKey = "AdminReport_InvalidParams";
            throw new InvalidOperationException("Missing roomId and reportId.");
        }

        if (!await _sessionStore.HasValidTokenAsync(ct))
        {
            _errorResourceKey = "AdminReport_SessionExpired";
            throw new UnauthorizedAccessException("Admin session is missing or expired.");
        }

        try
        {
            var allOpenReports = new List<ReportDto>();
            for (var pageNumber = 1; pageNumber <= MaxReportPages; pageNumber++)
            {
                var page = await _adminGateway.ListReportsAsync(
                    status: ReportStatus.Open,
                    pageNumber: pageNumber,
                    pageSize: ReportPageSize,
                    ct: ct);
                if (page.Items.Count > 0)
                {
                    allOpenReports.AddRange(page.Items);
                }

                if (!page.HasNextPage)
                {
                    break;
                }
            }

            var targetRoomId = RoomId;

            if (string.IsNullOrWhiteSpace(targetRoomId) && !string.IsNullOrWhiteSpace(ReportId))
            {
                targetRoomId = allOpenReports.FirstOrDefault(r => r.Id == ReportId)?.RoomId ?? string.Empty;
                RoomId = targetRoomId;
            }

            var matching = allOpenReports
                .Where(r => string.IsNullOrWhiteSpace(targetRoomId)
                    ? r.Id == ReportId
                    : string.Equals(r.RoomId, targetRoomId, StringComparison.Ordinal))
                .OrderByDescending(r => r.CreatedAtUtc)
                .ToList();

            if (matching.Count == 0)
            {
                IsHighPriority = false;
                RoomTitle = string.Empty;
                RoomMetaLine = string.Empty;
                OpenReportsSummary = string.Empty;
                ThumbnailUrl = null;
                return false;
            }

            _loadedReports.AddRange(matching);
            var now = _utcNow();
            foreach (var report in matching)
            {
                Reports.Add(new AdminReportItemModel(report, now));
            }

            IsHighPriority = matching.Any(r => r.IsHighPriority);

            if (!string.IsNullOrWhiteSpace(targetRoomId))
            {
                try
                {
                    _moderationRoom = await _adminGateway.GetModerationRoomAsync(targetRoomId, ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Graceful fallback to ReportDto metadata when GetModerationRoomAsync is unavailable.
                    _moderationRoom = null;
                }
            }

            ApplySummaryText();
            return true;
        }
        catch (ApiException ex) when (ex.IsNetworkError)
        {
            IsOffline = true;
            throw;
        }
    }

    private void ApplySummaryText()
    {
        if (_loadedReports.Count == 0)
        {
            return;
        }

        var first = _loadedReports[0];
        var culture = CultureInfo.CurrentCulture;

        RoomTitle = _moderationRoom?.Listing.Title ?? first.RoomTitle ?? first.TargetUserName ?? string.Empty;

        var metaParts = new List<string>(3);
        if (_moderationRoom is not null)
        {
            metaParts.Add(CultureFormatting.FormatMonthlyPrice(_moderationRoom.Listing.MonthlyRentVnd, culture));
        }

        var status = _moderationRoom?.Status ?? first.RoomStatus;
        if (status.HasValue)
        {
            metaParts.Add(GetListingStatusLabel(status.Value));
        }

        if (!string.IsNullOrWhiteSpace(_moderationRoom?.Landlord.FullName))
        {
            metaParts.Add(_moderationRoom.Landlord.FullName);
        }

        RoomMetaLine = string.Join(" · ", metaParts);

        ThumbnailUrl = _moderationRoom?.Photos
            .OrderBy(p => p.SortOrder)
            .Select(p => p.ThumbUrl)
            .FirstOrDefault(url => !string.IsNullOrWhiteSpace(url));

        var countText = _loadedReports.Count == 1
            ? AppResources.GetString("AdminReport_OpenCount_One")
            : string.Format(culture, AppResources.GetString("AdminReport_OpenCount_Many"), _loadedReports.Count);

        var topReasonGroup = _loadedReports
            .GroupBy(r => r.Reason)
            .OrderByDescending(g => g.Count())
            .First();

        var reasonSummary = string.Format(
            culture,
            AppResources.GetString("AdminReport_ReasonCountFormat"),
            topReasonGroup.Count(),
            GetReasonLabel(topReasonGroup.Key));

        OpenReportsSummary = string.Format(
            culture,
            AppResources.GetString("AdminReport_Summary_Format"),
            countText,
            reasonSummary);
    }

    private string ResolveTargetReportId() =>
        !string.IsNullOrWhiteSpace(ReportId)
            ? ReportId
            : Reports.FirstOrDefault()?.Id ?? string.Empty;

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
        ClearNoteError();
        _lastSubmitException = null;
        SubmitErrorMessage = string.Empty;
    }

    internal static string GetReasonLabel(ReportReason reason) => reason switch
    {
        ReportReason.Scam => AppResources.GetString("ReportReason_Scam"),
        ReportReason.IncorrectInformation => AppResources.GetString("ReportReason_IncorrectInformation"),
        ReportReason.AlreadyRented => AppResources.GetString("ReportReason_AlreadyRented"),
        ReportReason.Duplicate => AppResources.GetString("ReportReason_Duplicate"),
        ReportReason.InappropriateContent => AppResources.GetString("ReportReason_InappropriateContent"),
        ReportReason.Other => AppResources.GetString("ReportReason_Other"),
        _ => reason.ToString()
    };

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
