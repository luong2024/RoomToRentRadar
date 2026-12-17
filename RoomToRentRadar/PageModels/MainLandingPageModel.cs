using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Pages.Controls.Cards.Models;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Compare.Core;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;
using RoomToRentRadar.Services.Search.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

/// <summary>Keeps the singleton store from rooting the PageModel (US04 AC2/AC3, memory-leak guard).</summary>
internal sealed class WeakCriteriaSubscription
{
    private readonly WeakReference<MainLandingPageModel> _target;
    private readonly ISearchCriteriaStore _store;

    public WeakCriteriaSubscription(MainLandingPageModel target, ISearchCriteriaStore store)
    {
        _target = new WeakReference<MainLandingPageModel>(target);
        _store = store;
        _store.CriteriaChanged += OnCriteriaChanged;
    }

    private void OnCriteriaChanged(object? sender, RoomSearchCriteria criteria)
    {
        if (_target.TryGetTarget(out var target))
        {
            target.OnCriteriaChanged(criteria);
            return;
        }

        _store.CriteriaChanged -= OnCriteriaChanged;
    }
}

/// <summary>
/// SCR-HOME-01 Explore list (US01): verified rooms sorted by distance from the selected campus, loaded
/// 20 per page (BR-SRCH-05).
/// </summary>
public partial class MainLandingPageModel : BasePageModel
{
    private const int PageSize = 20;

    private readonly IRoomGateway _roomGateway;
    private readonly INavigationService _navigation;
    private readonly ISearchCriteriaStore _searchCriteriaStore;
    private readonly ISavedSearchDraftStore? _savedSearchDraftStore;
    private readonly IAppSession? _appSession;
    private readonly IFavouriteCoordinator? _favouriteCoordinator;
    private readonly INotificationBadgeService? _notificationBadgeService;
    private readonly ICompareTrayService? _compareTrayService;
    private readonly IDeviceActions? _deviceActions;
    private readonly ICachedRoomReader? _cachedRoomReader;

    // The loaded results, kept so cards can be rebuilt in another language (US15).
    private readonly List<RoomCardDto> _loadedRooms = [];
    private readonly HashSet<string> _loadedIds = new(StringComparer.Ordinal);

    // Criteria of the list on screen: further pages must belong to it even if a newer reload failed.
    private RoomSearchCriteria? _loadedCriteria;
    private int _loadedPage;
    private bool _hasMorePages;

    // Changes whenever the list is being replaced, so late results for the old list are dropped.
    private int _listVersion;

    public ObservableCollection<RoomCardDisplayModel> Rooms { get; } = [];

    public ObservableCollection<ActiveFilterChipModel> ActiveFilterChips { get; } = [];

    public ObservableCollection<ExploreQuickFilterItem> QuickFilters { get; } = [];

    [ObservableProperty]
    public partial int TotalRoomCount { get; set; }

    [ObservableProperty]
    public partial int ActiveFilterCount { get; set; }

