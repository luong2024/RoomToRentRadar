using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadar.ViewModels.RoomListings;

/// <summary>
/// Manages presentation state, sorting, pull-to-refresh, and infinite scroll pagination
/// for the room listings screen.
/// </summary>
public partial class RoomListingsViewModel : SearchRoomsViewModel
#if ANDROID || IOS || MACCATALYST || WINDOWS
    , IQueryAttributable
#endif
{
    private const string AmenityFilterPrefix = "Amenity_";

    public const int DefaultPageSize = 6;

    private readonly record struct SessionIdentity(bool IsAuthenticated, long Epoch, Guid? UserId);

    private readonly IRoomListingsService _roomListingsService;
    private readonly IErrorHandler _errorHandler;
    private readonly IAuthenticationSessionService _sessionService;
    private readonly IFavoriteFeedbackService _favoriteFeedbackService;
    private readonly IFavouritesCoordinator _favouritesCoordinator;
    private readonly FavouritesListStore _favouritesListStore;
    private readonly FavouritesCache _favoritesCache;
    private readonly INavigationService _navigationService;
    private readonly IExploreRefreshNotifier? _exploreRefreshNotifier;
    private readonly List<RoomListItemModel> _exploreSnapshot = [];
    private CancellationTokenSource? _paginationCts;
    private SessionIdentity _sessionIdentity;
    private string? _lastErrorResourceKey;
    private string _exploreErrorMessage = string.Empty;
    private bool _isInitialized;
    private bool _isLoadingMore;
    private bool _isRefreshingExplore;
    private bool _isRefreshingFavorites;
    private bool _suppressAutoSortReload;
    private bool _openFavoritesOnAppearing;

    [ObservableProperty]
    public partial bool IsLandlord { get; set; }

    public bool CanViewDepositNotifications
    {
        get
        {
            var role = _sessionService.CurrentUser?.Role;
            return _sessionService.IsAuthenticated &&
                (string.Equals(role, UserRoleConstants.Student, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(role, UserRoleConstants.Landlord, StringComparison.OrdinalIgnoreCase));
        }
    }

    public RoomListingsViewModel(
        IRoomListingsService roomListingsService,
        IErrorHandler errorHandler,
        INavigationService navigationService,
        IAuthenticationSessionService sessionService,
        IFavoriteFeedbackService favoriteFeedbackService,
        IFavouritesCoordinator favouritesCoordinator,
        FavouritesListStore favouritesListStore,
        IExploreRefreshNotifier? exploreRefreshNotifier = null)
        : base(roomListingsService)
    {
        ArgumentNullException.ThrowIfNull(roomListingsService);
        ArgumentNullException.ThrowIfNull(errorHandler);
        ArgumentNullException.ThrowIfNull(navigationService);

        _roomListingsService = roomListingsService;
        _errorHandler = errorHandler;
        _navigationService = navigationService;
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _favoriteFeedbackService = favoriteFeedbackService ?? throw new ArgumentNullException(nameof(favoriteFeedbackService));
        _favouritesCoordinator = favouritesCoordinator ?? throw new ArgumentNullException(nameof(favouritesCoordinator));
        _favouritesListStore = favouritesListStore ?? throw new ArgumentNullException(nameof(favouritesListStore));
        _favoritesCache = favouritesListStore.Cache;
        _exploreRefreshNotifier = exploreRefreshNotifier;
        SortOptions = RoomSortOptionItem.CreateDefaults();
        PrimarySortOptions = SortOptions
            .Where(o => o.Category == RoomSortCategory.Primary)
            .ToArray();
        PriceSortOptions = SortOptions
            .Where(o => o.Category == RoomSortCategory.Price)
            .ToArray();
        SelectedSortOptionItem = SortOptions[0];
        Rooms.CollectionChanged += (_, _) => NotifyStateProperties();

        // Initial unfiltered state
        FilterMinPriceText = string.Empty;
        FilterMaxPriceText = string.Empty;
        MinPrice = null;
        MaxPrice = null;
        SelectedRoomType = "all";
        SelectedPricePreset = string.Empty;

        UpdateLocalizedStrings();
        var weakViewModel = new WeakReference<RoomListingsViewModel>(this);
        PropertyChangedEventHandler? localizationHandler = null;
        localizationHandler = (sender, args) =>
        {
            if (weakViewModel.TryGetTarget(out var viewModel))
            {
                viewModel.UpdateLocalizedStrings();
            }
            else
            {
                LocalizationResourceManager.Instance.PropertyChanged -= localizationHandler;
            }
        };
        LocalizationResourceManager.Instance.PropertyChanged += localizationHandler;

        UpdateLandlordStatus();
        _sessionIdentity = CaptureSessionIdentity(_sessionService.CurrentUser);
        var sessionSource = _sessionService;
        EventHandler<AuthUser?>? sessionHandler = null;
        sessionHandler = (sender, user) =>
        {
            if (weakViewModel.TryGetTarget(out var viewModel))
            {
                viewModel.OnCurrentUserChanged(sender, user);
            }
            else
            {
                sessionSource.CurrentUserChanged -= sessionHandler;
            }
        };
        sessionSource.CurrentUserChanged += sessionHandler;
    }

    private void OnCurrentUserChanged(object? sender, AuthUser? user)
    {
        IsLandlord = string.Equals(user?.Role, UserRoleConstants.Landlord, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(user?.Role, UserRoleConstants.Admin, StringComparison.OrdinalIgnoreCase);

        OnPropertyChanged(nameof(CanViewDepositNotifications));
        var currentSession = CaptureSessionIdentity(user);
        if (currentSession == _sessionIdentity)
        {
            return;
        }

        _sessionIdentity = currentSession;
        _favouritesListStore.Reset();
        IsLoadingFavorites = false;
        FavoriteErrorMessage = string.Empty;
        foreach (var room in _exploreSnapshot)
        {
            room.IsFavorite = false;
            room.IsFavoriteBusy = false;
        }
        if (IsFavoritesTabSelected)
        {
            Rooms.Clear();
        }
        OnPropertyChanged(nameof(FavoriteCount));
        OnPropertyChanged(nameof(FavoriteTabText));
        OnPropertyChanged(nameof(HasFavorites));
    }

    private SessionIdentity CaptureSessionIdentity(AuthUser? user) =>
        new(_sessionService.IsAuthenticated, _sessionService.SessionEpoch, user?.Id);

    private void UpdateLandlordStatus()
    {
        var currentUser = _sessionService.CurrentUser;
        IsLandlord = string.Equals(currentUser?.Role, UserRoleConstants.Landlord, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(currentUser?.Role, UserRoleConstants.Admin, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateLocalizedStrings()
    {
        Title = LocalizationResourceManager.Instance["Title_ExploreRooms"];
        OnPropertyChanged(nameof(FavoriteTabText));

        if (HasError && !string.IsNullOrEmpty(_lastErrorResourceKey))
        {
            ExploreErrorMessage = LocalizationResourceManager.Instance[_lastErrorResourceKey];
            if (IsExploreTabSelected && Rooms.Count == 0)
            {
                EmptyStateMessage = ErrorMessage;
            }
        }
        else if (IsExploreTabSelected && Rooms.Count == 0)
        {
            EmptyStateMessage = LocalizationResourceManager.Instance["Empty_NoRooms"];
        }

        foreach (var option in SortOptions)
        {
            option.UpdateDisplayName();
        }

        OnPropertyChanged(nameof(PriceSortLabel));
        OnPropertyChanged(nameof(ResultSummaryText));
        OnPropertyChanged(nameof(ActiveFilterSummary));
        OnPropertyChanged(nameof(FilterShowResultsText));
    }

    public ObservableCollection<RoomListItemModel> Rooms { get; } = [];

    public IReadOnlyList<RoomSortOptionItem> SortOptions { get; }

    public IReadOnlyList<RoomSortOptionItem> PrimarySortOptions { get; }

    public IReadOnlyList<RoomSortOptionItem> PriceSortOptions { get; }

    public int PageSize { get; init; } = DefaultPageSize;

    [ObservableProperty]
    public partial string Title { get; set; } = "Explore Rooms";

    [ObservableProperty]
    public partial RoomSortOptionItem SelectedSortOptionItem { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool HasError { get; set; }

    private string ExploreErrorMessage
    {
        get => _exploreErrorMessage;
        set => SetProperty(ref _exploreErrorMessage, value, nameof(ErrorMessage));
    }

    private readonly record struct TabPresentationState(
        string ErrorMessage,
        bool IsLoading,
        bool HasError,
        bool CanShowEmpty,
        bool CanShowContent,
        bool IsRefreshing);

    private TabPresentationState CurrentTabPresentation
    {
        get
        {
            var canShowEmpty = SelectedBottomTab switch
            {
                AppRoutes.FavoritesTab => !IsLoadingFavorites && string.IsNullOrEmpty(FavoriteErrorMessage),
                AppRoutes.ExploreTab => !IsLoading && !HasError && HasCompletedInitialLoad,
                _ => HasCompletedInitialLoad
            };

            if (IsFavoritesTabSelected)
            {
                return new(FavoriteErrorMessage, IsLoadingFavorites,
                    !IsLoadingFavorites && !string.IsNullOrEmpty(FavoriteErrorMessage),
                    canShowEmpty, true, _isRefreshingFavorites);
            }

            if (IsExploreTabSelected)
            {
                return new(ExploreErrorMessage, IsLoading,
                    !IsLoading && HasError,
                    canShowEmpty, !IsLoading && !HasError, _isRefreshingExplore);
            }

            return new(ExploreErrorMessage, false, false, canShowEmpty, false, false);
        }
    }

    public string ErrorMessage => CurrentTabPresentation.ErrorMessage;

    [ObservableProperty]
    public partial bool HasCompletedInitialLoad { get; set; }

    public bool ShowLoadingState => Rooms.Count == 0 && CurrentTabPresentation.IsLoading;

    public bool ShowErrorState => Rooms.Count == 0 && CurrentTabPresentation.HasError;

    public bool ShowEmptyState => Rooms.Count == 0 && CurrentTabPresentation.CanShowEmpty;

    public bool ShowContentState => Rooms.Count > 0 && CurrentTabPresentation.CanShowContent;

    public bool IsRefreshing
    {
        get => CurrentTabPresentation.IsRefreshing;
        set
        {
            if (IsFavoritesTabSelected)
            {
                SetProperty(ref _isRefreshingFavorites, value);
            }
            else if (IsExploreTabSelected)
            {
                SetProperty(ref _isRefreshingExplore, value);
            }
        }
    }

    public bool IsLoadingMore
    {
        get => IsExploreTabSelected && _isLoadingMore;
        private set => SetProperty(ref _isLoadingMore, value);
    }

    [ObservableProperty]
    public partial bool HasMoreItems { get; set; } = true;

    [ObservableProperty]
    public partial int CurrentPage { get; set; }

    [ObservableProperty]
    public partial int TotalCount { get; set; }

    [ObservableProperty]
    public partial string EmptyStateMessage { get; set; } = "No matching rooms found.";

    [ObservableProperty]
    public partial bool IsLoadingFavorites { get; set; }

    [ObservableProperty]
    public partial string FavoriteErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsPriceMenuOpen { get; set; }

    protected override void OnFilterPanelOpenStateChanged(bool isOpen)
    {
        if (IsPriceMenuOpen != isOpen)
        {
            IsPriceMenuOpen = isOpen;
        }
    }

    partial void OnIsPriceMenuOpenChanged(bool value)
    {
        if (IsFilterPanelOpen != value)
        {
            IsFilterPanelOpen = value;
        }
    }

    [ObservableProperty]
    public partial bool IsAmenityAirConSelected { get; set; }

    [ObservableProperty]
    public partial bool IsAmenityWifiSelected { get; set; }

    [ObservableProperty]
    public partial bool IsAmenityParkingSelected { get; set; }

    [ObservableProperty]
    public partial bool IsAmenityBathroomSelected { get; set; }

    [ObservableProperty]
    public partial bool IsAmenityWashingSelected { get; set; }

    [ObservableProperty]
    public partial bool IsAmenityKitchenSelected { get; set; }

    public string FilterShowResultsText =>
        string.Format(
            LocalizationResourceManager.Instance.CurrentCulture,
            LocalizationResourceManager.Instance["Filter_ShowResults_Format"],
            TotalCount);

    [ObservableProperty]
    public partial string SelectedBottomTab { get; set; } = AppRoutes.ExploreTab;

    public bool IsExploreTabSelected =>
        string.Equals(SelectedBottomTab, AppRoutes.ExploreTab, StringComparison.OrdinalIgnoreCase);

    public bool IsFavoritesTabSelected =>
        string.Equals(SelectedBottomTab, AppRoutes.FavoritesTab, StringComparison.OrdinalIgnoreCase);

    public int FavoriteCount => _favoritesCache.Count;

    public string FavoriteTabText => string.Format(
        LocalizationResourceManager.Instance.CurrentCulture,
        LocalizationResourceManager.Instance["Favorite_TabCount_Format"],
        FavoriteCount);

    public bool HasFavorites => FavoriteCount > 0;

    public bool IsPriceSortSelected =>
        SelectedSortOptionItem.Category == RoomSortCategory.Price;

    public string PriceSortLabel =>
        IsPriceSortSelected ? SelectedSortOptionItem.DisplayName : LocalizationResourceManager.Instance["Sort_Price"];

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);

    public string ActiveFilterSummary =>
        string.Format(
            LocalizationResourceManager.Instance.CurrentCulture,
            LocalizationResourceManager.Instance["Filter_Active_Format"],
            SearchQuery);

    public string ResultSummaryText =>
        HasSearchQuery
            ? string.Format(
                LocalizationResourceManager.Instance.CurrentCulture,
                LocalizationResourceManager.Instance["Result_Summary_WithSearch"],
                TotalCount,
                SearchQuery.Trim())
            : TotalCount > 0
                ? string.Format(
                    LocalizationResourceManager.Instance.CurrentCulture,
                    LocalizationResourceManager.Instance["Result_Summary_Format"],
                    TotalCount)
                : HasCompletedInitialLoad
                    ? string.Format(
                        LocalizationResourceManager.Instance.CurrentCulture,
                        LocalizationResourceManager.Instance["Result_Summary_Format"],
                        0)
                    : LocalizationResourceManager.Instance["Result_Summary_Updating"];

    partial void OnIsLoadingChanged(bool value) => NotifyStateProperties();

    partial void OnIsLoadingFavoritesChanged(bool value) => NotifyStateProperties();

    partial void OnFavoriteErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(ErrorMessage));
        NotifyStateProperties();
    }

    partial void OnHasErrorChanged(bool value) => NotifyStateProperties();

    partial void OnHasCompletedInitialLoadChanged(bool value)
    {
        NotifyStateProperties();
        OnPropertyChanged(nameof(ResultSummaryText));
    }

    private void NotifyStateProperties()
    {
        OnPropertyChanged(nameof(ShowLoadingState));
        OnPropertyChanged(nameof(ShowErrorState));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowContentState));
    }

    partial void OnSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchQuery));
        OnPropertyChanged(nameof(ResultSummaryText));
        OnPropertyChanged(nameof(ActiveFilterSummary));
    }

    partial void OnTotalCountChanged(int value)
    {
        TotalResultCount = value;
        OnPropertyChanged(nameof(ResultSummaryText));
        OnPropertyChanged(nameof(FilterShowResultsText));
    }

    partial void OnSelectedBottomTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsExploreTabSelected));
        OnPropertyChanged(nameof(IsFavoritesTabSelected));
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(IsLoadingMore));
        OnPropertyChanged(nameof(IsRefreshing));
        NotifyStateProperties();
    }

    partial void OnSelectedSortOptionItemChanged(RoomSortOptionItem value)
    {
        foreach (var option in SortOptions)
        {
            option.IsSelected = ReferenceEquals(option, value);
        }

        OnPropertyChanged(nameof(IsPriceSortSelected));
        OnPropertyChanged(nameof(PriceSortLabel));

        if (!_isInitialized || value is null || _suppressAutoSortReload)
        {
            return;
        }

        _ = LoadFirstPageAsync(isPullToRefresh: false);
    }

    [RelayCommand]
    public async Task SelectSortAsync(RoomSortOptionItem? option)
    {
        IsPriceMenuOpen = false;

        if (option is null || ReferenceEquals(SelectedSortOptionItem, option))
        {
            return;
        }

        _suppressAutoSortReload = true;
        try
        {
            SelectedSortOptionItem = option;
        }
        finally
        {
            _suppressAutoSortReload = false;
        }

        if (_isInitialized)
        {
            await LoadFirstPageAsync(isPullToRefresh: false);
        }
    }

    [RelayCommand]
    public void TogglePriceMenu()
    {
        IsFilterPanelOpen = !IsFilterPanelOpen;
        IsPriceMenuOpen = IsFilterPanelOpen;
    }

    [RelayCommand]
    public void ClosePriceMenu()
    {
        IsFilterPanelOpen = false;
        IsPriceMenuOpen = false;
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    public async Task ToggleFavorite(RoomListItemModel? room)
    {
        if (room is null || _favoritesCache.IsMutationInFlight(room.Id) || _favouritesCoordinator.IsMutationInFlight(room.Id))
        {
            return;
        }

        if (!_sessionService.IsAuthenticated)
        {
            FavoriteErrorMessage = LocalizationResourceManager.Instance["Favorite_SignIn"];
            await ShowFavoriteMessageAsync(FavoriteErrorMessage);
            return;
        }

        var session = _favouritesCoordinator.CaptureSession();
        var wasFavorite = room.IsFavorite;
        SetFavoriteMutationInFlight(room, true);
        FavoriteErrorMessage = string.Empty;
        try
        {
            if (wasFavorite)
            {
                var removedRoom = _favoritesCache.GetOrDefault(room.Id, room);
                if (!await _favouritesCoordinator.SetFavouriteAsync(room.Id, false, session))
                {
                    return;
                }

                removedRoom = _favoritesCache.GetOrDefault(room.Id, removedRoom);
                ApplyFavoriteState(room, false);
                if (session.UserId is Guid)
                {
                    await ShowUndoSnackbarAsync(removedRoom, session);
                }
            }
            else
            {
                if (await _favouritesCoordinator.SetFavouriteAsync(room.Id, true, session))
                {
                    ApplyFavoriteState(room, true);
                }
            }
        }
        catch (Exception ex)
        {
            FavoriteErrorMessage = LocalizationResourceManager.Instance["Favorite_UpdateError"];
            await ShowFavoriteMessageAsync(FavoriteErrorMessage);
            _errorHandler.HandleError(ex);
        }
        finally
        {
            if (_favouritesCoordinator.IsCurrentSession(session))
            {
                SetFavoriteMutationInFlight(room, false);
            }
        }
    }

    [RelayCommand]
    public Task ToggleQuickFilterAsync(string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return Task.CompletedTask;
        }

        var trimmed = keyword.Trim();
        if (string.Equals(SearchQuery?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return ClearSearchAsync();
        }

        return ApplySearchAsync(trimmed);
    }

    [RelayCommand]
    public async Task SelectBottomTab(string? tabKey)
    {
        var normalized = string.IsNullOrWhiteSpace(tabKey) ? AppRoutes.ExploreTab : tabKey.Trim().ToLowerInvariant();
        if (normalized == AppRoutes.ExploreTab)
        {
            SelectExploreTab();
            return;
        }

        if (normalized != AppRoutes.FavoritesTab || IsFavoritesTabSelected)
        {
            return;
        }

        IsPriceMenuOpen = false;
        SelectedBottomTab = AppRoutes.FavoritesTab;
        Rooms.Clear();
        await LoadFavoritesAsync();
        if (IsFavoritesTabSelected)
        {
            PopulateFavoritesTab();
        }
    }

    private void SelectExploreTab()
    {
        if (IsExploreTabSelected)
        {
            return;
        }

        IsPriceMenuOpen = false;
        SelectedBottomTab = AppRoutes.ExploreTab;
        PopulateExploreTab();
    }

    public async Task RefreshFavoritesAsync()
    {
        if (_sessionService.IsAuthenticated)
        {
            await LoadFavoritesAsync(forceRefresh: true);
            if (IsFavoritesTabSelected)
            {
                PopulateFavoritesTab();
            }
        }
    }

    private async Task LoadFavoritesAsync(bool forceRefresh = false)
    {
        var joinedInFlightRequest = _favouritesListStore.IsLoading;
        var loadTask = _favouritesListStore.LoadAsync(forceRefresh);
        if (_favouritesListStore.IsLoading)
        {
            IsLoadingFavorites = true;
            FavoriteErrorMessage = string.Empty;
        }

        var result = await loadTask;
        IsLoadingFavorites = _favouritesListStore.IsLoading;
        if (joinedInFlightRequest)
        {
            return;
        }
        if (result.Loaded)
        {
            foreach (var room in _exploreSnapshot)
            {
                ApplyCachedFavoriteState(room);
            }
            FavoriteErrorMessage = string.Empty;
            OnPropertyChanged(nameof(FavoriteCount));
            OnPropertyChanged(nameof(FavoriteTabText));
            OnPropertyChanged(nameof(HasFavorites));
        }
        else if (result.Error is { } error)
        {
            FavoriteErrorMessage = LocalizationResourceManager.Instance["Favorite_LoadError"];
            _errorHandler.HandleError(error);
        }
    }

    private void PopulateExploreTab()
    {
        Rooms.Clear();
        foreach (var room in _exploreSnapshot)
        {
            Rooms.Add(room);
        }
        EmptyStateMessage = Rooms.Count == 0
            ? HasError ? ExploreErrorMessage : LocalizationResourceManager.Instance["Empty_NoRooms"]
            : string.Empty;
    }

    private void PopulateFavoritesTab()
    {
        Rooms.Clear();
        foreach (var favourite in _favoritesCache.Rooms)
        {
            Rooms.Add(favourite);
        }
        EmptyStateMessage = Rooms.Count == 0
            ? LocalizationResourceManager.Instance["Favorite_Empty"]
            : string.Empty;
    }

    private void ApplyFavoriteState(RoomListItemModel room, bool isFavorite)
    {
        var cachedRoom = _favoritesCache.Apply(room, isFavorite);
        foreach (var exploreRoom in _exploreSnapshot.Where(item => item.Id == room.Id))
        {
            exploreRoom.IsFavorite = isFavorite;
        }

        if (isFavorite)
        {
            if (IsFavoritesTabSelected && !Rooms.Any(item => item.Id == room.Id))
            {
                Rooms.Add(cachedRoom);
                EmptyStateMessage = string.Empty;
            }
        }
        else
        {
            if (IsFavoritesTabSelected && Rooms.FirstOrDefault(item => item.Id == room.Id) is { } displayedRoom)
            {
                Rooms.Remove(displayedRoom);
                EmptyStateMessage = Rooms.Count == 0
                    ? LocalizationResourceManager.Instance["Favorite_Empty"]
                    : string.Empty;
            }
        }
        OnPropertyChanged(nameof(FavoriteCount));
        OnPropertyChanged(nameof(FavoriteTabText));
        OnPropertyChanged(nameof(HasFavorites));
    }

    private void SetFavoriteMutationInFlight(RoomListItemModel room, bool isBusy)
    {
        _favoritesCache.SetBusy(room, isBusy);
        foreach (var exploreRoom in _exploreSnapshot.Where(item => item.Id == room.Id))
        {
            exploreRoom.IsFavoriteBusy = isBusy;
        }
    }

    private async Task ShowUndoSnackbarAsync(RoomListItemModel room, FavouriteSessionStamp session)
    {
        await _favoriteFeedbackService.ShowUndoAsync(
            string.Format(LocalizationResourceManager.Instance.CurrentCulture,
                LocalizationResourceManager.Instance["Favorite_Removed_Format"], room.Title),
            LocalizationResourceManager.Instance["Favorite_Undo"],
            () => RestoreFavouriteAsync(room, session));
    }

    private async Task RestoreFavouriteAsync(RoomListItemModel room, FavouriteSessionStamp session)
    {
        if (!_favouritesCoordinator.IsCurrentSession(session) || _favoritesCache.IsMutationInFlight(room.Id) || _favouritesCoordinator.IsMutationInFlight(room.Id))
        {
            return;
        }
        SetFavoriteMutationInFlight(room, true);
        try
        {
            if (!await _favouritesCoordinator.SetFavouriteAsync(room.Id, true, session))
            {
                return;
            }

            ApplyFavoriteState(room, true);
            await ShowFavoriteMessageAsync(string.Format(LocalizationResourceManager.Instance.CurrentCulture,
                LocalizationResourceManager.Instance["Favorite_Restored_Format"], room.Title));
        }
        catch (Exception ex)
        {
            FavoriteErrorMessage = LocalizationResourceManager.Instance["Favorite_RestoreError"];
            await ShowFavoriteMessageAsync(FavoriteErrorMessage);
            _errorHandler.HandleError(ex);
        }
        finally
        {
            if (_favouritesCoordinator.IsCurrentSession(session))
            {
                SetFavoriteMutationInFlight(room, false);
            }
        }
    }

    private async Task ShowFavoriteMessageAsync(string message)
    {
        await _favoriteFeedbackService.ShowMessageAsync(message);
    }

    [RelayCommand]
    public void OpenMenu()
    {
        _navigationService.OpenFlyout();
    }

    [RelayCommand]
    public Task OpenNotificationsAsync()
    {
        IsPriceMenuOpen = false;
        return _navigationService.GoToAsync(AppRoutes.RentalInbox);
    }

    [RelayCommand]
    public async Task OpenDepositNotificationsAsync()
    {
        if (!CanViewDepositNotifications)
        {
            return;
        }

        try
        {
            await _navigationService.GoToAsync(AppRoutes.DepositNotifications);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand]
    public async Task OpenCreateListingAsync()
    {
        try
        {
            await _navigationService.GoToAsync(Core.Constants.AppRoutes.CreateListing);
        }
        catch
        {
            await _navigationService.GoToAsync("//create-listing");
        }
    }

    [RelayCommand]
    public async Task InitializeAsync()
    {
        if (_sessionService != null)
        {
            if (!_sessionService.IsInitialized)
            {
                await _sessionService.EnsureInitializedAsync();
            }
            UpdateLandlordStatus();
        }

        var isOpeningFavorites = _openFavoritesOnAppearing && !IsFavoritesTabSelected;
        _openFavoritesOnAppearing = false;
        if (isOpeningFavorites)
        {
            await SelectBottomTab(AppRoutes.FavoritesTab);
        }

        var pendingExploreRefresh = _exploreRefreshNotifier?.ConsumePendingRefresh() == true;
        if (!_isInitialized)
        {
            _isInitialized = true;
            await LoadFirstPageAsync(isPullToRefresh: false);
        }
        else if (pendingExploreRefresh)
        {
            await LoadFirstPageAsync(isPullToRefresh: false);
        }

        if (!isOpeningFavorites)
        {
            await RefreshFavoritesAsync();
        }
    }

    [RelayCommand]
    public async Task RetryAsync()
    {
        _isInitialized = true;
        if (IsFavoritesTabSelected)
        {
            await RefreshFavoritesAsync();
            return;
        }
        await LoadFirstPageAsync(isPullToRefresh: false);
    }

    protected override Task ExecuteSearchAsync()
    {
        _isInitialized = true;
        return LoadFirstPageAsync(isPullToRefresh: false);
    }

    [RelayCommand]
    public void ToggleAmenityFilter(string? amenityKey)
    {
        switch (amenityKey?.Trim().ToLowerInvariant())
        {
            case "aircon":
                IsAmenityAirConSelected = !IsAmenityAirConSelected;
                break;
            case "wifi":
                IsAmenityWifiSelected = !IsAmenityWifiSelected;
                break;
            case "parking":
                IsAmenityParkingSelected = !IsAmenityParkingSelected;
                break;
            case "bathroom":
                IsAmenityBathroomSelected = !IsAmenityBathroomSelected;
                break;
            case "washing":
                IsAmenityWashingSelected = !IsAmenityWashingSelected;
                break;
            case "kitchen":
                IsAmenityKitchenSelected = !IsAmenityKitchenSelected;
                break;
        }
    }

    [RelayCommand]
    public Task ApplyFilterSheetAsync()
    {
        IsFilterPanelOpen = false;
        IsPriceMenuOpen = false;
        return ApplyFiltersAsync();
    }

    public override async Task ResetFiltersAsync()
    {
        SearchQuery = string.Empty;
        IsAmenityAirConSelected = false;
        IsAmenityWifiSelected = false;
        IsAmenityParkingSelected = false;
        IsAmenityBathroomSelected = false;
        IsAmenityWashingSelected = false;
        IsAmenityKitchenSelected = false;

        _suppressAutoSortReload = true;
        try
        {
            SelectedSortOptionItem = SortOptions[0];
        }
        finally
        {
            _suppressAutoSortReload = false;
        }

        IsPriceMenuOpen = false;

        await base.ResetFiltersAsync();
    }

    [RelayCommand]
    public async Task RefreshRoomsAsync()
    {
        if (IsFavoritesTabSelected)
        {
            SetProperty(ref _isRefreshingFavorites, true, nameof(IsRefreshing));
            try
            {
                await RefreshFavoritesAsync();
            }
            finally
            {
                SetProperty(ref _isRefreshingFavorites, false, nameof(IsRefreshing));
            }
            return;
        }

        _isInitialized = true;
        await LoadFirstPageAsync(isPullToRefresh: true);
    }

    [RelayCommand]
    public Task ApplySearchAsync(string? query)
    {
        SelectedBottomTab = AppRoutes.ExploreTab;
        SearchQuery = query?.Trim() ?? string.Empty;
        _isInitialized = true;
        return LoadFirstPageAsync(isPullToRefresh: false);
    }

    [RelayCommand]
    public Task ClearSearchAsync()
    {
        if (!HasSearchQuery)
        {
            return Task.CompletedTask;
        }

        SearchQuery = string.Empty;
        _isInitialized = true;
        return LoadFirstPageAsync(isPullToRefresh: false);
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        // Search results are shown in Explore, even if a tab hint is also present.
        if (query.TryGetValue("search", out var rawSearch))
        {
            _openFavoritesOnAppearing = false;
            var decoded = Uri.UnescapeDataString(rawSearch?.ToString() ?? string.Empty);
            _ = ApplySearchAsync(decoded);
            return;
        }

        if (query.TryGetValue(AppRoutes.RoomListingsTabQueryKey, out var rawTab) && rawTab is string tab &&
            tab is AppRoutes.ExploreTab or AppRoutes.FavoritesTab)
        {
            _openFavoritesOnAppearing = tab == AppRoutes.FavoritesTab;
            if (!_openFavoritesOnAppearing)
            {
                SelectExploreTab();
            }
        }
    }

    [RelayCommand]
    public async Task LoadMoreRoomsAsync()
    {
        // Rule 1: Re-entrancy and boundary guard
        if (!IsExploreTabSelected || IsLoading || IsRefreshing || IsLoadingMore || !HasMoreItems || CurrentPage < 1)
        {
            return;
        }

        var cts = _paginationCts;
        var token = cts?.Token ?? CancellationToken.None;
        var nextPage = CurrentPage + 1;

        try
        {
            IsLoadingMore = true;

            var sortOption = SelectedSortOptionItem?.Option ?? RoomSortOption.DistanceAsc;
            PagedResponse<RoomListItemModel> response;
            if (HasActiveFilters && (MinArea.HasValue || MaxArea.HasValue || IsDistanceFilterActive))
            {
                var criteria = CreateSearchCriteria(
                    pageNumber: nextPage,
                    pageSize: PageSize,
                    keyword: GetActiveSearchTerm(),
                    sortBy: sortOption);

                var searchResult = await _roomListingsService.SearchRoomsAsync(criteria, token);

                var items = searchResult.Items
                    .Select(dto => dto.ToListItemModel())
                    .ToList();

                response = new PagedResponse<RoomListItemModel>(
                    items,
                    searchResult.CurrentPage,
                    PageSize,
                    searchResult.TotalCount);
            }
            else
            {
                response = await _roomListingsService.GetRoomListingsAsync(
                    nextPage,
                    PageSize,
                    sortOption,
                    GetActiveSearchTerm(),
                    BuildFilterCriteria(),
                    token);
            }

            if (token.IsCancellationRequested || !IsExploreTabSelected || !ReferenceEquals(_paginationCts, cts))
            {
                return;
            }

            // Rule 2: Deduplicate items by Id while mutating ObservableCollection in-place
            var existingIds = Rooms.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var room in response.Items)
            {
                if (existingIds.Add(room.Id))
                {
                    ApplyCachedFavoriteState(room);
                    _exploreSnapshot.Add(room);
                    Rooms.Add(room);
                }
            }

            CurrentPage = nextPage;
            TotalCount = response.TotalCount;

            // Rule 3: Update HasMoreItems accurately
            HasMoreItems = response.Items.Count >= PageSize && Rooms.Count < response.TotalCount;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Superseded by a newer refresh or sort operation
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ReferenceEquals(_paginationCts, cts))
        {
            // Rule 5: Preserve existing items and CurrentPage when page > 1 fails
            _errorHandler.HandleError(ex);
        }
        finally
        {
            if (ReferenceEquals(_paginationCts, cts))
            {
                IsLoadingMore = false;
            }
        }
    }

    [RelayCommand]
    public async Task OpenRoomDetailsAsync(RoomListItemModel? room)
    {
        if (room is null || string.IsNullOrWhiteSpace(room.Id))
        {
            return;
        }

        var targetRoute = $"{AppRoutes.RoomDetail}?id={Uri.EscapeDataString(room.Id)}";

        try
        {
            await _navigationService.GoToAsync(targetRoute);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    private async Task LoadFirstPageAsync(bool isPullToRefresh)
    {
        // Rule 4: Cancel any in-flight pagination request when refreshing or changing sort
        var currentCts = new CancellationTokenSource();
        var previousCts = Interlocked.Exchange(ref _paginationCts, currentCts);
        previousCts?.Cancel();
        previousCts?.Dispose();

        var token = currentCts.Token;

        try
        {
            HasError = false;
            _lastErrorResourceKey = null;
            ExploreErrorMessage = string.Empty;

            if (isPullToRefresh)
            {
                SetProperty(ref _isRefreshingExplore, true, nameof(IsRefreshing));
                IsLoading = false;
            }
            else
            {
                IsLoading = true;
                SetProperty(ref _isRefreshingExplore, false, nameof(IsRefreshing));
                if (IsExploreTabSelected)
                {
                    Rooms.Clear();
                }
            }

            IsLoadingMore = false;

            var sortOption = SelectedSortOptionItem?.Option ?? RoomSortOption.DistanceAsc;

            // Search and filter are executed server-side so results cover the whole catalog and stay paginated.
            PagedResponse<RoomListItemModel> response;
            if (HasActiveFilters && (MinArea.HasValue || MaxArea.HasValue || IsDistanceFilterActive))
            {
                var criteria = CreateSearchCriteria(
                    pageNumber: 1,
                    pageSize: PageSize,
                    keyword: GetActiveSearchTerm(),
                    sortBy: sortOption);

                var searchResult = await _roomListingsService.SearchRoomsAsync(criteria, token);

                var items = searchResult.Items
                    .Select(dto => dto.ToListItemModel())
                    .ToList();

                response = new PagedResponse<RoomListItemModel>(
                    items,
                    searchResult.CurrentPage,
                    PageSize,
                    searchResult.TotalCount);
            }
            else
            {
                response = await _roomListingsService.GetRoomListingsAsync(
                    page: 1,
                    pageSize: PageSize,
                    sortBy: sortOption,
                    search: GetActiveSearchTerm(),
                    filter: BuildFilterCriteria(),
                    cancellationToken: token);
            }

            if (token.IsCancellationRequested || !ReferenceEquals(_paginationCts, currentCts))
            {
                return;
            }

            _exploreSnapshot.Clear();
            var existingIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var room in response.Items)
            {
                if (existingIds.Add(room.Id))
                {
                    ApplyCachedFavoriteState(room);
                    _exploreSnapshot.Add(room);
                }
            }

            CurrentPage = 1;
            TotalCount = response.TotalCount;
            HasMoreItems = response.Items.Count >= PageSize && _exploreSnapshot.Count < response.TotalCount;
            HasCompletedInitialLoad = true;
            HasError = false;
            _lastErrorResourceKey = null;
            if (IsExploreTabSelected)
            {
                PopulateExploreTab();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Superseded by a newer request
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ReferenceEquals(_paginationCts, currentCts))
        {
            HasCompletedInitialLoad = true;
            HasError = true;
            _lastErrorResourceKey = ex is HttpRequestException
                ? "State_ErrorNetwork"
                : "State_ErrorServer";
            ExploreErrorMessage = LocalizationResourceManager.Instance[_lastErrorResourceKey];

            if (IsExploreTabSelected && Rooms.Count == 0)
            {
                EmptyStateMessage = ErrorMessage;
            }

            _errorHandler.HandleError(ex);
        }
        finally
        {
            if (ReferenceEquals(_paginationCts, currentCts))
            {
                if (isPullToRefresh)
                {
                    SetProperty(ref _isRefreshingExplore, false, nameof(IsRefreshing));
                }
                else
                {
                    IsLoading = false;
                }

                NotifyStateProperties();
            }
        }
    }

    private string? GetActiveSearchTerm() =>
        HasSearchQuery ? SearchQuery.Trim() : null;

    public RoomFilterCriteria BuildFilterCriteria()
    {
        var minPrice = TryParsePrice(FilterMinPriceText);
        var maxPrice = TryParsePrice(FilterMaxPriceText);
        var roomType = string.IsNullOrWhiteSpace(SelectedRoomType) || string.Equals(SelectedRoomType, "all", StringComparison.OrdinalIgnoreCase)
            ? null
            : SelectedRoomType.Trim().ToLowerInvariant();
        var amenities = GetSelectedAmenities();

        return new RoomFilterCriteria
        {
            MinPrice = minPrice,
            MaxPrice = maxPrice,
            RoomType = roomType,
            Amenities = amenities
        };
    }

    protected override void OnFilterRemoved(string key)
    {
        if (key.StartsWith(AmenityFilterPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var amenity = key[AmenityFilterPrefix.Length..];
            switch (amenity.ToLowerInvariant())
            {
                case "aircon":
                    IsAmenityAirConSelected = false;
                    break;
                case "wifi":
                    IsAmenityWifiSelected = false;
                    break;
                case "parking":
                    IsAmenityParkingSelected = false;
                    break;
                case "bathroom":
                    IsAmenityBathroomSelected = false;
                    break;
                case "washing":
                    IsAmenityWashingSelected = false;
                    break;
                case "kitchen":
                    IsAmenityKitchenSelected = false;
                    break;
            }
        }
    }

    protected override void PopulateActiveFilters()
    {
        base.PopulateActiveFilters();

        AddAmenityFilterChip(IsAmenityAirConSelected, "aircon", "Filter_Amenity_AirCon");
        AddAmenityFilterChip(IsAmenityWifiSelected, "wifi", "Filter_Amenity_Wifi");
        AddAmenityFilterChip(IsAmenityParkingSelected, "parking", "Filter_Amenity_Parking");
        AddAmenityFilterChip(IsAmenityBathroomSelected, "bathroom", "Filter_Amenity_Bathroom");
        AddAmenityFilterChip(IsAmenityWashingSelected, "washing", "Filter_Amenity_Washing");
        AddAmenityFilterChip(IsAmenityKitchenSelected, "kitchen", "Filter_Amenity_Kitchen");
    }

    private void AddAmenityFilterChip(bool isSelected, string amenity, string resourceKey)
    {
        if (isSelected)
        {
            ActiveFilters.Add(new ActiveFilterItem
            {
                Key = AmenityFilterPrefix + amenity,
                DisplayText = LocalizationResourceManager.Instance[resourceKey],
                FilterType = "amenity"
            });
        }
    }

    public override IReadOnlyList<string> GetSelectedAmenities()
    {
        var list = new List<string>(6);
        if (IsAmenityAirConSelected)
        {
            list.Add("aircon");
        }

        if (IsAmenityWifiSelected)
        {
            list.Add("wifi");
        }

        if (IsAmenityParkingSelected)
        {
            list.Add("parking");
        }

        if (IsAmenityBathroomSelected)
        {
            list.Add("bathroom");
        }

        if (IsAmenityWashingSelected)
        {
            list.Add("washing");
        }

        if (IsAmenityKitchenSelected)
        {
            list.Add("kitchen");
        }

        return list;
    }

    private void ApplyCachedFavoriteState(RoomListItemModel room)
    {
        _favoritesCache.ApplyCachedState(room);
    }
}
