using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Chat.Core;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Moderation.Core;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// SCR-ADM-01 Moderation hub (US08 / T08.5, UC-40..42, BR-AUTH-03, BR-LST-04..05, BR-RPT-05, US15).
/// The four queues are loaded independently so one failing backend never blanks the other tabs.
/// </summary>
public sealed partial class ModerationPageModel : BasePageModel
{
    private const int PageSize = 20;

    private readonly IAdminGateway _adminGateway;
    private readonly IAppSession _appSession;
    private readonly INavigationService _navigation;
    private readonly IModerationRefreshSignal _refreshSignal;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly IDeviceActions? _deviceActions;
    private readonly Func<DateTime> _utcNow;

    private int _generation;
    private bool _initialized;
    private bool _isApprovingLandlord;

    public ModerationPageModel(
        IAdminGateway adminGateway,
        IAppSession appSession,
        INavigationService navigation,
        IModerationRefreshSignal refreshSignal,
        IUiDispatcher uiDispatcher,
        Func<DateTime>? utcNow = null,
        IDeviceActions? deviceActions = null)
    {
        ArgumentNullException.ThrowIfNull(adminGateway);
        ArgumentNullException.ThrowIfNull(appSession);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(refreshSignal);
        // IAppSession raises on the thread pool, so the session handler needs the UI thread marshaler.
        ArgumentNullException.ThrowIfNull(uiDispatcher);

        _adminGateway = adminGateway;
        _appSession = appSession;
        _navigation = navigation;
        _refreshSignal = refreshSignal;
        _uiDispatcher = uiDispatcher;
        _utcNow = utcNow ?? (static () => DateTime.UtcNow);
        _deviceActions = deviceActions;

        // IAppSession is an app-lifetime singleton, so these handlers never outlive the publisher.
        // A transient page must still react to a logout/role switch and drop the admin PII it holds.
        _appSession.RoleChanged += OnSessionChanged;
        _appSession.SessionEnded += OnSessionChanged;
    }

    public ModerationTabState<PendingLandlordItemModel> LandlordQueue { get; } = new();

    public ModerationTabState<ModerationListingItemModel> ListingQueue { get; } = new();

    public ModerationTabState<ModerationListingItemModel> ChangeQueue { get; } = new();

    public ModerationTabState<ModerationReportGroupItemModel> ReportQueue { get; } = new();

    [ObservableProperty]
    public partial ModerationHubTab SelectedTab { get; set; } = ModerationHubTab.Landlords;

    [ObservableProperty]
    public partial bool IsReportsBackendUnavailable { get; set; }

    public bool IsLandlordsTab => SelectedTab == ModerationHubTab.Landlords;
    public bool IsListingsTab => SelectedTab == ModerationHubTab.Listings;
    public bool IsChangesTab => SelectedTab == ModerationHubTab.Changes;
    public bool IsReportsTab => SelectedTab == ModerationHubTab.Reports;

    public string LandlordsBadgeText => FormatCount(LandlordQueue.TotalCount);
    public string ListingsBadgeText => FormatCount(ListingQueue.TotalCount);
    public string ChangesBadgeText => FormatCount(ChangeQueue.TotalCount);

    public string ReportsBadgeText => IsReportsBackendUnavailable
        ? L("AdminMod_ReportsBadge_Unavailable")
        : FormatCount(ReportQueue.TotalCount);

    public ViewState ActiveState
    {
        get
        {
            var state = SelectedTab switch
            {
                ModerationHubTab.Listings => ResolveState(ListingQueue),
                ModerationHubTab.Changes => ResolveState(ChangeQueue),
                ModerationHubTab.Reports => ResolveState(ReportQueue),
                _ => ResolveState(LandlordQueue)
            };

            return state;
        }
    }

    public bool ActiveHasContent => ActiveState == ViewState.Content;

    public string ActiveErrorMessage => SelectedTab switch
    {
        ModerationHubTab.Listings => ListingQueue.ErrorMessage,
        ModerationHubTab.Changes => ChangeQueue.ErrorMessage,
        ModerationHubTab.Reports => ReportQueue.ErrorMessage,
        _ => LandlordQueue.ErrorMessage
    };