    [ObservableProperty]
    public partial bool HasActiveFilters { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CampusChipDescription))]
    public partial string CampusName { get; set; } = "ICTU";

    /// <summary>Unread dot on the bell; stays off until notifications supply data (T07.3).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotificationsDescription))]
    public partial bool HasUnreadNotifications { get; set; }

    /// <summary>Rooms picked for comparison; the tray stays hidden until selection exists (T10.x).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCompareSelection))]
    [NotifyPropertyChangedFor(nameof(CompareCountText))]
    public partial int CompareCount { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingMore { get; set; }

    [ObservableProperty]
    public partial bool IsLoadMoreFailed { get; set; }

    public bool HasCompareSelection => CompareCount > 0;

    /// <summary>
    /// First load failed with nothing to show. The page draws this itself with a filled button: the shared
    /// error card's outline button is unreadable on a light surface.
    /// </summary>
    public bool IsLoadFailed => State == ViewState.Error && !HasContent;

    public bool IsBodyVisible => !IsLoadFailed;

    public string ExploreErrorTitleText => AppResources.GetString("Explore_Error_Title");
    public string ExploreEmptyTitleText => AppResources.GetString("Explore_Empty_Title");
    public string ExploreEmptyMessageText => AppResources.GetString("Explore_Empty_Message");
    public string ExploreEmptyActionText => AppResources.GetString("Explore_Empty_Action");

    public string FiltersButtonText => AppResources.GetString("Explore_FiltersButton");

    public string ClearAllText => AppResources.GetString("Explore_ClearAll");

    public string SortButtonDescription => AppResources.GetString("Explore_SortButtonDescription");

    public string FiltersButtonDescription => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("Explore_FiltersButtonDescription"),
        ActiveFilterCount);

    public string ResultCountText => TotalRoomCount == 1
        ? AppResources.GetString("Explore_RoomsCountSingular")
        : string.Format(
            CultureInfo.CurrentCulture,
            AppResources.GetString("Explore_RoomsCountPlural"),
            TotalRoomCount);

    public string VerifiedOnlySuffixText => AppResources.GetString("Explore_VerifiedOnlySuffix");

    public string NearText => AppResources.GetString("Explore_Near");

    public string CampusChipDescription => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("Explore_CampusChipDescription"),
        CampusName);

    public string NotificationsDescription => AppResources.GetString(
        HasUnreadNotifications ? "Explore_NotificationsUnreadDescription" : "Explore_NotificationsDescription");

    public string MapDescription => AppResources.GetString("Explore_MapDescription");

    public string SaveSearchText => AppResources.GetString("Explore_SaveSearch");

    public string CompareCountText => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.GetString("Explore_CompareCount"),
        CompareCount);

    public string CompareNowText => AppResources.GetString("Explore_CompareNow");

    public string LoadMoreErrorText => AppResources.GetString("Explore_LoadMoreError");

    public string RetryText => AppResources.GetString("State_Retry");

    public string CurrentSortLabel => _searchCriteriaStore.Current.EffectiveSort switch
    {
        "price_asc" => AppResources.GetString("Sort_PriceAsc_Short"),
        "price_desc" => AppResources.GetString("Sort_PriceDesc_Short"),
        "newest" => AppResources.GetString("Sort_Newest_Short"),
        _ => AppResources.GetString("Sort_Distance_Short")
    };

    public MainLandingPageModel(
        IRoomGateway roomGateway,
        INavigationService navigation,
        ISearchCriteriaStore? searchCriteriaStore = null,
        ISavedSearchDraftStore? savedSearchDraftStore = null,
        IAppSession? appSession = null,
        IFavouriteCoordinator? favouriteCoordinator = null,
        INotificationBadgeService? notificationBadgeService = null,
        ICompareTrayService? compareTrayService = null,
        IDeviceActions? deviceActions = null,
        ICachedRoomReader? cachedRoomReader = null)
    {
        _roomGateway = roomGateway ?? throw new ArgumentNullException(nameof(roomGateway));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _searchCriteriaStore = searchCriteriaStore ?? new SearchCriteriaStore();
        _savedSearchDraftStore = savedSearchDraftStore;
        _appSession = appSession;
        _favouriteCoordinator = favouriteCoordinator;
        _notificationBadgeService = notificationBadgeService;
        _compareTrayService = compareTrayService;
        _deviceActions = deviceActions;
        _cachedRoomReader = cachedRoomReader;
        if (_favouriteCoordinator is not null)
        {
            _ = new WeakFavouriteChangedSubscription<MainLandingPageModel>(
                this,
                _favouriteCoordinator,
                static (target, args) => target.OnCoordinatorFavouriteChanged(args));
        }

        if (_notificationBadgeService is not null)
        {
            _ = new WeakNotificationBadgeSubscription(this, _notificationBadgeService);
            HasUnreadNotifications = _notificationBadgeService.HasUnread;
        }

        if (_compareTrayService is not null)
        {
            _ = new WeakCompareTraySubscription<MainLandingPageModel>(
                this,
                _compareTrayService,
                static target => target.SyncCompareState());
            CompareCount = _compareTrayService.Count;
        }

        _ = new WeakCriteriaSubscription(this, _searchCriteriaStore);
        RefreshFilterState();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.PropertyName is nameof(State) or nameof(HasContent))
        {
            OnPropertyChanged(nameof(IsLoadFailed));
            OnPropertyChanged(nameof(IsBodyVisible));
        }
    }

    protected override void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(ExploreErrorTitleText));
        OnPropertyChanged(nameof(ExploreEmptyTitleText));
        OnPropertyChanged(nameof(ExploreEmptyMessageText));
        OnPropertyChanged(nameof(ExploreEmptyActionText));
        OnPropertyChanged(nameof(FiltersButtonText));
        OnPropertyChanged(nameof(ClearAllText));
        OnPropertyChanged(nameof(SortButtonDescription));
        OnPropertyChanged(nameof(FiltersButtonDescription));
        OnPropertyChanged(nameof(ResultCountText));
        OnPropertyChanged(nameof(VerifiedOnlySuffixText));
        OnPropertyChanged(nameof(CurrentSortLabel));
        OnPropertyChanged(nameof(NearText));
        OnPropertyChanged(nameof(CampusChipDescription));
        OnPropertyChanged(nameof(NotificationsDescription));
        OnPropertyChanged(nameof(MapDescription));
        OnPropertyChanged(nameof(SaveSearchText));
        OnPropertyChanged(nameof(CompareCountText));
        OnPropertyChanged(nameof(CompareNowText));
        OnPropertyChanged(nameof(LoadMoreErrorText));
        OnPropertyChanged(nameof(RetryText));
        RefreshFilterState();

        for (var index = 0; index < _loadedRooms.Count; index++)
        {
            Rooms[index] = ToCard(_loadedRooms[index]);
        }
    }

    /// <summary>
    /// Called whenever the screen appears. Coming back to an up-to-date list keeps it and its scroll
    /// position; criteria changes reload through the store.
    /// </summary>
    public async Task InitializeAsync()
    {
        _favouriteCoordinator?.ClearPendingSignInRoom();
        if (_notificationBadgeService is not null)
        {
            _ = _notificationBadgeService.RefreshUnreadCountAsync();
        }

        if (_compareTrayService is not null)
        {
            await _compareTrayService.EnsureLoadedAsync();
            SyncCompareState();
        }

        SyncBookmarkState();

        if (_savedSearchDraftStore?.ConsumeResumeAfterSignIn() == true)
        {
            if (_appSession?.CurrentRole is not null)
            {
                await _navigation.GoToAsync(AppRoutes.SavedSearches);
                return;
            }

            _savedSearchDraftStore.ConsumePendingDraft();
        }

        if (State == ViewState.Content && _searchCriteriaStore.Current.IsEquivalentTo(_loadedCriteria))
        {
            return;
        }

        await LoadWithCacheAsync();
    }

    [RelayCommand]
    private Task RefreshAsync() => RunAsync(LoadRoomsAsync, isRefresh: true);

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        // After a failure only the Retry button asks again, so scrolling cannot loop on an error.
        if (!_hasMorePages || IsLoadingMore || IsLoading || IsRefreshing || IsLoadMoreFailed
            || _loadedCriteria is null)
        {
            return;
        }

        var version = _listVersion;
        var pageNumber = _loadedPage + 1;
        IsLoadingMore = true;
        try
        {
            var page = await _roomGateway.SearchRoomsAsync(
                _loadedCriteria.ToRoomSearchRequest(pageNumber, PageSize));
            if (version == _listVersion)
            {
                Append(page, pageNumber);
            }
        }
        catch (Exception)
        {
            if (version == _listVersion)
            {
                IsLoadMoreFailed = true;
            }
        }
        finally
        {
            if (version == _listVersion)
            {
                IsLoadingMore = false;
            }
        }
    }

    [RelayCommand]
    private Task RetryLoadMoreAsync()
    {
        if (!IsLoadMoreFailed)
        {
            return Task.CompletedTask;
        }

        IsLoadMoreFailed = false;
        return LoadMoreAsync();
    }

    [RelayCommand]
    private Task ClearFiltersAsync()
    {
        var current = _searchCriteriaStore.Current;
        var cleared = _searchCriteriaStore.CreateClearedCriteria();
        _searchCriteriaStore.ClearFilters();

        // Reload explicitly only when nothing changed (no CriteriaChanged event fired).
        return current.IsEquivalentTo(cleared)
            ? RunAsync(LoadRoomsAsync)
            : Task.CompletedTask;
    }

    [RelayCommand]
    private Task OpenFiltersAsync() => _navigation.GoToAsync(AppRoutes.SearchFilters);

    [RelayCommand]
    private void RemoveFilterChip(ActiveFilterChipModel? chip)
    {
        if (chip is null)
            return;

        _searchCriteriaStore.RemoveChip(chip.Kind, chip.RoomType);
    }

    [RelayCommand]
    private void ToggleQuickFilter(ExploreQuickFilterItem? item)
    {
        if (item is null)
        {
            return;
        }

        var updated = ExploreQuickFilterBuilder.Toggle(_searchCriteriaStore.Current, item.Kind);
        _searchCriteriaStore.Apply(updated);
    }

    [RelayCommand]
    private void ApplySort(string? sortKey) => _searchCriteriaStore.SetSort(sortKey);

    /// <summary>Set by the page to show the native sort ActionSheet.</summary>
    public Func<Task>? SortSheetRequested { get; set; }

    [RelayCommand]
    private async Task OpenSortAsync()
    {
        if (SortSheetRequested is not null)
            await SortSheetRequested();
    }

    [RelayCommand]
    private async Task ViewRoomDetailsAsync(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        var route = $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(roomId)}";
        // The campus of the list on screen, so the detail measures from the same place as the card.
        var campusId = (_loadedCriteria ?? _searchCriteriaStore.Current).CampusId;
        if (!string.IsNullOrWhiteSpace(campusId))
        {
            route += $"&campusId={Uri.EscapeDataString(campusId)}";
        }

        await _navigation.GoToAsync(route);
    }

    [RelayCommand]
    private Task OpenCampusAsync() => _navigation.GoToAsync(AppRoutes.AccountCampus);

    [RelayCommand]
    private Task OpenNotificationsAsync() => OpenForSignedInUserAsync(AppRoutes.Notifications);

    [RelayCommand]
    private async Task SaveSearchAsync()
    {
        var criteria = _searchCriteriaStore.Current;
        var dto = SavedSearchHelper.ToSearchCriteriaDto(criteria, ICampusSelectionService.DefaultCampusId);
        var draft = new SavedSearchDraft(dto, criteria.CampusDisplayName, IsAreaSearch: false);

        if (await _navigation.RequireSignInAsync("//" + AppRoutes.Explore))
        {
            _savedSearchDraftStore?.SetPendingDraft(draft);
            await _navigation.GoToAsync(AppRoutes.SavedSearches);
            return;
        }

        _savedSearchDraftStore?.SetPendingDraft(draft, resumeAfterSignIn: true);
    }

    [RelayCommand]
    private Task OpenMapAsync() => _navigation.GoToTabAsync(AppRoutes.Map);

    public Task FlushPendingRemovalsAsync() =>
        _favouriteCoordinator?.FlushPendingRemovalsAsync() ?? Task.CompletedTask;

    [RelayCommand]
    private async Task ToggleBookmarkAsync(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId) || _favouriteCoordinator is null)
        {
            return;
        }

        var room = Rooms.FirstOrDefault(r => string.Equals(r.Id, roomId, StringComparison.Ordinal));
        if (room is null)
        {
            return;
        }

        var outcome = await _favouriteCoordinator.ToggleFavouriteAsync(room.Id, room.Title, room.IsBookmarked);
        if (outcome == FavouriteToggleOutcome.RequiresSignIn)
        {
            await _navigation.RequireSignInAsync("//" + AppRoutes.Explore);
        }
    }

    [RelayCommand]
    private async Task ToggleCompareAsync(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId) || _compareTrayService is null)
        {
            return;
        }

        var room = Rooms.FirstOrDefault(r => string.Equals(r.Id, roomId, StringComparison.Ordinal));
        if (room is null)
        {
            return;
        }

        await CompareTrayInteractionHelper.ToggleWithReplacePromptAsync(
            _compareTrayService, _deviceActions, room.Id, room.Title);
    }

    [RelayCommand]
    private Task OpenCompareAsync() => _navigation.GoToAsync(AppRoutes.Compare);

    // BR-AUTH-07: guests are asked to sign in first and come back to Explore.
    private async Task OpenForSignedInUserAsync(string route)
    {
        if (await _navigation.RequireSignInAsync("//" + AppRoutes.Explore))
        {
            await _navigation.GoToAsync(route);
        }
    }

    private async Task LoadWithCacheAsync()
    {
        var criteria = _searchCriteriaStore.Current;
        if (_loadedCriteria is not null && criteria.IsEquivalentTo(_loadedCriteria) && Rooms.Count > 0)
        {
            await RunAsync(LoadRoomsAsync, isRefresh: true, showSpinner: false);
            return;
        }

        var version = ++_listVersion;
        var request = criteria.ToRoomSearchRequest(pageNumber: 1, PageSize);
        var cachedPage = _cachedRoomReader is null
            ? null
            : await _cachedRoomReader.PeekFirstPageAsync(request);

        if (version != _listVersion || !criteria.IsEquivalentTo(_searchCriteriaStore.Current))
        {
            return;
        }

        if (cachedPage is not null)
        {
            ApplyPage(criteria, cachedPage, pageNumber: 1, isFromCache: true, trackFavourite: false);
            await RunAsync(LoadRoomsAsync, isRefresh: true, showSpinner: false);
            return;
        }

        // Switching criteria offline with no cached page must not keep cards from an unrelated query.
        ClearDisplayedRooms();
        await RunAsync(LoadRoomsAsync);
    }

    private async Task<bool> LoadRoomsAsync()
    {
        var version = ++_listVersion;
        IsLoadingMore = false;
        var criteria = _searchCriteriaStore.Current;

        var page = await _roomGateway.SearchRoomsAsync(criteria.ToRoomSearchRequest(pageNumber: 1, PageSize));
        if (version != _listVersion || !criteria.IsEquivalentTo(_searchCriteriaStore.Current))
        {
            return HasContent;
        }

        var trackStateDone = false;
        if (AreNonFavouriteCardsIdentical(criteria, page))
        {
            if (_favouriteCoordinator is not null)
            {
                foreach (var dto in page.Items)
                {
                    _favouriteCoordinator.TrackRoomState(dto.Id, dto.IsFavourite);
                }

                trackStateDone = true;
            }

            if (DoBookmarksMatch(page.Items))
            {
                _loadedCriteria = criteria;
                _loadedRooms.Clear();
                _loadedRooms.AddRange(page.Items);
                _loadedPage = 1;
                _hasMorePages = page.Items.Count > 0 && (long)PageSize < page.TotalCount;
                IsLoadingMore = false;
                IsLoadMoreFailed = false;
                return Rooms.Count > 0;
            }
        }

        ApplyPage(criteria, page, pageNumber: 1, isFromCache: false, trackFavourite: !trackStateDone);
        return Rooms.Count > 0;
    }

    private void ClearDisplayedRooms()
    {
        _loadedCriteria = null;
        _loadedRooms.Clear();
        _loadedIds.Clear();
        Rooms.Clear();
        _loadedPage = 0;
        _hasMorePages = false;
        TotalRoomCount = 0;
        IsLoadingMore = false;
        IsLoadMoreFailed = false;
        HasContent = false;
    }

    private void ApplyPage(
        RoomSearchCriteria criteria,
        PagedResult<RoomCardDto> page,
        int pageNumber,
        bool isFromCache,
        bool trackFavourite)
    {
        _loadedCriteria = criteria;
        _loadedRooms.Clear();
        _loadedIds.Clear();
        Rooms.Clear();
        IsLoadingMore = false;
        IsLoadMoreFailed = false;
        Append(page, pageNumber, trackFavourite, allowPaging: !isFromCache);
        HasContent = Rooms.Count > 0;
        if (isFromCache)
        {
            IsLoading = false;
            State = Rooms.Count > 0 ? ViewState.Content : ViewState.Empty;
        }
    }

    private bool AreNonFavouriteCardsIdentical(RoomSearchCriteria criteria, PagedResult<RoomCardDto> page)
    {
        if (_loadedCriteria is null
            || !criteria.IsEquivalentTo(_loadedCriteria)
            || TotalRoomCount != page.TotalCount
            || _loadedRooms.Count != page.Items.Count
            || Rooms.Count != page.Items.Count)
        {
            return false;
        }

        var currentCampus = criteria.CampusDisplayName;
        var currentCulture = AppResources.Culture?.Name ?? string.Empty;

        for (var i = 0; i < page.Items.Count; i++)
        {
            var fresh = page.Items[i];
            if ((_loadedRooms[i] with { IsFavourite = false }) != (fresh with { IsFavourite = false })
                || !string.Equals(Rooms[i].CampusName, currentCampus, StringComparison.Ordinal)
                || !string.Equals(Rooms[i].Language, currentCulture, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private bool DoBookmarksMatch(IReadOnlyList<RoomCardDto> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var fresh = items[i];
            var expectedBookmarked = _favouriteCoordinator?.IsFavourite(fresh.Id) ?? fresh.IsFavourite;
            if (Rooms[i].IsBookmarked != expectedBookmarked)
            {
                return false;
            }
        }

        return true;
    }

    private void Append(PagedResult<RoomCardDto> page, int pageNumber, bool trackFavourite = true, bool allowPaging = true)
    {
        foreach (var dto in page.Items)
        {
            // Listings can move between pages while scrolling; show each room once.
            if (_loadedIds.Add(dto.Id))
            {
                _loadedRooms.Add(dto);
                Rooms.Add(ToCard(dto, trackFavourite));
            }
        }

        _loadedPage = pageNumber;
        _hasMorePages = allowPaging && page.Items.Count > 0 && (long)pageNumber * PageSize < page.TotalCount;
        TotalRoomCount = page.TotalCount;
    }

    private RoomCardDisplayModel ToCard(RoomCardDto dto, bool trackFavourite = true)
    {
        if (trackFavourite)
        {
            _favouriteCoordinator?.TrackRoomState(dto.Id, dto.IsFavourite);
        }

        var isBookmarked = _favouriteCoordinator?.IsFavourite(dto.Id) ?? dto.IsFavourite;

        return new()
        {
            Id = dto.Id,
            Title = dto.Title,
            PricePerMonth = dto.MonthlyRentVnd,
            AreaSquareMeters = dto.AreaM2,
            DistanceMeters = dto.DistanceKm * 1000,
            ThumbnailUrl = dto.CoverThumbUrl ?? string.Empty,
            IsVerified = dto.IsVerified,
            IsBookmarked = isBookmarked,
            IsInCompare = _compareTrayService?.Contains(dto.Id) ?? false,
            RoomType = dto.RoomType,
            Furnishing = dto.Furnishing,
            AverageRating = dto.AverageRating,
            TotalReviews = dto.ReviewCount,
            CampusName = _loadedCriteria?.CampusDisplayName ?? CampusName,
            Language = AppResources.Culture?.Name ?? string.Empty
        };
    }

    private void OnCoordinatorFavouriteChanged(FavouriteChangedEventArgs e)
    {
        for (var i = 0; i < _loadedRooms.Count; i++)
        {
            if (string.Equals(_loadedRooms[i].Id, e.RoomId, StringComparison.Ordinal))
            {
                _loadedRooms[i] = _loadedRooms[i] with { IsFavourite = e.IsFavourite };
                break;
            }
        }

        for (var i = 0; i < Rooms.Count; i++)
        {
            if (string.Equals(Rooms[i].Id, e.RoomId, StringComparison.Ordinal))
            {
                Rooms[i] = Rooms[i] with { IsBookmarked = e.IsFavourite };
                break;
            }
        }
    }

    private void SyncBookmarkState()
    {
        if (_favouriteCoordinator is null)
        {
            return;
        }

        for (var i = 0; i < Rooms.Count; i++)
        {
            var isBookmarked = _favouriteCoordinator.IsFavourite(Rooms[i].Id);
            if (Rooms[i].IsBookmarked != isBookmarked)
            {
                Rooms[i] = Rooms[i] with { IsBookmarked = isBookmarked };
            }
        }
    }

    private void SyncCompareState()
    {
        if (_compareTrayService is null)
        {
            return;
        }

        CompareCount = _compareTrayService.Count;
        for (var i = 0; i < Rooms.Count; i++)
        {
            var isInCompare = _compareTrayService.Contains(Rooms[i].Id);
            if (Rooms[i].IsInCompare != isInCompare)
            {
                Rooms[i] = Rooms[i] with { IsInCompare = isInCompare };
            }
        }
    }

    internal void OnCriteriaChanged(RoomSearchCriteria criteria)
    {
        RefreshFilterState();
        _ = LoadWithCacheAsync();
    }

    private void RefreshFilterState()
    {
        var criteria = _searchCriteriaStore.Current;
        ActiveFilterCount = criteria.ActiveFilterCount;
        HasActiveFilters = criteria.HasActiveFilters;
        CampusName = criteria.CampusDisplayName;

        ActiveFilterChips.Clear();
        foreach (var chip in ActiveFilterChipBuilder.Build(criteria))
            ActiveFilterChips.Add(chip);

        QuickFilters.Clear();
        foreach (var quickFilter in ExploreQuickFilterBuilder.Build(criteria))
            QuickFilters.Add(quickFilter);

        OnPropertyChanged(nameof(CurrentSortLabel));
    }

    partial void OnActiveFilterCountChanged(int value) =>
        OnPropertyChanged(nameof(FiltersButtonDescription));

    partial void OnTotalRoomCountChanged(int value) =>
        OnPropertyChanged(nameof(ResultCountText));

    internal void OnUnreadCountChanged() =>
        HasUnreadNotifications = _notificationBadgeService?.HasUnread ?? false;

    private sealed class WeakNotificationBadgeSubscription
    {
        private readonly WeakReference<MainLandingPageModel> _target;
        private readonly INotificationBadgeService _service;

        public WeakNotificationBadgeSubscription(MainLandingPageModel target, INotificationBadgeService service)
        {
            _target = new WeakReference<MainLandingPageModel>(target);
            _service = service;
            _service.UnreadCountChanged += OnUnreadCountChanged;
        }

        private void OnUnreadCountChanged(object? sender, EventArgs e)
        {
            if (_target.TryGetTarget(out var target))
            {
                target.OnUnreadCountChanged();
                return;
            }

            _service.UnreadCountChanged -= OnUnreadCountChanged;
        }
    }
}
