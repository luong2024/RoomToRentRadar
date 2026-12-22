using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Models.Moderation;
using RoomToRentRadar.Services.Moderation;

namespace RoomToRentRadar.ViewModels.Moderation;

/// <summary>
/// Report review and reported-listing removal flows for <see cref="AdminModerationViewModel"/> (T14.4 / US14).
/// </summary>
public partial class AdminModerationViewModel
{
    private readonly object _reportLoadCtsLock = new();
    private CancellationTokenSource? _reportLoadCts;
    private bool _hasLoadedCurrentReportFilterPage1;
    private volatile bool _hasPendingPostReportDecisionReload;
    private volatile bool _isAwaitingReportFilterChangeLoad;
    private long _reportLoadVersion;
    private long _reportMutationVersion;

    public ObservableCollection<ModerationReportItem> Reports { get; } = [];

    public IReadOnlyList<ReportStatusFilterOption> ReportStatusOptions { get; private set; } = [];

    public IReadOnlyList<RemovalQuickReasonOption> QuickRemovalReasons { get; private set; } = [];

    public IReadOnlyList<ReportResolutionQuickNoteOption> QuickResolutionNotes { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReportsSectionActive))]
    [NotifyPropertyChangedFor(nameof(IsPendingListingsSectionActive))]
    [NotifyPropertyChangedFor(nameof(HeaderCountSummary))]
    public partial AdminModerationSection ActiveSection { get; set; } = AdminModerationSection.Reports;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReportCountSummary))]
    [NotifyPropertyChangedFor(nameof(HeaderCountSummary))]
    public partial int TotalReportCount { get; set; }

    [ObservableProperty]
    public partial ModerationReportStatus? SelectedReportStatus { get; set; } = ModerationReportStatus.Pending;

    [ObservableProperty]
    public partial int ReportCurrentPage { get; set; } = 1;

    [ObservableProperty]
    public partial bool ReportHasMorePages { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReportsEmpty))]
    public partial bool HasCompletedInitialReportLoad { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReportsInitialLoading))]
    [NotifyPropertyChangedFor(nameof(IsReportsEmpty))]
    public partial bool IsLoadingReports { get; set; }

    [ObservableProperty]
    public partial bool IsRefreshingReports { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingMoreReports { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReportsEmpty))]
    public partial bool HasReportError { get; set; }

    [ObservableProperty]
    public partial string? ReportErrorMessage { get; set; }

    // Report Detail Sheet modal state
    [ObservableProperty]
    public partial bool IsReportDetailSheetOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanActOnSelectedDetailReport))]
    [NotifyPropertyChangedFor(nameof(CanMarkSelectedDetailReportInReview))]
    public partial ModerationReportItem? SelectedDetailReport { get; set; }

    // Admin Reported Room Inspection modal state (P2: works for hidden/removed/unpublished listings)
    [ObservableProperty]
    public partial bool IsReportedRoomSheetOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInspectedReportedRoom))]
    public partial bool IsLoadingReportedRoom { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInspectedReportedRoom))]
    [NotifyPropertyChangedFor(nameof(HasInspectedReportedRoomImages))]
    public partial AdminRoomDetailItem? InspectedReportedRoom { get; set; }

    [ObservableProperty]
    public partial string? SelectedReportedRoomPreviewImageUrl { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReportedRoomError))]
    public partial string? ReportedRoomErrorMessage { get; set; }

    public bool HasInspectedReportedRoom => !IsLoadingReportedRoom && InspectedReportedRoom is not null;

    public bool HasInspectedReportedRoomImages => InspectedReportedRoom?.HasImages ?? false;

    public bool HasReportedRoomError => !string.IsNullOrWhiteSpace(ReportedRoomErrorMessage);

    // Report Review (Resolve / Dismiss) modal state
    [ObservableProperty]
    public partial bool IsReviewReportDialogOpen { get; set; }

    [ObservableProperty]
    public partial ModerationReportItem? PendingReviewReport { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsResolvingReport))]
    [NotifyPropertyChangedFor(nameof(IsDismissingReport))]
    [NotifyPropertyChangedFor(nameof(ReviewDialogTitle))]
    [NotifyPropertyChangedFor(nameof(ReviewDialogSubtitle))]
    [NotifyPropertyChangedFor(nameof(ReviewConfirmButtonText))]
    public partial ModerationReportStatus TargetReviewStatus { get; set; } = ModerationReportStatus.Dismissed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrimmedResolutionNoteLength))]
    [NotifyPropertyChangedFor(nameof(ResolutionNoteCharacterCountText))]
    [NotifyPropertyChangedFor(nameof(CanConfirmReportReview))]
    public partial string ResolutionNote { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResolutionNoteValidationError))]
    public partial string? ResolutionNoteValidationError { get; set; }

    // Remove Reported Listing modal state
    [ObservableProperty]
    public partial bool IsRemoveListingDialogOpen { get; set; }

    [ObservableProperty]
    public partial ModerationReportItem? PendingRemoveReport { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrimmedRemovalReasonLength))]
    [NotifyPropertyChangedFor(nameof(RemovalReasonCharacterCountText))]
    [NotifyPropertyChangedFor(nameof(CanConfirmRemoveListing))]
    public partial string RemovalReason { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRemovalReasonValidationError))]
    public partial string? RemovalReasonValidationError { get; set; }

    public bool IsReportsSectionActive => ActiveSection == AdminModerationSection.Reports;

    public bool IsPendingListingsSectionActive => ActiveSection == AdminModerationSection.PendingListings;

    public string ReportCountSummary => TotalReportCount == 1
        ? "1 báo cáo"
        : $"{TotalReportCount} báo cáo";

    public string HeaderCountSummary => IsReportsSectionActive ? ReportCountSummary : PendingCountSummary;

    public bool IsReportsInitialLoading => IsLoadingReports && Reports.Count == 0;

    public bool HasReports => Reports.Count > 0;

    public bool IsReportsEmpty =>
        HasCompletedInitialReportLoad && !IsLoadingReports && !HasReportError && Reports.Count == 0;

    public bool CanActOnSelectedDetailReport =>
        IsNotSubmittingDecision &&
        !_isAwaitingReportFilterChangeLoad &&
        SelectedDetailReport is { CanReviewOrRemove: true };

    public bool CanMarkSelectedDetailReportInReview =>
        CanActOnSelectedDetailReport &&
        SelectedDetailReport is { CanMarkInReview: true };

    public bool IsResolvingReport => TargetReviewStatus == ModerationReportStatus.Resolved;

    public bool IsDismissingReport => TargetReviewStatus == ModerationReportStatus.Dismissed;

    public string ReviewDialogTitle => IsResolvingReport ? "Đánh dấu đã xử lý" : "Bác bỏ báo cáo";

    public string ReviewDialogSubtitle => IsResolvingReport
        ? "Xác nhận báo cáo đã được kiểm tra và giải quyết (không gỡ tin đăng)"
        : "Bác bỏ báo cáo không hợp lệ hoặc không đủ căn cứ vi phạm";

    public string ReviewConfirmButtonText => IsResolvingReport ? "Xác nhận đã xử lý" : "Xác nhận bác bỏ";

    public bool HasResolutionNoteValidationError => !string.IsNullOrWhiteSpace(ResolutionNoteValidationError);

    public int TrimmedResolutionNoteLength => ResolutionNote?.Trim().Length ?? 0;

    public string ResolutionNoteCharacterCountText =>
        $"{TrimmedResolutionNoteLength}/{AdminModerationService.MaxResolutionNoteLength} ký tự";

    public bool CanConfirmReportReview =>
        !IsSubmittingDecision &&
        TrimmedResolutionNoteLength >= 1 &&
        TrimmedResolutionNoteLength <= AdminModerationService.MaxResolutionNoteLength;

    public bool HasRemovalReasonValidationError => !string.IsNullOrWhiteSpace(RemovalReasonValidationError);

    public int TrimmedRemovalReasonLength => RemovalReason?.Trim().Length ?? 0;

    public string RemovalReasonCharacterCountText =>
        $"{TrimmedRemovalReasonLength}/{AdminModerationService.MaxRemovalReasonLength} ký tự (tối thiểu {AdminModerationService.MinRemovalReasonLength})";

    public bool CanConfirmRemoveListing =>
        !IsSubmittingDecision &&
        TrimmedRemovalReasonLength >= AdminModerationService.MinRemovalReasonLength &&
        TrimmedRemovalReasonLength <= AdminModerationService.MaxRemovalReasonLength;

    private void InitializeReportsState()
    {
        ReportStatusOptions = ReportStatusFilterOption.CreateDefaults();
        QuickRemovalReasons = RemovalQuickReasonOption.CreateDefaults();
        QuickResolutionNotes = ReportResolutionQuickNoteOption.CreateDefaults();
    }

    partial void OnResolutionNoteChanged(string value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        foreach (var option in QuickResolutionNotes)
        {
            option.IsSelected = string.Equals(option.NoteText, trimmed, StringComparison.Ordinal);
        }

        DecisionErrorMessage = null;

        if (trimmed.Length == 0)
        {
            ResolutionNoteValidationError = null;
        }
        else if (trimmed.Length > AdminModerationService.MaxResolutionNoteLength)
        {
            ResolutionNoteValidationError = $"Ghi chú xử lý tối đa {AdminModerationService.MaxResolutionNoteLength} ký tự.";
        }
        else
        {
            ResolutionNoteValidationError = null;
        }
    }

    partial void OnRemovalReasonChanged(string value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        foreach (var option in QuickRemovalReasons)
        {
            option.IsSelected = string.Equals(option.ReasonText, trimmed, StringComparison.Ordinal);
        }

        DecisionErrorMessage = null;

        if (trimmed.Length == 0)
        {
            RemovalReasonValidationError = null;
        }
        else if (trimmed.Length < AdminModerationService.MinRemovalReasonLength)
        {
            RemovalReasonValidationError = $"Lý do gỡ tin đăng cần tối thiểu {AdminModerationService.MinRemovalReasonLength} ký tự.";
        }
        else if (trimmed.Length > AdminModerationService.MaxRemovalReasonLength)
        {
            RemovalReasonValidationError = $"Lý do gỡ tin đăng tối đa {AdminModerationService.MaxRemovalReasonLength} ký tự.";
        }
        else
        {
            RemovalReasonValidationError = null;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task LoadActiveSectionAsync(CancellationToken cancellationToken = default) =>
        IsReportsSectionActive
            ? LoadReportsAsync(cancellationToken)
            : LoadAsync(cancellationToken);

    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task SwitchToReportsSectionAsync(CancellationToken cancellationToken = default) =>
        SwitchSectionAsync(AdminModerationSection.Reports, cancellationToken);

    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task SwitchToPendingSectionAsync(CancellationToken cancellationToken = default) =>
        SwitchSectionAsync(AdminModerationSection.PendingListings, cancellationToken);

    public async Task SwitchSectionAsync(AdminModerationSection section, CancellationToken cancellationToken = default)
    {
        if (IsSubmittingDecision)
        {
            return;
        }

        var changed = ActiveSection != section;
        ActiveSection = section;

        if (section == AdminModerationSection.Reports)
        {
            if (changed || !_hasLoadedCurrentReportFilterPage1 || HasReportError)
            {
                await LoadReportsAsync(cancellationToken);
            }
        }
        else
        {
            if (changed || !_hasLoadedCurrentFilterPage1 || HasError)
            {
                await LoadAsync(cancellationToken);
            }
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task LoadReportsAsync(CancellationToken cancellationToken = default)
    {
        await LoadReportPageFromCommandAsync(
            page: 1,
            append: false,
            isRefresh: false,
            clearConfirmationBanner: false,
            cancellationToken: cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task RefreshReportsAsync(CancellationToken cancellationToken = default)
    {
        if (IsSubmittingDecision)
        {
            IsRefreshingReports = false;
            return;
        }

        await LoadReportPageFromCommandAsync(
            page: 1,
            append: false,
            isRefresh: true,
            clearConfirmationBanner: true,
            cancellationToken: cancellationToken);
    }

    [RelayCommand]
    public async Task LoadMoreReportsAsync(CancellationToken cancellationToken = default)
    {
        if (!_hasLoadedCurrentReportFilterPage1 || !ReportHasMorePages || IsLoadingReports || IsRefreshingReports ||
            IsLoadingMoreReports || IsSubmittingDecision || HasReportError)
        {
            return;
        }

        await LoadReportPageFromCommandAsync(
            page: ReportCurrentPage + 1,
            append: true,
            isRefresh: false,
            clearConfirmationBanner: false,
            cancellationToken: cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task SelectReportStatusAsync(ReportStatusFilterOption? option, CancellationToken cancellationToken = default)
    {
        if (option is null || IsSubmittingDecision)
        {
            return;
        }

        if (SelectedReportStatus == option.Status && _hasLoadedCurrentReportFilterPage1 && !HasReportError)
        {
            return;
        }

        var statusChanged = SelectedReportStatus != option.Status;
        ApplyReportStatusSelection(option.Status, clearExistingQueue: statusChanged);
        await LoadReportPageFromCommandAsync(
            page: 1,
            append: false,
            isRefresh: false,
            clearConfirmationBanner: false,
            cancellationToken: cancellationToken);
    }

    [RelayCommand]
    public void OpenReportDetail(ModerationReportItem? report)
    {
        if (report is null || IsSubmittingDecision || _isAwaitingReportFilterChangeLoad)
        {
            return;
        }

        SelectedDetailReport = report;
        IsReportDetailSheetOpen = true;
    }

    [RelayCommand]
    public void CloseReportDetail()
    {
        if (IsSubmittingDecision)
        {
            return;
        }

        IsReportDetailSheetOpen = false;
        SelectedDetailReport = null;

        IsReportedRoomSheetOpen = false;
        IsLoadingReportedRoom = false;
        InspectedReportedRoom = null;
        SelectedReportedRoomPreviewImageUrl = null;
        ReportedRoomErrorMessage = null;
    }

    [RelayCommand]
    public async Task OpenReportedRoomAsync(ModerationReportItem? report, CancellationToken cancellationToken = default)
    {
        if (report is null || string.IsNullOrWhiteSpace(report.RoomId) || IsSubmittingDecision)
        {
            return;
        }

        IsReportDetailSheetOpen = false;
        InspectedReportedRoom = null;
        SelectedReportedRoomPreviewImageUrl = null;
        ReportedRoomErrorMessage = null;
        IsLoadingReportedRoom = true;
        IsReportedRoomSheetOpen = true;

        var sessionEpoch = _sessionState?.SessionEpoch;
        try
        {
            var result = await _moderationService.GetAdminRoomDetailAsync(report.RoomId, cancellationToken);
            if (sessionEpoch != _sessionState?.SessionEpoch || !IsReportedRoomSheetOpen)
            {
                return;
            }

            if (result is { IsSuccess: true, Room: not null })
            {
                InspectedReportedRoom = result.Room;
                SelectedReportedRoomPreviewImageUrl =
                    result.Room.ResolvedImageUrls.FirstOrDefault() ?? result.Room.DisplayThumbnailUrl;
            }
            else
            {
                ReportedRoomErrorMessage = result?.ErrorMessage
                    ?? "Không thể tải thông tin chi tiết tin đăng lúc này.";
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (sessionEpoch == _sessionState?.SessionEpoch && IsReportedRoomSheetOpen)
            {
                ReportedRoomErrorMessage = "Đã xảy ra lỗi khi tải chi tiết tin đăng.";
            }
        }
        finally
        {
            if (sessionEpoch == _sessionState?.SessionEpoch)
            {
                IsLoadingReportedRoom = false;
            }
        }
    }

    [RelayCommand]
    public void CloseReportedRoomSheet()
    {
        IsReportedRoomSheetOpen = false;
        IsLoadingReportedRoom = false;
        InspectedReportedRoom = null;
        SelectedReportedRoomPreviewImageUrl = null;
        ReportedRoomErrorMessage = null;
    }

    [RelayCommand]
    public void SelectReportedRoomPreviewImage(string? imageUrl)
    {
        if (!string.IsNullOrWhiteSpace(imageUrl))
        {
            SelectedReportedRoomPreviewImageUrl = imageUrl;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task MarkReportInReviewAsync(ModerationReportItem? report, CancellationToken cancellationToken = default)
    {
        if (report is null || !report.CanMarkInReview || _isAwaitingReportFilterChangeLoad)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _decisionGate, 1, 0) != 0)
        {
            return;
        }

        var gateAcquired = true;
        var shouldReloadQueue = false;

        void ReleaseDecisionGateOnce()
        {
            if (!gateAcquired)
            {
                return;
            }

            gateAcquired = false;
            IsSubmittingDecision = false;
            Volatile.Write(ref _decisionGate, 0);
        }

        var sessionEpoch = _sessionState?.SessionEpoch;
        IsSubmittingDecision = true;
        DecisionErrorMessage = null;
        Interlocked.Increment(ref _reportMutationVersion);

        try
        {
            var result = await _moderationService.ReviewReportAsync(
                report.ReportId,
                report.RoomId,
                ModerationReportStatus.InReview,
                resolutionNote: null,
                expectedETag: report.ETag,
                ct: cancellationToken);

            if (sessionEpoch != _sessionState?.SessionEpoch)
            {
                return;
            }

            if (result is { IsSuccess: true })
            {
                Interlocked.Increment(ref _reportMutationVersion);
                if (SelectedReportStatus == ModerationReportStatus.Pending)
                {
                    RemoveReportFromQueue(report.ReportId);
                }
                else if (result.Report is not null)
                {
                    ReplaceReportInQueue(result.Report);
                }
                else
                {
                    LockReportInQueue(report.ReportId);
                }

                _hasLoadedCurrentReportFilterPage1 = false;
                CloseAllReportModals();

                ShowConfirmationBanner(
                    ModerationBannerVariant.Approved,
                    "Đang xem xét báo cáo",
                    $"Đã chuyển báo cáo cho tin \"{report.RoomTitleDisplay}\" sang trạng thái Đang xem xét.");

                shouldReloadQueue = true;
                _hasPendingPostReportDecisionReload = true;
            }
            else if (result is { RequiresQueueRefresh: true })
            {
                Interlocked.Increment(ref _reportMutationVersion);
                HandleStaleOrMissingReport(report, result.ErrorKind);
                CloseAllReportModals();
                ShowConfirmationBanner(
                    ModerationBannerVariant.ConflictWarning,
                    "Trạng thái báo cáo đã thay đổi",
                    result.ErrorMessage ?? "Báo cáo đã được xử lý trước đó. Đang làm mới danh sách.");

                shouldReloadQueue = true;
                _hasPendingPostReportDecisionReload = true;
            }
            else
            {
                ShowConfirmationBanner(
                    ModerationBannerVariant.ConflictWarning,
                    "Không thể cập nhật báo cáo",
                    result?.ErrorMessage ?? "Không thể chuyển báo cáo sang trạng thái Đang xem xét.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (sessionEpoch == _sessionState?.SessionEpoch)
            {
                ShowConfirmationBanner(
                    ModerationBannerVariant.ConflictWarning,
                    "Lỗi không mong muốn",
                    "Đã xảy ra lỗi khi cập nhật trạng thái báo cáo.");
            }
        }
        finally
        {
            ReleaseDecisionGateOnce();
        }

        if ((shouldReloadQueue || _hasPendingPostReportDecisionReload) && sessionEpoch == _sessionState?.SessionEpoch)
        {
            await LoadReportPageFromCommandAsync(
                page: 1,
                append: false,
                isRefresh: false,
                clearConfirmationBanner: false,
                cancellationToken: cancellationToken);
        }
    }

    [RelayCommand]
    public void OpenResolveReportDialog(ModerationReportItem? report) =>
        OpenReviewReportDialogCore(report, ModerationReportStatus.Resolved);

    [RelayCommand]
    public void OpenDismissReportDialog(ModerationReportItem? report) =>
        OpenReviewReportDialogCore(report, ModerationReportStatus.Dismissed);

    private void OpenReviewReportDialogCore(ModerationReportItem? report, ModerationReportStatus targetStatus)
    {
        if (report is null || IsSubmittingDecision || !report.CanReviewOrRemove || _isAwaitingReportFilterChangeLoad)
        {
            return;
        }

        IsRemoveListingDialogOpen = false;
        PendingRemoveReport = null;

        PendingReviewReport = report;
        TargetReviewStatus = targetStatus;
        ResolutionNote = string.Empty;
        ResolutionNoteValidationError = null;
        DecisionErrorMessage = null;
        foreach (var option in QuickResolutionNotes)
        {
            option.IsSelected = false;
        }

        IsReviewReportDialogOpen = true;
    }

    [RelayCommand]
    public void CancelReviewReport()
    {
        if (IsSubmittingDecision)
        {
            return;
        }

        IsReviewReportDialogOpen = false;
        PendingReviewReport = null;
        ResolutionNote = string.Empty;
        ResolutionNoteValidationError = null;
        DecisionErrorMessage = null;
    }

    [RelayCommand]
    public void SelectQuickResolutionNote(ReportResolutionQuickNoteOption? option)
    {
        if (option is null || IsSubmittingDecision)
        {
            return;
        }

        ResolutionNote = option.NoteText;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task ConfirmReviewReportAsync(CancellationToken cancellationToken = default)
    {
        var report = PendingReviewReport;
        if (report is null || !report.CanReviewOrRemove)
        {
            return;
        }

        var targetStatus = TargetReviewStatus;
        var validationError = AdminModerationService.ValidateResolutionNote(targetStatus, ResolutionNote);
        if (validationError is not null)
        {
            ResolutionNoteValidationError = validationError;
            return;
        }

        if (Interlocked.CompareExchange(ref _decisionGate, 1, 0) != 0)
        {
            return;
        }

        var gateAcquired = true;
        var shouldReloadQueue = false;

        void ReleaseDecisionGateOnce()
        {
            if (!gateAcquired)
            {
                return;
            }

            gateAcquired = false;
            IsSubmittingDecision = false;
            Volatile.Write(ref _decisionGate, 0);
        }

        var sessionEpoch = _sessionState?.SessionEpoch;
        var trimmedNote = ResolutionNote.Trim();
        IsSubmittingDecision = true;
        ResolutionNoteValidationError = null;
        DecisionErrorMessage = null;
        Interlocked.Increment(ref _reportMutationVersion);

        try
        {
            var result = await _moderationService.ReviewReportAsync(
                report.ReportId,
                report.RoomId,
                targetStatus,
                trimmedNote,
                report.ETag,
                cancellationToken);

            if (sessionEpoch != _sessionState?.SessionEpoch)
            {
                return;
            }

            if (result is { IsSuccess: true })
            {
                Interlocked.Increment(ref _reportMutationVersion);
                if (SelectedReportStatus is ModerationReportStatus.Pending or ModerationReportStatus.InReview)
                {
                    RemoveReportFromQueue(report.ReportId);
                }
                else if (result.Report is not null)
                {
                    ReplaceReportInQueue(result.Report);
                }
                else
                {
                    LockReportInQueue(report.ReportId);
                }

                _hasLoadedCurrentReportFilterPage1 = false;
                CloseAllReportModals();

                var bannerTitle = targetStatus == ModerationReportStatus.Resolved
                    ? "Đã xử lý báo cáo"
                    : "Đã bác bỏ báo cáo";
                var bannerMessage = targetStatus == ModerationReportStatus.Resolved
                    ? $"Đã đánh dấu xử lý báo cáo cho \"{report.RoomTitleDisplay}\". Ghi chú: {trimmedNote}"
                    : $"Đã bác bỏ báo cáo cho \"{report.RoomTitleDisplay}\". Ghi chú: {trimmedNote}";

                ShowConfirmationBanner(
                    ModerationBannerVariant.Approved,
                    bannerTitle,
                    bannerMessage);

                shouldReloadQueue = true;
                _hasPendingPostReportDecisionReload = true;
            }
            else if (result is { RequiresQueueRefresh: true })
            {
                Interlocked.Increment(ref _reportMutationVersion);
                HandleStaleOrMissingReport(report, result.ErrorKind);
                CloseAllReportModals();
                ShowConfirmationBanner(
                    ModerationBannerVariant.ConflictWarning,
                    "Trạng thái báo cáo đã thay đổi",
                    result.ErrorMessage ?? "Báo cáo đã được cập nhật trước đó. Đang làm mới danh sách.");

                shouldReloadQueue = true;
                _hasPendingPostReportDecisionReload = true;
            }
            else if (result is { ErrorKind: AdminModerationErrorKind.Validation })
            {
                ResolutionNoteValidationError = result.ErrorMessage;
            }
            else
            {
                DecisionErrorMessage = result?.ErrorMessage ?? "Không thể cập nhật báo cáo. Vui lòng thử lại.";
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (sessionEpoch == _sessionState?.SessionEpoch)
            {
                DecisionErrorMessage = "Đã xảy ra lỗi không mong muốn khi cập nhật báo cáo.";
            }
        }
        finally
        {
            ReleaseDecisionGateOnce();
        }

        if ((shouldReloadQueue || _hasPendingPostReportDecisionReload) && sessionEpoch == _sessionState?.SessionEpoch)
        {
            await LoadReportPageFromCommandAsync(
                page: 1,
                append: false,
                isRefresh: false,
                clearConfirmationBanner: false,
                cancellationToken: cancellationToken);
        }
    }

    [RelayCommand]
    public void OpenRemoveListingDialog(ModerationReportItem? report)
    {
        if (report is null || IsSubmittingDecision || !report.CanReviewOrRemove || _isAwaitingReportFilterChangeLoad)
        {
            return;
        }

        IsReviewReportDialogOpen = false;
        PendingReviewReport = null;

        PendingRemoveReport = report;
        RemovalReason = string.Empty;
        RemovalReasonValidationError = null;
        DecisionErrorMessage = null;
        foreach (var option in QuickRemovalReasons)
        {
            option.IsSelected = false;
        }

        IsRemoveListingDialogOpen = true;
    }

    [RelayCommand]
    public void CancelRemoveListing()
    {
        if (IsSubmittingDecision)
        {
            return;
        }

        IsRemoveListingDialogOpen = false;
        PendingRemoveReport = null;
        RemovalReason = string.Empty;
        RemovalReasonValidationError = null;
        DecisionErrorMessage = null;
    }

    [RelayCommand]
    public void SelectQuickRemovalReason(RemovalQuickReasonOption? option)
    {
        if (option is null || IsSubmittingDecision)
        {
            return;
        }

        RemovalReason = option.ReasonText;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task ConfirmRemoveListingAsync(CancellationToken cancellationToken = default)
    {
        var report = PendingRemoveReport;
        if (report is null || !report.CanReviewOrRemove)
        {
            return;
        }

        var validationError = AdminModerationService.ValidateRemovalReason(RemovalReason);
        if (validationError is not null)
        {
            RemovalReasonValidationError = validationError;
            return;
        }

        if (Interlocked.CompareExchange(ref _decisionGate, 1, 0) != 0)
        {
            return;
        }

        var gateAcquired = true;
        var shouldReloadQueue = false;

        void ReleaseDecisionGateOnce()
        {
            if (!gateAcquired)
            {
                return;
            }

            gateAcquired = false;
            IsSubmittingDecision = false;
            Volatile.Write(ref _decisionGate, 0);
        }

        var sessionEpoch = _sessionState?.SessionEpoch;
        var trimmedReason = RemovalReason.Trim();
        IsSubmittingDecision = true;
        RemovalReasonValidationError = null;
        DecisionErrorMessage = null;
        Interlocked.Increment(ref _reportMutationVersion);
        Interlocked.Increment(ref _mutationVersion);

        try
        {
            var result = await _moderationService.RemoveReportedListingAsync(
                report.RoomId,
                trimmedReason,
                report.ReportId,
                report.ETag,
                cancellationToken);

            if (sessionEpoch != _sessionState?.SessionEpoch)
            {
                return;
            }

            if (result is { IsSuccess: true })
            {
                Interlocked.Increment(ref _reportMutationVersion);
                Interlocked.Increment(ref _mutationVersion);

                var removedTitle = !string.IsNullOrWhiteSpace(result.Result?.Title)
                    ? result.Result.Title
                    : report.RoomTitleDisplay;
                var effectiveReason = !string.IsNullOrWhiteSpace(result.Result?.RemovalReason)
                    ? result.Result.RemovalReason
                    : trimmedReason;
                var closedCount = result.Result?.ResolvedReportsCount ?? 1;

                if (SelectedReportStatus is ModerationReportStatus.Pending or ModerationReportStatus.InReview)
                {
                    RemoveReportsForRoomFromQueue(report.RoomId);
                }
                else
                {
                    UpdateSourceAndLockRelatedReportsAfterRemoval(
                        report.ReportId,
                        report.RoomId,
                        effectiveReason,
                        result.Result?.RemovedAtUtc ?? DateTimeOffset.UtcNow);
                }

                RemoveRoomFromQueue(report.RoomId);
                _hasLoadedCurrentReportFilterPage1 = false;
                _hasLoadedCurrentFilterPage1 = false;
                CloseAllReportModals();

                ShowConfirmationBanner(
                    ModerationBannerVariant.Removed,
                    "Đã gỡ tin đăng vi phạm",
                    $"Đã gỡ tin \"{removedTitle}\" (đóng {closedCount} báo cáo). Lý do: {effectiveReason}");

                shouldReloadQueue = true;
                _hasPendingPostReportDecisionReload = true;
            }
            else if (result is { RequiresQueueRefresh: true })
            {
                Interlocked.Increment(ref _reportMutationVersion);
                HandleStaleOrMissingReport(report, result.ErrorKind);
                CloseAllReportModals();
                ShowConfirmationBanner(
                    ModerationBannerVariant.ConflictWarning,
                    "Trạng thái tin đăng đã thay đổi",
                    result.ErrorMessage ?? "Tin đăng đã bị gỡ hoặc không còn tồn tại. Đang làm mới danh sách.");

                shouldReloadQueue = true;
                _hasPendingPostReportDecisionReload = true;
            }
            else if (result is { ErrorKind: AdminModerationErrorKind.Validation })
            {
                RemovalReasonValidationError = result.ErrorMessage;
            }
            else
            {
                DecisionErrorMessage = result?.ErrorMessage ?? "Không thể gỡ tin đăng. Vui lòng thử lại.";
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (sessionEpoch == _sessionState?.SessionEpoch)
            {
                DecisionErrorMessage = "Đã xảy ra lỗi không mong muốn khi gỡ tin đăng.";
            }
        }
        finally
        {
            ReleaseDecisionGateOnce();
        }

        if ((shouldReloadQueue || _hasPendingPostReportDecisionReload) && sessionEpoch == _sessionState?.SessionEpoch)
        {
            await LoadReportPageFromCommandAsync(
                page: 1,
                append: false,
                isRefresh: false,
                clearConfirmationBanner: false,
                cancellationToken: cancellationToken);
        }
    }

    private async Task LoadReportPageFromCommandAsync(
        int page,
        bool append,
        bool isRefresh,
        bool clearConfirmationBanner,
        CancellationToken cancellationToken)
    {
        try
        {
            await LoadReportPageAsync(
                page: page,
                append: append,
                isRefresh: isRefresh,
                clearConfirmationBanner: clearConfirmationBanner,
                cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer filter switch, refresh, or session reset.
        }
    }

    private async Task LoadReportPageAsync(
        int page,
        bool append,
        bool isRefresh,
        bool clearConfirmationBanner,
        CancellationToken cancellationToken)
    {
        if (IsSubmittingDecision)
        {
            if (isRefresh)
            {
                IsRefreshingReports = false;
            }
            return;
        }

        var loadVersion = Interlocked.Increment(ref _reportLoadVersion);
        var mutationVersion = Interlocked.Read(ref _reportMutationVersion);
        var sessionEpoch = _sessionState?.SessionEpoch;
        _loadedSessionEpoch = sessionEpoch;
        var requestCts = ReplaceReportLoadCts(cancellationToken);

        if (clearConfirmationBanner)
        {
            DismissConfirmationBanner();
        }

        if (append)
        {
            IsLoadingMoreReports = true;
        }
        else
        {
            _hasLoadedCurrentReportFilterPage1 = false;
            IsLoadingMoreReports = false;
            HasReportError = false;
            ReportErrorMessage = null;
            IsLoadingReports = true;
        }

        try
        {
            var result = await _moderationService.GetModerationReportsAsync(
                SelectedReportStatus,
                page,
                PageSize,
                requestCts.Token);

            if (loadVersion != Interlocked.Read(ref _reportLoadVersion) ||
                mutationVersion != Interlocked.Read(ref _reportMutationVersion) ||
                sessionEpoch != _sessionState?.SessionEpoch)
            {
                return;
            }

            _loadedSessionEpoch = sessionEpoch;

            if (result is null || !result.IsSuccess)
            {
                HasReportError = true;
                ReportErrorMessage = result?.ErrorMessage ?? "Không thể tải danh sách báo cáo vi phạm.";
                HasCompletedInitialReportLoad = true;
                return;
            }

            HasReportError = false;
            ReportErrorMessage = null;

            if (!append)
            {
                Reports.Clear();
            }

            foreach (var item in result.Items)
            {
                if (!Reports.Any(existing => string.Equals(existing.ReportId, item.ReportId, StringComparison.Ordinal)))
                {
                    Reports.Add(item);
                }
            }

            ReportCurrentPage = result.Page;
            TotalReportCount = result.TotalCount;
            ReportHasMorePages = result.HasMorePages && Reports.Count < result.TotalCount;
            HasCompletedInitialReportLoad = true;
            if (!append)
            {
                _hasLoadedCurrentReportFilterPage1 = true;
                _isAwaitingReportFilterChangeLoad = false;
                _hasPendingPostReportDecisionReload = false;
                OnPropertyChanged(nameof(CanActOnSelectedDetailReport));
                OnPropertyChanged(nameof(CanMarkSelectedDetailReportInReview));
            }

            NotifyReportCollectionMetricsChanged();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Superseded by a newer load request or session reset.
        }
        catch (Exception)
        {
            if (loadVersion == Interlocked.Read(ref _reportLoadVersion) &&
                mutationVersion == Interlocked.Read(ref _reportMutationVersion) &&
                sessionEpoch == _sessionState?.SessionEpoch)
            {
                HasReportError = true;
                ReportErrorMessage = "Không thể tải danh sách báo cáo vi phạm. Vui lòng thử lại.";
                HasCompletedInitialReportLoad = true;
            }
        }
        finally
        {
            ReleaseReportLoadCts(requestCts);

            if (loadVersion == Interlocked.Read(ref _reportLoadVersion))
            {
                IsLoadingReports = false;
                IsRefreshingReports = false;
                IsLoadingMoreReports = false;
                NotifyReportCollectionMetricsChanged();
            }
        }
    }

    private void ApplyReportStatusSelection(ModerationReportStatus? status, bool clearExistingQueue)
    {
        SelectedReportStatus = status;
        _hasLoadedCurrentReportFilterPage1 = false;
        ReportCurrentPage = 1;
        ReportHasMorePages = false;
        if (clearExistingQueue)
        {
            _isAwaitingReportFilterChangeLoad = true;
            Reports.Clear();
            TotalReportCount = 0;
            CloseAllReportModals();
            NotifyReportCollectionMetricsChanged();
        }

        foreach (var item in ReportStatusOptions)
        {
            item.IsSelected = item.Status == status;
        }

        OnPropertyChanged(nameof(CanActOnSelectedDetailReport));
        OnPropertyChanged(nameof(CanMarkSelectedDetailReportInReview));
    }

    private void ReplaceReportInQueue(ModerationReportItem updated)
    {
        for (var i = 0; i < Reports.Count; i++)
        {
            if (string.Equals(Reports[i].ReportId, updated.ReportId, StringComparison.Ordinal))
            {
                Reports[i] = updated;
                break;
            }
        }

        if (SelectedDetailReport is not null &&
            string.Equals(SelectedDetailReport.ReportId, updated.ReportId, StringComparison.Ordinal))
        {
            SelectedDetailReport = updated;
        }
    }

    private void LockReportInQueue(string reportId)
    {
        foreach (var item in Reports)
        {
            if (string.Equals(item.ReportId, reportId, StringComparison.Ordinal))
            {
                item.IsStaleOrLocked = true;
            }
        }
    }

    private void UpdateSourceAndLockRelatedReportsAfterRemoval(
        string sourceReportId,
        string roomId,
        string removalReason,
        DateTimeOffset resolvedAtUtc)
    {
        var resolutionNote = $"Listing removed: {removalReason}";
        for (var i = 0; i < Reports.Count; i++)
        {
            var current = Reports[i];
            if (!string.Equals(current.RoomId, roomId, StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(current.ReportId, sourceReportId, StringComparison.Ordinal))
            {
                // Only the source report is guaranteed to have been claimed as Resolved by this API call.
                var updated = current with
                {
                    Status = ModerationReportStatus.Resolved,
                    ResolutionNote = resolutionNote,
                    ReviewedAtUtc = resolvedAtUtc,
                    UpdatedAtUtc = resolvedAtUtc
                };
                updated.IsStaleOrLocked = true;
                Reports[i] = updated;
            }
            else if (current.IsOpenReport)
            {
                // Do not fabricate status/resolutionNote for sibling reports (another admin may have
                // already Dismissed them); lock them until the server reload confirms true state.
                current.IsStaleOrLocked = true;
            }
        }
    }

    private void RemoveReportFromQueue(string reportId)
    {
        for (var i = 0; i < Reports.Count; i++)
        {
            if (string.Equals(Reports[i].ReportId, reportId, StringComparison.Ordinal))
            {
                Reports.RemoveAt(i);
                TotalReportCount = Math.Max(0, TotalReportCount - 1);
                break;
            }
        }

        ReportHasMorePages = TotalReportCount > Reports.Count && ReportHasMorePages;
        NotifyReportCollectionMetricsChanged();
    }

    private void RemoveReportsForRoomFromQueue(string roomId)
    {
        var removed = 0;
        for (var i = Reports.Count - 1; i >= 0; i--)
        {
            if (string.Equals(Reports[i].RoomId, roomId, StringComparison.Ordinal))
            {
                Reports.RemoveAt(i);
                removed++;
            }
        }

        if (removed > 0)
        {
            TotalReportCount = Math.Max(0, TotalReportCount - removed);
            ReportHasMorePages = TotalReportCount > Reports.Count && ReportHasMorePages;
            NotifyReportCollectionMetricsChanged();
        }
    }

    private void HandleStaleOrMissingReport(ModerationReportItem report, AdminModerationErrorKind errorKind)
    {
        if (errorKind == AdminModerationErrorKind.NotFound)
        {
            RemoveReportFromQueue(report.ReportId);
            _hasLoadedCurrentReportFilterPage1 = false;
            return;
        }

        if (errorKind == AdminModerationErrorKind.Conflict)
        {
            report.IsStaleOrLocked = true;
            foreach (var item in Reports)
            {
                if (string.Equals(item.ReportId, report.ReportId, StringComparison.Ordinal))
                {
                    item.IsStaleOrLocked = true;
                }
            }

            OnPropertyChanged(nameof(CanActOnSelectedDetailReport));
            OnPropertyChanged(nameof(CanMarkSelectedDetailReportInReview));
        }
    }

    private void CloseAllReportModals()
    {
        IsReportDetailSheetOpen = false;
        SelectedDetailReport = null;

        IsReportedRoomSheetOpen = false;
        IsLoadingReportedRoom = false;
        InspectedReportedRoom = null;
        SelectedReportedRoomPreviewImageUrl = null;
        ReportedRoomErrorMessage = null;

        IsReviewReportDialogOpen = false;
        PendingReviewReport = null;
        ResolutionNote = string.Empty;
        ResolutionNoteValidationError = null;
        foreach (var option in QuickResolutionNotes)
        {
            option.IsSelected = false;
        }

        IsRemoveListingDialogOpen = false;
        PendingRemoveReport = null;
        RemovalReason = string.Empty;
        RemovalReasonValidationError = null;
        foreach (var option in QuickRemovalReasons)
        {
            option.IsSelected = false;
        }
    }

    private void ResetReportsStateForSessionChange()
    {
        Interlocked.Increment(ref _reportLoadVersion);
        CancelActiveReportLoad();
        _hasLoadedCurrentReportFilterPage1 = false;
        _hasPendingPostReportDecisionReload = false;
        _isAwaitingReportFilterChangeLoad = false;
        IsLoadingReports = false;
        IsRefreshingReports = false;
        IsLoadingMoreReports = false;
        Reports.Clear();
        TotalReportCount = 0;
        ReportCurrentPage = 1;
        ReportHasMorePages = false;
        HasCompletedInitialReportLoad = false;
        HasReportError = false;
        ReportErrorMessage = null;
        CloseAllReportModals();
        NotifyReportCollectionMetricsChanged();
    }

    private CancellationTokenSource ReplaceReportLoadCts(CancellationToken externalToken)
    {
        var nextCts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        CancellationTokenSource? previousCts;
        lock (_reportLoadCtsLock)
        {
            previousCts = _reportLoadCts;
            _reportLoadCts = nextCts;
        }

        CancelSafely(previousCts);
        return nextCts;
    }

    private void CancelActiveReportLoad()
    {
        CancellationTokenSource? activeCts;
        lock (_reportLoadCtsLock)
        {
            activeCts = _reportLoadCts;
            _reportLoadCts = null;
        }

        CancelSafely(activeCts);
    }

    private void ReleaseReportLoadCts(CancellationTokenSource requestCts)
    {
        lock (_reportLoadCtsLock)
        {
            if (ReferenceEquals(_reportLoadCts, requestCts))
            {
                _reportLoadCts = null;
            }
        }

        requestCts.Dispose();
    }

    private void NotifyReportCollectionMetricsChanged()
    {
        OnPropertyChanged(nameof(HasReports));
        OnPropertyChanged(nameof(IsReportsEmpty));
        OnPropertyChanged(nameof(IsReportsInitialLoading));
        OnPropertyChanged(nameof(ReportCountSummary));
        OnPropertyChanged(nameof(HeaderCountSummary));
    }
}