    public bool ActiveIsOffline => SelectedTab switch
    {
        ModerationHubTab.Listings => ListingQueue.IsOffline,
        ModerationHubTab.Changes => ChangeQueue.IsOffline,
        ModerationHubTab.Reports => ReportQueue.IsOffline,
        _ => LandlordQueue.IsOffline
    };

    // Offline renders the empty-state card, so it must not claim a queue is empty when it was never loaded.
    public string ActiveEmptyTitle => ActiveIsOffline
        ? L("AdminMod_Offline_Title")
        : SelectedTab switch
        {
            ModerationHubTab.Listings => L("AdminMod_Empty_Listings_Title"),
            ModerationHubTab.Changes => L("AdminMod_Empty_Changes_Title"),
            ModerationHubTab.Reports => IsReportsBackendUnavailable
                ? L("AdminMod_ReportsWait_Title")
                : L("AdminMod_Empty_Reports_Title"),
            _ => L("AdminMod_Empty_Landlords_Title")
        };

    public string ActiveEmptyMessage => ActiveIsOffline
        ? L("AdminMod_Offline_Message")
        : SelectedTab switch
        {
            ModerationHubTab.Listings => L("AdminMod_Empty_Listings_Message"),
            ModerationHubTab.Changes => L("AdminMod_Empty_Changes_Message"),
            ModerationHubTab.Reports => IsReportsBackendUnavailable
                ? L("AdminMod_ReportsWait_Message")
                : L("AdminMod_Empty_Reports_Message"),
            _ => L("AdminMod_Empty_Landlords_Message")
        };

    public string ActiveEmptyGlyph => SelectedTab switch
    {
        ModerationHubTab.Listings => FluentUI.building_24_regular,
        ModerationHubTab.Changes => FluentUI.arrow_sync_24_regular,
        ModerationHubTab.Reports => FluentUI.flag_24_regular,
        _ => FluentUI.people_24_regular
    };

    public bool HasHighPriorityReports => ReportQueue.Items.Any(item => item.IsHighPriority);

    public string HighPriorityBannerText
    {
        get
        {
            var top = ReportQueue.Items.FirstOrDefault(item => item.IsHighPriority);
            if (top is null)
            {
                return string.Empty;
            }

            var count = ReportQueue.Items.Count(item =>
                item.IsHighPriority && string.Equals(item.RoomId, top.RoomId, StringComparison.Ordinal));

            return string.Format(Culture, L("AdminMod_HighPriority_MessageFormat"), count, top.RoomTitle);
        }
    }

    public string TitleText => L("AdminMod_Title");
    public string AdminBadgeText => L("AdminMod_Badge_Admin");
    public string TabTitleLandlords => L("AdminMod_Tab_Landlords");
    public string TabTitleListings => L("AdminMod_Tab_Listings");
    public string TabTitleChanges => L("AdminMod_Tab_Changes");
    public string TabTitleReports => L("AdminMod_Tab_Reports");
    public string RetryText => L("AdminMod_Retry");
    public string LoadMoreText => L("AdminMod_LoadMore");
    public string LoadMoreFailedText => L("AdminMod_LoadMore_Failed");
    public string LoadMoreDescription => L("AdminMod_LoadMore_Description");

    public string ActiveHelpText => SelectedTab switch
    {
        ModerationHubTab.Listings => L("AdminMod_Help_Listings"),
        ModerationHubTab.Changes => L("AdminMod_Help_Changes"),
        ModerationHubTab.Reports => IsReportsBackendUnavailable
            ? L("AdminMod_ReportsWait_Message")
            : L("AdminMod_Help_Reports"),
        _ => L("AdminMod_Help_Landlords")
    };

    public string LandlordsTabAccessibilityText => FormatTabAccessibility(TabTitleLandlords, LandlordsBadgeText);
    public string ListingsTabAccessibilityText => FormatTabAccessibility(TabTitleListings, ListingsBadgeText);
    public string ChangesTabAccessibilityText => FormatTabAccessibility(TabTitleChanges, ChangesBadgeText);
    public string ReportsTabAccessibilityText => FormatTabAccessibility(TabTitleReports, ReportsBadgeText);

