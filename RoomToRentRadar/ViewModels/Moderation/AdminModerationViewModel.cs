using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.Moderation;
using RoomToRentRadar.Services.Moderation;

namespace RoomToRentRadar.ViewModels.Moderation;

/// <summary>
/// ViewModel for the Admin room moderation queue, quick detail inspection,
/// and status update confirmation flows (T14.2 / US14).
/// </summary>
public partial class AdminModerationViewModel : ObservableObject, ISubmissionNavigationGuard
{
    private readonly IAdminModerationService _moderationService;
    private readonly INavigationService? _navigationService;
    private readonly IAuthSessionState? _sessionState;

    private readonly object _loadCtsLock = new();
    private CancellationTokenSource? _loadCts;
    private bool _hasLoadedCurrentFilterPage1;
    private volatile bool _hasPendingPostDecisionReload;
    private volatile bool _isAwaitingFilterChangeLoad;
    private long _loadVersion;
    private long _mutationVersion;
    private long? _loadedSessionEpoch;
    private int _decisionGate;

    public AdminModerationViewModel(
        IAdminModerationService moderationService,
        INavigationService? navigationService = null,
        IAuthSessionState? sessionState = null)
    {
        _moderationService = moderationService ?? throw new ArgumentNullException(nameof(moderationService));
        _navigationService = navigationService;
        _sessionState = sessionState;

        CampusOptions = ModerationCampusOption.CreateDefaults();
        SortOptions = ModerationSortOption.CreateDefaults();
        QuickRejectReasons = RejectQuickReasonOption.CreateDefaults();
        InitializeReportsState();
    }

    public ObservableCollection<PendingRoomModerationItem> PendingRooms { get; } = [];

    public IReadOnlyList<ModerationCampusOption> CampusOptions { get; }

    public IReadOnlyList<ModerationSortOption> SortOptions { get; }