    /// <summary>StateView binds RetryCommand; the base implementation only retries a <c>RunAsync</c> load.</summary>
    public new IAsyncRelayCommand RetryCommand => RefreshCommand;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (!NavigationPolicy.CanAccess(_appSession.CurrentRole, AppRoutes.Moderation))
        {
            ClearAllAdminData();
            return;
        }

        var isDirty = _refreshSignal.ConsumeDirty();
        if (_initialized && !isDirty)
        {
            return;
        }

        _initialized = true;
        var generation = ++_generation;

        await Task.WhenAll(
            LoadLandlordsAsync(generation, ct),
            LoadListingQueueAsync(ListingQueue, ModerationQueue.Pending, generation, ct),
            LoadListingQueueAsync(ChangeQueue, ModerationQueue.Rereview, generation, ct),
            LoadReportsAsync(generation, ct));

        if (generation != _generation)
        {
            return;
        }

        // A failed pass must not stick: the next appearance retries instead of keeping a stale Offline/Error tab.
        // IsReportsBackendUnavailable is the deliberate T12.1 degradation, so it keeps the clean state.
        if (LandlordQueue.HasError || ListingQueue.HasError || ChangeQueue.HasError || ReportQueue.HasError)
        {
            _initialized = false;
        }

        NotifyState();
    }

    [RelayCommand]
    private void SelectLandlordsTab() => SelectedTab = ModerationHubTab.Landlords;

    [RelayCommand]
    private void SelectListingsTab() => SelectedTab = ModerationHubTab.Listings;

    [RelayCommand]
    private void SelectChangesTab() => SelectedTab = ModerationHubTab.Changes;

    [RelayCommand]
    private void SelectReportsTab() => SelectedTab = ModerationHubTab.Reports;

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken ct = default)
    {
        var generation = _generation;

        // Drives the pull-to-refresh spinner of the visible tab (inherited from BasePageModel).
        IsRefreshing = true;

        try
        {
            switch (SelectedTab)
            {
                case ModerationHubTab.Listings:
                    await LoadListingQueueAsync(ListingQueue, ModerationQueue.Pending, generation, ct);
                    break;
                case ModerationHubTab.Changes:
                    await LoadListingQueueAsync(ChangeQueue, ModerationQueue.Rereview, generation, ct);
                    break;
                case ModerationHubTab.Reports:
                    await LoadReportsAsync(generation, ct);
                    break;
                default:
                    await LoadLandlordsAsync(generation, ct);
                    break;
            }

            NotifyState();
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private Task LoadMoreAsync(CancellationToken ct = default) => SelectedTab switch
    {
        ModerationHubTab.Listings => LoadMoreQueueAsync(
            ListingQueue,
            (page, token) => _adminGateway.ListModerationRoomsAsync(ModerationQueue.Pending, page, PageSize, token),
            dto => new ModerationListingItemModel(dto, isReReviewQueue: false, _utcNow()),
            item => item.Id,
            ct),
        ModerationHubTab.Changes => LoadMoreQueueAsync(
            ChangeQueue,
            (page, token) => _adminGateway.ListModerationRoomsAsync(ModerationQueue.Rereview, page, PageSize, token),
            dto => new ModerationListingItemModel(dto, isReReviewQueue: true, _utcNow()),
            item => item.Id,
            ct),
        ModerationHubTab.Reports => LoadMoreQueueAsync(
            ReportQueue,
            (page, token) => _adminGateway.ListReportsAsync(ReportStatus.Open, page, PageSize, token),
            dto => new ModerationReportGroupItemModel(dto, _utcNow()),
            item => item.Id,
            ct),
        _ => LoadMoreQueueAsync(
            LandlordQueue,
            (page, token) => _adminGateway.ListPendingLandlordsAsync(page, PageSize, token),
            dto => new PendingLandlordItemModel(dto, _utcNow()),
            item => item.Id,
            ct)
    };

    [RelayCommand]
    private async Task CallLandlordAsync(PendingLandlordItemModel? item)
    {
        if (item is null || !item.HasPhone || _deviceActions is null)
        {
            return;
        }

        await _deviceActions.DialPhoneAsync(item.PhoneNumber);
    }

    [RelayCommand]
    private async Task ApproveLandlordAsync(PendingLandlordItemModel? item, CancellationToken ct = default)
    {
        if (item is null || item.IsApproving || LandlordQueue.IsOffline || _isApprovingLandlord)
        {
            return;
        }

        if (_deviceActions is not null)
        {
            var confirmed = await _deviceActions.DisplayAlertAsync(
                L("AdminMod_Approve_ConfirmTitle"),
                string.Format(Culture, L("AdminMod_Approve_ConfirmMessage"), item.FullName),
                L("AdminMod_Approve"),
                L("AdminMod_Cancel"));

            if (!confirmed)
            {
                return;
            }
        }

        var generation = _generation;
        _isApprovingLandlord = true;
        item.IsApproving = true;

        try
        {
            await _adminGateway.ApproveLandlordAsync(item.Id, ct);
            if (generation != _generation)
            {
                return;
            }

            if (_deviceActions is not null)
            {
                await _deviceActions.DisplayToastAsync(L("AdminMod_Approve_Toast"));
            }

            LandlordQueue.Items.Remove(item);
            await LoadLandlordsAsync(generation, ct);
        }
        catch (OperationCanceledException)
        {
            // The page went away mid-approval; the next visit reloads the authoritative list.
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            if (generation != _generation)
            {
                return;
            }

            if (_deviceActions is not null)
            {
                await _deviceActions.DisplayToastAsync(L("AdminMod_Approve_NotFound"));
            }

            LandlordQueue.Items.Remove(item);
            await LoadLandlordsAsync(generation, ct);
        }
        catch (Exception ex)
        {
            if (generation != _generation)
            {
                return;
            }

            // Keep the row and the queue count; surface the error inside the tab without the Error state.
            var message = ErrorMessageMapper.Map(ex, AppResources.Culture);
            LandlordQueue.ErrorMessage = message;

            if (_deviceActions is not null)
            {
                await _deviceActions.DisplayToastAsync(message);
            }
        }
        finally
        {
            item.IsApproving = false;
            _isApprovingLandlord = false;
            NotifyState();
        }
    }

    [RelayCommand]
    private Task OpenListingReviewAsync(ModerationListingItemModel? item) =>
        item is null
            ? Task.CompletedTask
            : _navigation.GoToAsync(
                AppRoutes.AdminReview,
                new Dictionary<string, object> { ["roomId"] = item.Id });

    [RelayCommand]
    private Task OpenReportAsync(ModerationReportGroupItemModel? item) =>
        item is null
            ? Task.CompletedTask
            : _navigation.GoToAsync(
                AppRoutes.AdminReport,
                new Dictionary<string, object>
                {
                    ["roomId"] = item.RoomId,
                    ["reportId"] = item.Id
                });

    partial void OnSelectedTabChanged(ModerationHubTab value) => NotifyState();

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();

        var now = _utcNow();
        foreach (var item in LandlordQueue.Items)
        {
            item.RefreshLocalizedText(now);
        }

        foreach (var item in ListingQueue.Items)
        {
            item.RefreshLocalizedText(now);
        }

        foreach (var item in ChangeQueue.Items)
        {
            item.RefreshLocalizedText(now);
        }

        foreach (var item in ReportQueue.Items)
        {
            item.RefreshLocalizedText(now);
        }

        NotifyState();
    }

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentCulture;

    private static string L(string key) => AppResources.GetString(key);

    private static string FormatCount(int? count) =>
        count?.ToString(CultureInfo.CurrentCulture) ?? string.Empty;

    private string FormatTabAccessibility(string title, string badgeText) =>
        string.Format(
            Culture,
            L("AdminMod_Tab_AccessibilityFormat"),
            title,
            string.IsNullOrWhiteSpace(badgeText) ? "0" : badgeText);

    private static ViewState ResolveState<T>(ModerationTabState<T> queue)
        where T : class
    {
        if (queue.IsLoading)
        {
            return ViewState.Loading;
        }

        // A network failure is both IsOffline and HasError; offline wins so the tab offers "retry when back online".
        if (queue.IsOffline)
        {
            return ViewState.Offline;
        }

        if (queue.HasError)
        {
            return ViewState.Error;
        }

        return queue.Items.Count == 0 ? ViewState.Empty : ViewState.Content;
    }

    private static void ApplyQueueError<T>(ModerationTabState<T> queue, Exception exception)
        where T : class
    {
        queue.IsOffline = exception is ApiException { IsNetworkError: true };
        queue.HasError = true;
        queue.ErrorMessage = ErrorMessageMapper.Map(exception, AppResources.Culture);
    }

    private async Task LoadLandlordsAsync(int generation, CancellationToken ct)
    {
        var queue = LandlordQueue;
        BeginLoad(queue);

        try
        {
            var page = await _adminGateway.ListPendingLandlordsAsync(1, PageSize, ct);
            if (generation != _generation)
            {
                return;
            }

            var now = _utcNow();
            queue.Items.Clear();
            foreach (var dto in page.Items.OrderBy(dto => dto.CreatedAtUtc))
            {
                queue.Items.Add(new PendingLandlordItemModel(dto, now));
            }

            ApplyPage(queue, page);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (generation != _generation)
            {
                return;
            }

            ApplyQueueError(queue, ex);
        }
        finally
        {
            if (generation == _generation)
            {
                queue.IsLoading = false;
            }
        }
    }

    private async Task LoadListingQueueAsync(
        ModerationTabState<ModerationListingItemModel> queue,
        ModerationQueue apiQueue,
        int generation,
        CancellationToken ct)
    {
        BeginLoad(queue);

        try
        {
            var page = await _adminGateway.ListModerationRoomsAsync(apiQueue, 1, PageSize, ct);
            if (generation != _generation)
            {
                return;
            }

            var isReReview = apiQueue == ModerationQueue.Rereview;
            var now = _utcNow();
            queue.Items.Clear();
            foreach (var dto in page.Items.OrderBy(dto => isReReview ? dto.LastUpdatedAtUtc : dto.CreatedAtUtc))
            {
                queue.Items.Add(new ModerationListingItemModel(dto, isReReview, now));
            }

            ApplyPage(queue, page);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (generation != _generation)
            {
                return;
            }

            ApplyQueueError(queue, ex);
        }
        finally
        {
            if (generation == _generation)
            {
                queue.IsLoading = false;
            }
        }
    }

    private async Task LoadReportsAsync(int generation, CancellationToken ct)
    {
        var queue = ReportQueue;
        BeginLoad(queue);

        try
        {
            var page = await _adminGateway.ListReportsAsync(ReportStatus.Open, 1, PageSize, ct);
            if (generation != _generation)
            {
                return;
            }

            // D3: T12.1 may not ship the report API yet; a 200 here is the signal that it is available.
            IsReportsBackendUnavailable = false;

            var now = _utcNow();
            queue.Items.Clear();
            foreach (var dto in page.Items
                         .OrderByDescending(dto => dto.IsHighPriority)
                         .ThenByDescending(dto => dto.CreatedAtUtc))
            {
                queue.Items.Add(new ModerationReportGroupItemModel(dto, now));
            }

            ApplyPage(queue, page);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            if (generation != _generation)
            {
                return;
            }

            // Graceful degradation: the other three queues keep their data and this tab explains the gap.
            IsReportsBackendUnavailable = true;
            queue.Items.Clear();
            queue.TotalCount = null;
            queue.HasNextPage = false;
            queue.HasError = false;
            queue.IsOffline = false;
            queue.ErrorMessage = string.Empty;
        }
        catch (Exception ex)
        {
            if (generation != _generation)
            {
                return;
            }

            ApplyQueueError(queue, ex);
        }
        finally
        {
            if (generation == _generation)
            {
                queue.IsLoading = false;
            }
        }
    }

    private async Task LoadMoreQueueAsync<TDto, TItem>(
        ModerationTabState<TItem> queue,
        Func<int, CancellationToken, Task<PagedResult<TDto>>> fetch,
        Func<TDto, TItem> createItem,
        Func<TItem, string> idOf,
        CancellationToken ct)
        where TItem : class
    {
        if (queue.IsLoading || queue.IsLoadingMore || !queue.HasNextPage)
        {
            return;
        }

        var generation = _generation;
        queue.IsLoadingMore = true;
        queue.IsLoadMoreFailed = false;

        try
        {
            var page = await fetch(queue.CurrentPage + 1, ct);
            if (generation != _generation)
            {
                return;
            }

            var ids = queue.Items.Select(idOf).ToHashSet(StringComparer.Ordinal);
            foreach (var dto in page.Items)
            {
                var item = createItem(dto);
                if (ids.Add(idOf(item)))
                {
                    queue.Items.Add(item);
                }
            }

            ApplyPage(queue, page);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            if (generation == _generation)
            {
                queue.IsLoadMoreFailed = true;
            }
        }
        finally
        {
            if (generation == _generation)
            {
                queue.IsLoadingMore = false;
            }

            NotifyState();
        }
    }

    private static void BeginLoad<T>(ModerationTabState<T> queue)
        where T : class
    {
        queue.IsLoading = true;
        queue.HasError = false;
        queue.IsOffline = false;
        queue.ErrorMessage = string.Empty;
        queue.IsLoadingMore = false;
        queue.IsLoadMoreFailed = false;
    }

    private static void ApplyPage<TDto, TItem>(
        ModerationTabState<TItem> queue,
        PagedResult<TDto> page)
        where TItem : class
    {
        queue.CurrentPage = page.PageNumber;
        queue.TotalCount = page.TotalCount;
        queue.HasNextPage = page.HasNextPage;
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (!NavigationPolicy.CanAccess(_appSession.CurrentRole, AppRoutes.Moderation))
        {
            // IAppSession can raise on the thread pool (session expiry), so the clear is marshaled to the UI thread.
            _uiDispatcher.Post(ClearAllAdminData);
        }
    }

    private void ClearAllAdminData()
    {
        // Bumping the generation discards any loader still in flight for the previous admin session.
        _generation++;
        ResetQueue(LandlordQueue);
        ResetQueue(ListingQueue);
        ResetQueue(ChangeQueue);
        ResetQueue(ReportQueue);
        IsReportsBackendUnavailable = false;
        _initialized = false;
        SelectedTab = ModerationHubTab.Landlords;
        NotifyState();
    }

    private static void ResetQueue<T>(ModerationTabState<T> queue)
        where T : class
    {
        queue.Items.Clear();
        queue.IsLoading = false;
        queue.HasError = false;
        queue.IsOffline = false;
        queue.ErrorMessage = string.Empty;
        queue.CurrentPage = 0;
        queue.TotalCount = null;
        queue.HasNextPage = false;
        queue.IsLoadingMore = false;
        queue.IsLoadMoreFailed = false;
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(ActiveState));
        OnPropertyChanged(nameof(ActiveHasContent));
        OnPropertyChanged(nameof(ActiveErrorMessage));
        OnPropertyChanged(nameof(ActiveIsOffline));
        OnPropertyChanged(nameof(ActiveEmptyTitle));
        OnPropertyChanged(nameof(ActiveEmptyMessage));
        OnPropertyChanged(nameof(ActiveEmptyGlyph));
        OnPropertyChanged(nameof(ActiveHelpText));
        OnPropertyChanged(nameof(HasHighPriorityReports));
        OnPropertyChanged(nameof(HighPriorityBannerText));
        OnPropertyChanged(nameof(IsLandlordsTab));
        OnPropertyChanged(nameof(IsListingsTab));
        OnPropertyChanged(nameof(IsChangesTab));
        OnPropertyChanged(nameof(IsReportsTab));
        OnPropertyChanged(nameof(LandlordsBadgeText));
        OnPropertyChanged(nameof(ListingsBadgeText));
        OnPropertyChanged(nameof(ChangesBadgeText));
        OnPropertyChanged(nameof(ReportsBadgeText));
        OnPropertyChanged(nameof(LandlordsTabAccessibilityText));
        OnPropertyChanged(nameof(ListingsTabAccessibilityText));
        OnPropertyChanged(nameof(ChangesTabAccessibilityText));
        OnPropertyChanged(nameof(ReportsTabAccessibilityText));
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(AdminBadgeText));
        OnPropertyChanged(nameof(TabTitleLandlords));
        OnPropertyChanged(nameof(TabTitleListings));
        OnPropertyChanged(nameof(TabTitleChanges));
        OnPropertyChanged(nameof(TabTitleReports));
        OnPropertyChanged(nameof(RetryText));
        OnPropertyChanged(nameof(LoadMoreText));
        OnPropertyChanged(nameof(LoadMoreFailedText));
        OnPropertyChanged(nameof(LoadMoreDescription));
    }
}