    public IReadOnlyList<RejectQuickReasonOption> QuickRejectReasons { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PendingCountSummary))]
    [NotifyPropertyChangedFor(nameof(HeaderCountSummary))]
    public partial int TotalPendingCount { get; set; }

    [ObservableProperty]
    public partial string? SelectedCampusId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAscendingSort))]
    [NotifyPropertyChangedFor(nameof(IsDescendingSort))]
    public partial string SortOrder { get; set; } = "asc";

    [ObservableProperty]
    public partial int CurrentPage { get; set; } = 1;

    public int PageSize { get; init; } = AdminModerationService.DefaultPageSize;

    [ObservableProperty]
    public partial bool HasMorePages { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasCompletedInitialLoad { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    [NotifyPropertyChangedFor(nameof(IsInitialLoading))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    public partial bool IsRefreshing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    public partial bool IsLoadingMore { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    [NotifyPropertyChangedFor(nameof(IsNotSubmittingDecision))]
    [NotifyPropertyChangedFor(nameof(CanConfirmReject))]
    [NotifyPropertyChangedFor(nameof(CanModerateSelectedDetailRoom))]
    [NotifyPropertyChangedFor(nameof(CanConfirmReportReview))]
    [NotifyPropertyChangedFor(nameof(CanConfirmRemoveListing))]
    [NotifyPropertyChangedFor(nameof(CanActOnSelectedDetailReport))]
    public partial bool IsSubmittingDecision { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    // Status update confirmation banner state
    [ObservableProperty]
    public partial bool HasConfirmationBanner { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsApprovedBanner))]
    [NotifyPropertyChangedFor(nameof(IsRejectedBanner))]
    [NotifyPropertyChangedFor(nameof(IsConflictBanner))]
    [NotifyPropertyChangedFor(nameof(IsRemovedBanner))]
    public partial ModerationBannerVariant ConfirmationBannerVariant { get; set; } = ModerationBannerVariant.Approved;

    [ObservableProperty]
    public partial string ConfirmationBannerTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfirmationBannerMessage { get; set; } = string.Empty;

    // Quick room detail inspection modal state
    [ObservableProperty]
    public partial bool IsDetailSheetOpen { get; set; }

    [ObservableProperty]
    public partial PendingRoomModerationItem? SelectedDetailRoom { get; set; }

    [ObservableProperty]
    public partial string? SelectedPreviewImageUrl { get; set; }

    // Approve confirmation modal state
    [ObservableProperty]
    public partial bool IsApproveConfirmOpen { get; set; }

    [ObservableProperty]
    public partial PendingRoomModerationItem? PendingApproveRoom { get; set; }

    [ObservableProperty]
    public partial string ApproveConfirmationMessage { get; set; } = string.Empty;

    // Reject confirmation & reason modal state
    [ObservableProperty]
    public partial bool IsRejectDialogOpen { get; set; }

    [ObservableProperty]
    public partial PendingRoomModerationItem? PendingRejectRoom { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrimmedRejectionReasonLength))]
    [NotifyPropertyChangedFor(nameof(RejectionCharacterCountText))]
    [NotifyPropertyChangedFor(nameof(CanConfirmReject))]
    public partial string RejectionReason { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRejectionValidationError))]
    public partial string? RejectionValidationError { get; set; }

    // Error message inside an open confirmation modal (non-validation failures such as network/5xx)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDecisionError))]
    public partial string? DecisionErrorMessage { get; set; }

    public bool IsBusy => IsLoading || IsRefreshing || IsLoadingMore || IsSubmittingDecision;

    public bool CanInteract => !IsLoading && !IsRefreshing && !IsLoadingMore && !IsSubmittingDecision;

    public bool IsNotSubmittingDecision => !IsSubmittingDecision;

    public bool HasSelectedDetailPreviewImages => SelectedDetailRoom?.HasImages ?? false;

    public bool HasSelectedDetailLandlordEmail => SelectedDetailRoom?.HasLandlordEmail ?? false;

    public bool CanModerateSelectedDetailRoom =>
        IsNotSubmittingDecision && !_isAwaitingFilterChangeLoad && SelectedDetailRoom is { IsStaleOrLocked: false };

    public bool IsInitialLoading => IsLoading && PendingRooms.Count == 0;

    public bool HasPendingRooms => PendingRooms.Count > 0;

    public bool IsEmpty => HasCompletedInitialLoad && !IsLoading && !HasError && PendingRooms.Count == 0;

    public bool IsAscendingSort => string.Equals(SortOrder, "asc", StringComparison.OrdinalIgnoreCase);

    public bool IsDescendingSort => string.Equals(SortOrder, "desc", StringComparison.OrdinalIgnoreCase);

    public bool IsApprovedBanner => ConfirmationBannerVariant == ModerationBannerVariant.Approved;

    public bool IsRejectedBanner => ConfirmationBannerVariant == ModerationBannerVariant.Rejected;

    public bool IsConflictBanner => ConfirmationBannerVariant == ModerationBannerVariant.ConflictWarning;

    public bool IsRemovedBanner => ConfirmationBannerVariant == ModerationBannerVariant.Removed;

    public bool HasRejectionValidationError => !string.IsNullOrWhiteSpace(RejectionValidationError);

    public bool HasDecisionError => !string.IsNullOrWhiteSpace(DecisionErrorMessage);

    public int TrimmedRejectionReasonLength => RejectionReason?.Trim().Length ?? 0;

    public string RejectionCharacterCountText =>
        $"{TrimmedRejectionReasonLength}/{AdminModerationService.MaxRejectReasonLength} ký tự (tối thiểu {AdminModerationService.MinRejectReasonLength})";

    public bool CanConfirmReject =>
        !IsSubmittingDecision &&
        TrimmedRejectionReasonLength >= AdminModerationService.MinRejectReasonLength &&
        TrimmedRejectionReasonLength <= AdminModerationService.MaxRejectReasonLength;

    public string PendingCountSummary => TotalPendingCount == 1
        ? "1 tin chờ duyệt"
        : $"{TotalPendingCount} tin chờ duyệt";

    public bool ShouldBlockNavigation(bool isForcedSessionRedirect = false) =>
        !isForcedSessionRedirect &&
        (IsSubmittingDecision ||
         IsApproveConfirmOpen ||
         IsRejectDialogOpen ||
         IsReviewReportDialogOpen ||
         IsRemoveListingDialogOpen);

    public void ResetIfSessionChanged()
    {
        var currentEpoch = _sessionState?.SessionEpoch;
        if (_loadedSessionEpoch == currentEpoch)
        {
            return;
        }

        Interlocked.Increment(ref _loadVersion);
        CancelActiveLoad();
        _loadedSessionEpoch = currentEpoch;
        _hasLoadedCurrentFilterPage1 = false;
        _hasPendingPostDecisionReload = false;
        _isAwaitingFilterChangeLoad = false;
        IsLoading = false;
        IsRefreshing = false;
        IsLoadingMore = false;
        PendingRooms.Clear();
        TotalPendingCount = 0;
        CurrentPage = 1;
        HasMorePages = false;
        HasCompletedInitialLoad = false;
        HasError = false;
        ErrorMessage = null;
        DismissConfirmationBanner();
        CloseAllModals();
        ResetReportsStateForSessionChange();
        NotifyCollectionMetricsChanged();
    }

    partial void OnSelectedDetailRoomChanged(PendingRoomModerationItem? value)
    {
        OnPropertyChanged(nameof(HasSelectedDetailPreviewImages));
        OnPropertyChanged(nameof(HasSelectedDetailLandlordEmail));
        OnPropertyChanged(nameof(CanModerateSelectedDetailRoom));
    }

    partial void OnRejectionReasonChanged(string value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        foreach (var option in QuickRejectReasons)
        {
            option.IsSelected = string.Equals(option.ReasonText, trimmed, StringComparison.Ordinal);
        }

        DecisionErrorMessage = null;

        if (trimmed.Length == 0)
        {
            RejectionValidationError = null;
        }
        else if (trimmed.Length < AdminModerationService.MinRejectReasonLength)
        {
            RejectionValidationError = $"Lý do từ chối cần tối thiểu {AdminModerationService.MinRejectReasonLength} ký tự.";
        }
        else if (trimmed.Length > AdminModerationService.MaxRejectReasonLength)
        {
            RejectionValidationError = $"Lý do từ chối tối đa {AdminModerationService.MaxRejectReasonLength} ký tự.";
        }
        else
        {
            RejectionValidationError = null;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await LoadPageFromCommandAsync(
            page: 1,
            append: false,
            isRefresh: false,
            clearConfirmationBanner: false,
            cancellationToken: cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (IsSubmittingDecision)
        {
            IsRefreshing = false;
            return;
        }

        await LoadPageFromCommandAsync(
            page: 1,
            append: false,
            isRefresh: true,
            clearConfirmationBanner: true,
            cancellationToken: cancellationToken);
    }

    [RelayCommand]
    public async Task LoadMoreAsync(CancellationToken cancellationToken = default)
    {
        if (!_hasLoadedCurrentFilterPage1 || !HasMorePages || IsLoading || IsRefreshing || IsLoadingMore || IsSubmittingDecision || HasError)
        {
            return;
        }

        await LoadPageFromCommandAsync(
            page: CurrentPage + 1,
            append: true,
            isRefresh: false,
            clearConfirmationBanner: false,
            cancellationToken: cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task SelectCampusAsync(ModerationCampusOption? option, CancellationToken cancellationToken = default)
    {
        if (IsSubmittingDecision)
        {
            return;
        }

        var normalizedCampus = AdminModerationService.NormalizeCampusFilter(option?.CampusId);
        if (string.Equals(SelectedCampusId, normalizedCampus, StringComparison.OrdinalIgnoreCase) &&
            _hasLoadedCurrentFilterPage1 && !HasError)
        {
            return;
        }

        var campusChanged = !string.Equals(SelectedCampusId, normalizedCampus, StringComparison.OrdinalIgnoreCase);
        ApplyCampusSelection(normalizedCampus, clearExistingQueue: campusChanged);
        await LoadPageFromCommandAsync(1, append: false, isRefresh: false, clearConfirmationBanner: false, cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task FilterByCampusAsync(string? campusId, CancellationToken cancellationToken = default)
    {
        if (IsSubmittingDecision)
        {
            return;
        }

        var normalizedCampus = AdminModerationService.NormalizeCampusFilter(campusId);
        var campusChanged = !string.Equals(SelectedCampusId, normalizedCampus, StringComparison.OrdinalIgnoreCase);
        ApplyCampusSelection(normalizedCampus, clearExistingQueue: campusChanged);
        await LoadPageFromCommandAsync(1, append: false, isRefresh: false, clearConfirmationBanner: false, cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task SelectSortOrderAsync(ModerationSortOption? option, CancellationToken cancellationToken = default)
    {
        if (option is null || IsSubmittingDecision)
        {
            return;
        }

        await ChangeSortOrderAsync(option.SortOrder, cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task ChangeSortOrderAsync(string? sortOrder, CancellationToken cancellationToken = default)
    {
        if (IsSubmittingDecision)
        {
            return;
        }

        var normalizedSort = string.Equals(sortOrder?.Trim(), "desc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

        if (string.Equals(SortOrder, normalizedSort, StringComparison.OrdinalIgnoreCase) &&
            _hasLoadedCurrentFilterPage1 && !HasError)
        {
            return;
        }

        ApplySortSelection(normalizedSort);
        await LoadPageFromCommandAsync(1, append: false, isRefresh: false, clearConfirmationBanner: false, cancellationToken);
    }

    [RelayCommand]
    public void OpenRoomDetail(PendingRoomModerationItem? room)
    {
        if (room is null || IsSubmittingDecision || !CanAccessRoomForCurrentFilter(room))
        {
            return;
        }

        SelectedDetailRoom = room;
        SelectedPreviewImageUrl = room.ResolvedImageUrls.FirstOrDefault() ?? room.DisplayThumbnailUrl;
        IsDetailSheetOpen = true;
    }

    [RelayCommand]
    public void CloseRoomDetail()
    {
        if (IsSubmittingDecision)
        {
            return;
        }

        IsDetailSheetOpen = false;
        SelectedDetailRoom = null;
        SelectedPreviewImageUrl = null;
    }

    [RelayCommand]
    public void SelectPreviewImage(string? imageUrl)
    {
        if (!string.IsNullOrWhiteSpace(imageUrl))
        {
            SelectedPreviewImageUrl = imageUrl;
        }
    }

    [RelayCommand]
    public void RequestApprove(PendingRoomModerationItem? room)
    {
        if (room is null || IsSubmittingDecision || room.IsStaleOrLocked || !CanAccessRoomForCurrentFilter(room))
        {
            return;
        }

        IsRejectDialogOpen = false;
        PendingRejectRoom = null;
        DecisionErrorMessage = null;

        PendingApproveRoom = room;
        ApproveConfirmationMessage = $"Xác nhận phê duyệt tin đăng '{room.Title}' để hiển thị công khai?";
        IsApproveConfirmOpen = true;
    }

    [RelayCommand]
    public void CancelApprove()
    {
        if (IsSubmittingDecision)
        {
            return;
        }

        IsApproveConfirmOpen = false;
        PendingApproveRoom = null;
        ApproveConfirmationMessage = string.Empty;
        DecisionErrorMessage = null;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task ConfirmApproveAsync(CancellationToken cancellationToken = default)
    {
        var room = PendingApproveRoom;
        if (room is null || room.IsStaleOrLocked)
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
        Interlocked.Increment(ref _mutationVersion);

        try
        {
            var result = await ExecuteApproveAsync(room, cancellationToken);
            if (sessionEpoch != _sessionState?.SessionEpoch)
            {
                return;
            }

            if (result.IsSuccess)
            {
                Interlocked.Increment(ref _mutationVersion);
                RemoveRoomFromQueue(room.Id);
                _hasLoadedCurrentFilterPage1 = false;
                CloseAllModals();

                var approvedTitle = !string.IsNullOrWhiteSpace(result.Decision?.Title)
                    ? result.Decision.Title
                    : room.Title;

                ShowConfirmationBanner(
                    ModerationBannerVariant.Approved,
                    "Đã duyệt / Công khai",
                    $"Đã phê duyệt tin đăng \"{approvedTitle}\" — Trạng thái: Đã duyệt / Công khai.");

                shouldReloadQueue = true;
                _hasPendingPostDecisionReload = true;
            }
            else if (result.RequiresQueueRefresh)
            {
                Interlocked.Increment(ref _mutationVersion);
                HandleStaleOrMissingRoom(room, result.ErrorKind);
                CloseAllModals();
                ShowConfirmationBanner(
                    ModerationBannerVariant.ConflictWarning,
                    "Trạng thái tin đăng đã thay đổi",
                    result.ErrorMessage ?? "Tin đăng đã được xử lý trước đó. Đang làm mới danh sách chờ duyệt.");

                shouldReloadQueue = true;
                _hasPendingPostDecisionReload = true;
            }
            else
            {
                DecisionErrorMessage = result.ErrorMessage ?? "Không thể phê duyệt tin đăng. Vui lòng thử lại.";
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
                DecisionErrorMessage = "Đã xảy ra lỗi không mong muốn khi phê duyệt tin đăng.";
            }
        }
        finally
        {
            ReleaseDecisionGateOnce();
        }

        if ((shouldReloadQueue || _hasPendingPostDecisionReload) && sessionEpoch == _sessionState?.SessionEpoch)
        {
            await LoadPageFromCommandAsync(
                page: 1,
                append: false,
                isRefresh: false,
                clearConfirmationBanner: false,
                cancellationToken: cancellationToken);
        }
    }

    [RelayCommand]
    public void OpenRejectDialog(PendingRoomModerationItem? room)
    {
        if (room is null || IsSubmittingDecision || room.IsStaleOrLocked || !CanAccessRoomForCurrentFilter(room))
        {
            return;
        }

        IsApproveConfirmOpen = false;
        PendingApproveRoom = null;
        ApproveConfirmationMessage = string.Empty;

        PendingRejectRoom = room;
        RejectionReason = string.Empty;
        RejectionValidationError = null;
        DecisionErrorMessage = null;
        foreach (var option in QuickRejectReasons)
        {
            option.IsSelected = false;
        }

        IsRejectDialogOpen = true;
    }

    [RelayCommand]
    public void CancelReject()
    {
        if (IsSubmittingDecision)
        {
            return;
        }

        IsRejectDialogOpen = false;
        PendingRejectRoom = null;
        RejectionReason = string.Empty;
        RejectionValidationError = null;
        DecisionErrorMessage = null;
    }

    [RelayCommand]
    public void SelectQuickRejectReason(RejectQuickReasonOption? option)
    {
        if (option is null || IsSubmittingDecision)
        {
            return;
        }

        RejectionReason = option.ReasonText;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task ConfirmRejectAsync(CancellationToken cancellationToken = default)
    {
        var room = PendingRejectRoom;
        if (room is null || room.IsStaleOrLocked)
        {
            return;
        }

        var validationError = AdminModerationService.ValidateRejectionReason(RejectionReason);
        if (validationError is not null)
        {
            RejectionValidationError = validationError;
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
        var trimmedReason = RejectionReason.Trim();
        IsSubmittingDecision = true;
        RejectionValidationError = null;
        DecisionErrorMessage = null;
        Interlocked.Increment(ref _mutationVersion);

        try
        {
            var result = await ExecuteRejectAsync(room, trimmedReason, cancellationToken);
            if (sessionEpoch != _sessionState?.SessionEpoch)
            {
                return;
            }

            if (result.IsSuccess)
            {
                Interlocked.Increment(ref _mutationVersion);
                RemoveRoomFromQueue(room.Id);
                _hasLoadedCurrentFilterPage1 = false;
                CloseAllModals();

                var rejectedTitle = !string.IsNullOrWhiteSpace(result.Decision?.Title)
                    ? result.Decision.Title
                    : room.Title;
                var effectiveReason = !string.IsNullOrWhiteSpace(result.Decision?.RejectionReason)
                    ? result.Decision.RejectionReason
                    : trimmedReason;

                ShowConfirmationBanner(
                    ModerationBannerVariant.Rejected,
                    "Đã từ chối tin đăng",
                    $"Đã từ chối tin đăng \"{rejectedTitle}\". Lý do: {effectiveReason}");

                shouldReloadQueue = true;
                _hasPendingPostDecisionReload = true;
            }
            else if (result.RequiresQueueRefresh)
            {
                Interlocked.Increment(ref _mutationVersion);
                HandleStaleOrMissingRoom(room, result.ErrorKind);
                CloseAllModals();
                ShowConfirmationBanner(
                    ModerationBannerVariant.ConflictWarning,
                    "Trạng thái tin đăng đã thay đổi",
                    result.ErrorMessage ?? "Tin đăng đã được xử lý trước đó. Đang làm mới danh sách chờ duyệt.");

                shouldReloadQueue = true;
                _hasPendingPostDecisionReload = true;
            }
            else if (result.ErrorKind == AdminModerationErrorKind.Validation)
            {
                RejectionValidationError = result.ErrorMessage;
            }
            else
            {
                DecisionErrorMessage = result.ErrorMessage ?? "Không thể từ chối tin đăng. Vui lòng thử lại.";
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
                DecisionErrorMessage = "Đã xảy ra lỗi không mong muốn khi từ chối tin đăng.";
            }
        }
        finally
        {
            ReleaseDecisionGateOnce();
        }

        if ((shouldReloadQueue || _hasPendingPostDecisionReload) && sessionEpoch == _sessionState?.SessionEpoch)
        {
            await LoadPageFromCommandAsync(
                page: 1,
                append: false,
                isRefresh: false,
                clearConfirmationBanner: false,
                cancellationToken: cancellationToken);
        }
    }

    [RelayCommand]
    public void DismissConfirmationBanner()
    {
        HasConfirmationBanner = false;
        ConfirmationBannerTitle = string.Empty;
        ConfirmationBannerMessage = string.Empty;
    }

    [RelayCommand]
    public void OpenMenu() => _navigationService?.OpenFlyout();

    private async Task LoadPageFromCommandAsync(
        int page,
        bool append,
        bool isRefresh,
        bool clearConfirmationBanner,
        CancellationToken cancellationToken)
    {
        try
        {
            await LoadPageAsync(
                page: page,
                append: append,
                isRefresh: isRefresh,
                clearConfirmationBanner: clearConfirmationBanner,
                cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer command invocation, filter/sort change, refresh, or session reset.
            // Swallow here so ICommand.Execute (async void AwaitAndThrowIfFailed) never crashes the UI thread.
        }
    }

    private async Task LoadPageAsync(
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
                IsRefreshing = false;
            }
            return;
        }

        var loadVersion = Interlocked.Increment(ref _loadVersion);
        var mutationVersion = Interlocked.Read(ref _mutationVersion);
        var sessionEpoch = _sessionState?.SessionEpoch;
        _loadedSessionEpoch = sessionEpoch;
        var requestCts = ReplaceLoadCts(cancellationToken);

        if (clearConfirmationBanner)
        {
            DismissConfirmationBanner();
        }

        if (append)
        {
            IsLoadingMore = true;
        }
        else
        {
            _hasLoadedCurrentFilterPage1 = false;
            IsLoadingMore = false;
            HasError = false;
            ErrorMessage = null;
            IsLoading = true;
        }

        try
        {
            var result = await _moderationService.GetPendingRoomsAsync(
                SelectedCampusId,
                page,
                PageSize,
                SortOrder,
                requestCts.Token);

            if (loadVersion != Interlocked.Read(ref _loadVersion) ||
                mutationVersion != Interlocked.Read(ref _mutationVersion) ||
                sessionEpoch != _sessionState?.SessionEpoch)
            {
                return;
            }

            _loadedSessionEpoch = sessionEpoch;

            if (result is null || !result.IsSuccess)
            {
                HasError = true;
                ErrorMessage = result?.ErrorMessage ?? "Không thể tải danh sách tin chờ duyệt.";
                HasCompletedInitialLoad = true;
                return;
            }

            HasError = false;
            ErrorMessage = null;

            if (!append)
            {
                PendingRooms.Clear();
            }

            foreach (var item in result.Items)
            {
                if (!PendingRooms.Any(existing => string.Equals(existing.Id, item.Id, StringComparison.Ordinal)))
                {
                    PendingRooms.Add(item);
                }
            }

            CurrentPage = result.Page;
            TotalPendingCount = result.TotalCount;
            HasMorePages = result.HasMorePages && PendingRooms.Count < result.TotalCount;
            HasCompletedInitialLoad = true;
            if (!append)
            {
                _hasLoadedCurrentFilterPage1 = true;
                _isAwaitingFilterChangeLoad = false;
                _hasPendingPostDecisionReload = false;
                OnPropertyChanged(nameof(CanModerateSelectedDetailRoom));
            }
            NotifyCollectionMetricsChanged();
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
            if (loadVersion == Interlocked.Read(ref _loadVersion) &&
                mutationVersion == Interlocked.Read(ref _mutationVersion) &&
                sessionEpoch == _sessionState?.SessionEpoch)
            {
                HasError = true;
                ErrorMessage = "Không thể tải danh sách tin chờ duyệt. Vui lòng thử lại.";
                HasCompletedInitialLoad = true;
            }
        }
        finally
        {
            ReleaseLoadCts(requestCts);

            if (loadVersion == Interlocked.Read(ref _loadVersion))
            {
                IsLoading = false;
                IsRefreshing = false;
                IsLoadingMore = false;
                NotifyCollectionMetricsChanged();
            }
        }
    }

    private async Task<AdminModerationActionResult> ExecuteApproveAsync(
        PendingRoomModerationItem room,
        CancellationToken cancellationToken)
    {
        var result = await _moderationService.ApproveRoomAsync(room.Id, cancellationToken);
        if (result is null && room.RoomGuid is { } roomGuid)
        {
            result = await _moderationService.ApproveRoomAsync(roomGuid, cancellationToken);
        }

        return result ?? AdminModerationActionResult.Failure(
            "Không thể xác nhận kết quả phê duyệt.",
            AdminModerationErrorKind.Server);
    }

    private async Task<AdminModerationActionResult> ExecuteRejectAsync(
        PendingRoomModerationItem room,
        string reason,
        CancellationToken cancellationToken)
    {
        var result = await _moderationService.RejectRoomAsync(room.Id, reason, cancellationToken);
        if (result is null && room.RoomGuid is { } roomGuid)
        {
            result = await _moderationService.RejectRoomAsync(roomGuid, reason, cancellationToken);
        }

        return result ?? AdminModerationActionResult.Failure(
            "Không thể xác nhận kết quả từ chối.",
            AdminModerationErrorKind.Server);
    }

    private void RemoveRoomFromQueue(string roomId)
    {
        for (var i = 0; i < PendingRooms.Count; i++)
        {
            if (string.Equals(PendingRooms[i].Id, roomId, StringComparison.Ordinal))
            {
                PendingRooms.RemoveAt(i);
                break;
            }
        }

        TotalPendingCount = Math.Max(0, TotalPendingCount - 1);
        HasMorePages = TotalPendingCount > PendingRooms.Count && HasMorePages;
        NotifyCollectionMetricsChanged();
    }

    private void ShowConfirmationBanner(
        ModerationBannerVariant variant,
        string title,
        string message)
    {
        ConfirmationBannerVariant = variant;
        ConfirmationBannerTitle = title;
        ConfirmationBannerMessage = message;
        HasConfirmationBanner = true;
    }

    private void CloseAllModals()
    {
        IsApproveConfirmOpen = false;
        PendingApproveRoom = null;
        ApproveConfirmationMessage = string.Empty;

        IsRejectDialogOpen = false;
        PendingRejectRoom = null;
        RejectionReason = string.Empty;
        RejectionValidationError = null;
        foreach (var option in QuickRejectReasons)
        {
            option.IsSelected = false;
        }

        IsDetailSheetOpen = false;
        SelectedDetailRoom = null;
        SelectedPreviewImageUrl = null;

        CloseAllReportModals();

        DecisionErrorMessage = null;
    }

    private void HandleStaleOrMissingRoom(PendingRoomModerationItem room, AdminModerationErrorKind errorKind)
    {
        if (errorKind == AdminModerationErrorKind.NotFound)
        {
            RemoveRoomFromQueue(room.Id);
            _hasLoadedCurrentFilterPage1 = false;
            return;
        }

        if (errorKind == AdminModerationErrorKind.Conflict)
        {
            room.IsStaleOrLocked = true;
            foreach (var item in PendingRooms)
            {
                if (string.Equals(item.Id, room.Id, StringComparison.Ordinal))
                {
                    item.IsStaleOrLocked = true;
                }
            }

            OnPropertyChanged(nameof(CanModerateSelectedDetailRoom));
        }
    }

    private bool CanAccessRoomForCurrentFilter(PendingRoomModerationItem room)
    {
        if (_isAwaitingFilterChangeLoad)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(SelectedCampusId) &&
            !string.Equals(room.CampusId, SelectedCampusId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private void ApplyCampusSelection(string? normalizedCampus, bool clearExistingQueue)
    {
        SelectedCampusId = normalizedCampus;
        _hasLoadedCurrentFilterPage1 = false;
        CurrentPage = 1;
        HasMorePages = false;
        if (clearExistingQueue)
        {
            _isAwaitingFilterChangeLoad = true;
            PendingRooms.Clear();
            TotalPendingCount = 0;
            CloseAllModals();
            NotifyCollectionMetricsChanged();
        }

        foreach (var item in CampusOptions)
        {
            item.IsSelected = string.Equals(item.CampusId, normalizedCampus, StringComparison.OrdinalIgnoreCase);
        }

        OnPropertyChanged(nameof(CanModerateSelectedDetailRoom));
    }

    private void ApplySortSelection(string normalizedSort)
    {
        SortOrder = normalizedSort;
        _hasLoadedCurrentFilterPage1 = false;
        HasMorePages = false;
        foreach (var item in SortOptions)
        {
            item.IsSelected = string.Equals(item.SortOrder, normalizedSort, StringComparison.OrdinalIgnoreCase);
        }
    }

    private CancellationTokenSource ReplaceLoadCts(CancellationToken externalToken)
    {
        var nextCts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        CancellationTokenSource? previousCts;
        lock (_loadCtsLock)
        {
            previousCts = _loadCts;
            _loadCts = nextCts;
        }

        CancelSafely(previousCts);
        return nextCts;
    }

    private void CancelActiveLoad()
    {
        CancellationTokenSource? activeCts;
        lock (_loadCtsLock)
        {
            activeCts = _loadCts;
            _loadCts = null;
        }

        CancelSafely(activeCts);
    }

    private void ReleaseLoadCts(CancellationTokenSource requestCts)
    {
        lock (_loadCtsLock)
        {
            if (ReferenceEquals(_loadCts, requestCts))
            {
                _loadCts = null;
            }
        }

        requestCts.Dispose();
    }

    private static void CancelSafely(CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed by completing request.
        }
    }

    private void NotifyCollectionMetricsChanged()
    {
        OnPropertyChanged(nameof(HasPendingRooms));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsInitialLoading));
        OnPropertyChanged(nameof(PendingCountSummary));
    }
}
