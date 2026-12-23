using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Pages.Controls.Cards.Models;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Compare.Core;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.PageModels;

public partial class SavedPageModel : BasePageModel
{
    private const int PageSize = 20;

    private readonly IAppSession _appSession;
    private readonly INavigationService _navigation;
    private readonly IFavouriteGateway _favouriteGateway;
    private readonly IFavouriteCoordinator _favouriteCoordinator;
    private readonly ICampusSelectionService _campusSelection;
    private readonly ICompareTrayService? _compareTrayService;
    private readonly IDeviceActions? _deviceActions;
    private readonly ICachedFavouritesReader? _cachedFavouritesReader;
    private readonly IPendingOperationQueue? _pendingOperationQueue;
    private readonly IPendingOperationReplayer? _replayer;

    public SavedSearchesPageModel? SavedSearches { get; }

    private readonly List<FavouriteDto> _loadedDtos = [];
    private readonly Dictionary<string, (FavouriteRoomItemModel Item, FavouriteDto Dto, int Index)> _recentlyRemoved = new(StringComparer.Ordinal);
    private int _loadedPage;
    private bool _hasMorePages;
    private bool _hasLoadedOnce;
    private bool _isDirty = true;
    private string? _loadedCampusId;
    private bool _lastRefreshWasNetworkError;

    public ObservableCollection<FavouriteRoomItemModel> Favourites { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPromptVisible))]
    [NotifyPropertyChangedFor(nameof(IsContentVisible))]
    [NotifyPropertyChangedFor(nameof(HeaderActionIcon))]
    public partial bool IsGuest { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPromptVisible))]
    [NotifyPropertyChangedFor(nameof(IsContentVisible))]
    [NotifyPropertyChangedFor(nameof(HeaderActionIcon))]
    public partial bool IsPromptDismissed { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingMore { get; set; }

    [ObservableProperty]
    public partial bool IsLoadMoreFailed { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCompareSelection))]
    [NotifyPropertyChangedFor(nameof(IsCompareTrayVisible))]
    [NotifyPropertyChangedFor(nameof(CompareCountText))]
    public partial int CompareCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRoomsTab))]
    [NotifyPropertyChangedFor(nameof(IsCompareTrayVisible))]
    [NotifyPropertyChangedFor(nameof(PageTitle))]
    [NotifyPropertyChangedFor(nameof(PageSubtitle))]
    [NotifyPropertyChangedFor(nameof(HeaderActionIcon))]
    public partial bool IsSearchesTab { get; set; }

    public bool IsRoomsTab => !IsSearchesTab;
    public bool HasCompareSelection => CompareCount > 0;
    public bool IsCompareTrayVisible => IsRoomsTab && HasCompareSelection;
    public string HeaderActionIcon => IsSearchesTab && IsContentVisible && SavedSearches is not null
        ? FluentUI.add_24_regular
        : string.Empty;

    public string CompareCountText => string.Format(
        AppCulture.Current,
        AppResources.GetString("Explore_CompareCount"),
        CompareCount);

    public string CompareNowText => AppResources.GetString("Explore_CompareNow");

    public bool IsPromptVisible => IsGuest && !IsPromptDismissed;
    public bool IsContentVisible => !IsPromptVisible;

    public string PageTitle => AppResources.GetString(IsSearchesTab ? "SavedSearches_Title" : "Saved_Title");
    public string PageSubtitle => AppResources.GetString(IsSearchesTab ? "SavedSearches_Subtitle" : "Saved_Subtitle");
    public string RoomsTabText => AppResources.GetString("Saved_Tab_Rooms");
    public string SearchesTabText => AppResources.GetString("Saved_Tab_Searches");
    public string EmptyTitle => AppResources.GetString("Saved_EmptyTitle");
    public string EmptyMessage => AppResources.GetString("Saved_EmptyMessage");
    public string EmptyActionText => AppResources.GetString("Saved_EmptyAction");
    public string PromptTitle => AppResources.GetString("Prompt_SignIn_Title");
    public string PromptMessage => AppResources.GetString("Prompt_SignIn_SavedMessage");
    public string PromptSignInText => AppResources.GetString("Prompt_SignIn_Button");
    public string PromptNotNowText => AppResources.GetString("Prompt_SignIn_NotNow");
    public string RetryText => AppResources.GetString("State_Retry");
    public string LoadMoreErrorText => AppResources.GetString("Explore_LoadMoreError");

    public SavedPageModel(
        IAppSession appSession,
        INavigationService navigation,
        IFavouriteGateway favouriteGateway,
        IFavouriteCoordinator favouriteCoordinator,
        ICampusSelectionService campusSelection,
        ICompareTrayService? compareTrayService = null,
        IDeviceActions? deviceActions = null,
        ICachedFavouritesReader? cachedFavouritesReader = null,
        IPendingOperationQueue? pendingOperationQueue = null,
        IPendingOperationReplayer? replayer = null,
        SavedSearchesPageModel? savedSearches = null)
    {
        _appSession = appSession ?? throw new ArgumentNullException(nameof(appSession));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _favouriteGateway = favouriteGateway ?? throw new ArgumentNullException(nameof(favouriteGateway));
        _favouriteCoordinator = favouriteCoordinator ?? throw new ArgumentNullException(nameof(favouriteCoordinator));
        _campusSelection = campusSelection ?? throw new ArgumentNullException(nameof(campusSelection));
        _compareTrayService = compareTrayService;
        _deviceActions = deviceActions;
        _cachedFavouritesReader = cachedFavouritesReader;
        _pendingOperationQueue = pendingOperationQueue;
        _replayer = replayer;
        SavedSearches = savedSearches;

        _ = new WeakFavouriteChangedSubscription<SavedPageModel>(
            this,
            _favouriteCoordinator,
            static (target, args) => target.OnCoordinatorFavouriteChanged(args));
        _ = new WeakSessionRoleSubscription<SavedPageModel>(
            this,
            _appSession,
            static target => target.OnSessionRoleChanged());
        if (_compareTrayService is not null)
        {
            _ = new WeakCompareTraySubscription<SavedPageModel>(
                this,
                _compareTrayService,
                static target => target.SyncCompareState());
            CompareCount = _compareTrayService.Count;
        }
        IsGuest = _appSession.CurrentRole is null;
    }

    public void Refresh()
    {
        _ = EnsureCompareTraySyncedAsync();
        var wasGuest = IsGuest;
        IsGuest = _appSession.CurrentRole is null;
        IsPromptDismissed = false;

        if (IsGuest)
        {
            _favouriteCoordinator.ClearPendingSignInRoom();
            if (!wasGuest)
            {
                ClearLoadedItems();
                SavedSearches?.ResetForSignedOut();
            }

            IsSearchesTab = false;
            State = ViewState.Empty;
            return;
        }

        if (IsSearchesTab && SavedSearches is not null)
        {
            _ = SavedSearches.AppearAsync();
            return;
        }

        if (!_hasLoadedOnce || _isDirty || State == ViewState.Offline)
        {
            _ = InitializeAsync();
        }
    }

    public async Task InitializeAsync()
    {
        if (IsGuest)
        {
            return;
        }

        var campusId = _campusSelection.SelectedCampusId ?? string.Empty;
        var sameCampus = string.Equals(_loadedCampusId, campusId, StringComparison.Ordinal);

        if (_hasLoadedOnce && Favourites.Count > 0 && sameCampus)
        {
            await RunAsync(LoadFirstPageAsync, isRefresh: true, showSpinner: false);
            return;
        }

        var cached = _cachedFavouritesReader is not null
            ? await _cachedFavouritesReader.PeekFavouritesAsync(campusId)
            : null;
        var pendingRemovals = await GetPendingRemovalSetAsync();

        if (cached is not null)
        {
            var filtered = FilterPendingRemovals(cached.Value, pendingRemovals, excludeRemovedInSession: true);
            ApplyCachedFavourites(campusId, filtered);
            _lastRefreshWasNetworkError = false;
            await RunAsync(LoadFirstPageWithNetworkTrackingAsync, isRefresh: true, showSpinner: false);
            if (State == ViewState.Error && _lastRefreshWasNetworkError)
            {
                State = ViewState.Offline;
                ErrorMessage = string.Empty;
            }

            return;
        }

        if (!sameCampus)
        {
            ClearLoadedItems();
        }

        await RunAsync(LoadFirstPageAsync);
    }

    public Task FlushPendingRemovalsAsync() =>
        _favouriteCoordinator.FlushPendingRemovalsAsync();

    [RelayCommand]
    private async Task RefreshListAsync()
    {
        if (IsGuest)
        {
            return;
        }

        var wasOffline = State == ViewState.Offline;
        _lastRefreshWasNetworkError = false;
        await RunAsync(LoadFirstPageWithNetworkTrackingAsync, isRefresh: true);

        if (wasOffline && State == ViewState.Error && _lastRefreshWasNetworkError)
        {
            State = ViewState.Offline;
            ErrorMessage = string.Empty;
        }
    }

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (IsGuest || State == ViewState.Offline || !_hasMorePages || IsLoadingMore || IsLoading || IsRefreshing || IsLoadMoreFailed)
        {
            return;
        }

        var nextPage = _loadedPage + 1;
        IsLoadingMore = true;
        IsLoadMoreFailed = false;

        try
        {
            var campusId = _campusSelection.SelectedCampusId;
            var page = await _favouriteGateway.ListMyFavouritesAsync(campusId, nextPage, PageSize);
            AppendPage(page.Items, page.TotalCount, nextPage);
        }
        catch (Exception)
        {
            IsLoadMoreFailed = true;
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    [RelayCommand]
    private Task RetryLoadMoreAsync()
    {
        IsLoadMoreFailed = false;
        return LoadMoreAsync();
    }

    [RelayCommand]
    private async Task RemoveFavouriteAsync(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        var index = FindItemIndex(roomId);
        if (index < 0)
        {
            return;
        }

        var item = Favourites[index];
        var dtoIndex = _loadedDtos.FindIndex(d => string.Equals(d.Room.Id, roomId, StringComparison.Ordinal));
        var dto = dtoIndex >= 0 ? _loadedDtos[dtoIndex] : null;

        if (dto is not null)
        {
            _recentlyRemoved[roomId] = (item, dto, index);
            _loadedDtos.RemoveAt(dtoIndex);
        }

        Favourites.RemoveAt(index);
        UpdateEmptyOrContentState();

        await _favouriteCoordinator.RemoveWithUndoAsync(item.Card.Id, item.Card.Title);

        foreach (var staleKey in _recentlyRemoved.Keys
            .Where(k => !string.Equals(k, roomId, StringComparison.Ordinal))
            .ToList())
        {
            _recentlyRemoved.Remove(staleKey);
        }
    }

    [RelayCommand]
    private Task OpenRoomDetailAsync(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return Task.CompletedTask;
        }

        var campusId = _campusSelection.SelectedCampusId;
        var route = string.IsNullOrWhiteSpace(campusId)
            ? $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(roomId)}"
            : $"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(roomId)}&campusId={Uri.EscapeDataString(campusId)}";

        return _navigation.GoToAsync(route);
    }

    [RelayCommand]
    private async Task SelectRoomsTabAsync()
    {
        if (SavedSearches?.IsSheetOpen == true)
        {
            SavedSearches.CancelSheetCommand.Execute(null);
        }

        IsSearchesTab = false;
        if (!IsGuest && (!_hasLoadedOnce || _isDirty || State == ViewState.Offline))
        {
            await InitializeAsync();
        }
    }

    [RelayCommand]
    private async Task SelectSearchesTabAsync()
    {
        if (IsGuest)
        {
            IsPromptDismissed = false;
            IsSearchesTab = false;
            return;
        }

        if (SavedSearches is null)
        {
            await _navigation.GoToAsync(AppRoutes.SavedSearches);
            return;
        }

        await FlushPendingRemovalsAsync();
        IsSearchesTab = true;
        await SavedSearches.AppearAsync();
    }

    [RelayCommand]
    private void HeaderAction()
    {
        if (IsSearchesTab && !IsGuest)
        {
            SavedSearches?.OpenSaveCurrentSheetCommand.Execute(null);
        }
    }

    [RelayCommand]
    private async Task ToggleCompareAsync(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId) || _compareTrayService is null)
        {
            return;
        }

        var index = FindItemIndex(roomId);
        if (index < 0)
        {
            return;
        }

        var item = Favourites[index];
        await CompareTrayInteractionHelper.ToggleWithReplacePromptAsync(
            _compareTrayService, _deviceActions, item.Card.Id, item.Card.Title);
    }

    [RelayCommand]
    private Task OpenCompareAsync() =>
        _navigation.GoToAsync(AppRoutes.Compare);

    [RelayCommand]
    private Task ExploreAsync() =>
        _navigation.GoToTabAsync(AppRoutes.Explore);

    [RelayCommand]
    private Task SignInAsync() =>
        _navigation.RequireSignInAsync("//" + AppRoutes.Saved);

    [RelayCommand]
    private void DismissPrompt()
    {
        IsPromptDismissed = true;
        if (!IsGuest)
        {
            return;
        }

        HasContent = false;
        State = ViewState.Empty;
    }

    protected override void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(PageTitle));
        OnPropertyChanged(nameof(PageSubtitle));
        OnPropertyChanged(nameof(HeaderActionIcon));
        OnPropertyChanged(nameof(RoomsTabText));
        OnPropertyChanged(nameof(SearchesTabText));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(EmptyActionText));
        OnPropertyChanged(nameof(PromptTitle));
        OnPropertyChanged(nameof(PromptMessage));
        OnPropertyChanged(nameof(PromptSignInText));
        OnPropertyChanged(nameof(PromptNotNowText));
        OnPropertyChanged(nameof(RetryText));
        OnPropertyChanged(nameof(LoadMoreErrorText));
        OnPropertyChanged(nameof(CompareCountText));
        OnPropertyChanged(nameof(CompareNowText));

        if (_loadedDtos.Count > 0)
        {
            RebuildItemsFromLoadedDtos();
        }
    }

    private async Task<bool> LoadFirstPageWithNetworkTrackingAsync()
    {
        try
        {
            return await LoadFirstPageAsync();
        }
        catch (ApiException ex) when (ex.IsNetworkError)
        {
            _lastRefreshWasNetworkError = true;
            throw;
        }
        catch (HttpRequestException)
        {
            _lastRefreshWasNetworkError = true;
            throw;
        }
    }

    private async Task<bool> LoadFirstPageAsync()
    {
        IsLoadMoreFailed = false;
        if (_replayer is not null)
        {
            await _replayer.ReplayPendingAsync();
        }

        var campusId = _campusSelection.SelectedCampusId;
        var page = await _favouriteGateway.ListMyFavouritesAsync(campusId, pageNumber: 1, pageSize: PageSize);
        var pendingRemovals = await GetPendingRemovalSetAsync();
        var filtered = FilterPendingRemovals(page.Items, pendingRemovals);

        if (!_hasLoadedOnce || !AreItemsIdentical(filtered))
        {
            _loadedDtos.Clear();
            _recentlyRemoved.Clear();
            Favourites.Clear();

            AppendPage(filtered, page.TotalCount, pageNumber: 1);
        }
        else
        {
            _loadedPage = 1;
            _hasMorePages = _loadedDtos.Count < page.TotalCount && page.Items.Count > 0;
        }

        _favouriteCoordinator.ReplaceFavouriteSet(_loadedDtos.Select(x => x.Room.Id));

        _loadedCampusId = campusId ?? string.Empty;
        _hasLoadedOnce = true;
        _isDirty = false;
        return Favourites.Count > 0;
    }

    private void ApplyCachedFavourites(string campusId, IReadOnlyList<FavouriteDto> items)
    {
        _loadedDtos.Clear();
        _recentlyRemoved.Clear();
        Favourites.Clear();

        foreach (var dto in items)
        {
            _loadedDtos.Add(dto);
            Favourites.Add(MapToItem(dto));
        }

        _loadedCampusId = campusId;
        _loadedPage = 1;
        _hasMorePages = false;
        _favouriteCoordinator.MergeCachedFavouriteSet(_loadedDtos.Select(x => x.Room.Id));
        _hasLoadedOnce = true;
        _isDirty = false;
        HasContent = Favourites.Count > 0;
        IsLoading = false;
        State = HasContent ? ViewState.Content : ViewState.Empty;
    }

    private async Task<HashSet<string>> GetPendingRemovalSetAsync()
    {
        if (_pendingOperationQueue is null)
        {
            return [];
        }

        var pending = await _pendingOperationQueue.GetPendingAsync();
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var op in pending)
        {
            if (op.Kind == PendingOperationKind.RemoveFavourite)
            {
                set.Add(op.RoomId);
            }
        }

        return set;
    }

    private IReadOnlyList<FavouriteDto> FilterPendingRemovals(
        IReadOnlyList<FavouriteDto> items,
        HashSet<string> pendingRemovals,
        bool excludeRemovedInSession = false)
    {
        var list = new List<FavouriteDto>(items.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dto in items)
        {
            var id = dto.Room.Id;
            if (_favouriteCoordinator.IsPendingRemoval(id)
                || pendingRemovals.Contains(id)
                || (excludeRemovedInSession && _favouriteCoordinator.IsRemovedInSession(id))
                || !seen.Add(id))
            {
                continue;
            }

            list.Add(dto);
        }

        return list;
    }

    private bool AreItemsIdentical(IReadOnlyList<FavouriteDto> incoming)
    {
        if (_loadedDtos.Count != incoming.Count || Favourites.Count != incoming.Count)
        {
            return false;
        }

        for (var i = 0; i < incoming.Count; i++)
        {
            if (_loadedDtos[i] != incoming[i])
            {
                return false;
            }
        }

        return true;
    }

    private void AppendPage(IReadOnlyList<FavouriteDto> items, int totalCount, int pageNumber)
    {
        foreach (var dto in items)
        {
            if (_favouriteCoordinator.IsPendingRemoval(dto.Room.Id)
                || _loadedDtos.Any(existing => string.Equals(existing.Room.Id, dto.Room.Id, StringComparison.Ordinal)))
            {
                continue;
            }

            _loadedDtos.Add(dto);
            Favourites.Add(MapToItem(dto));
        }

        _loadedPage = pageNumber;
        _hasMorePages = _loadedDtos.Count < totalCount && items.Count > 0;
    }

    private void RebuildItemsFromLoadedDtos()
    {
        Favourites.Clear();
        foreach (var dto in _loadedDtos)
        {
            Favourites.Add(MapToItem(dto));
        }
    }

    private FavouriteRoomItemModel MapToItem(FavouriteDto dto)
    {
        var room = dto.Room;
        var language = AppResources.Culture?.Name ?? string.Empty;
        var campusName = _campusSelection.SelectedCampus?.ShortName ?? _campusSelection.SelectedCampusId;

        var card = new RoomCardDisplayModel
        {
            Id = room.Id,
            Title = room.Title,
            PricePerMonth = room.MonthlyRentVnd,
            AreaSquareMeters = room.AreaM2,
            DistanceMeters = room.DistanceKm * 1000.0,
            ThumbnailUrl = room.CoverThumbUrl ?? string.Empty,
            IsVerified = room.IsVerified,
            IsAvailable = room.Status == RoomToRentRadar.Domain.Enums.ListingStatus.Available,
            IsBookmarked = true,
            IsInCompare = _compareTrayService?.Contains(room.Id) ?? false,
            RoomType = room.RoomType,
            Furnishing = room.Furnishing,
            CampusName = string.IsNullOrWhiteSpace(campusName) ? "ICTU" : campusName,
            Language = language
        };

        return new FavouriteRoomItemModel
        {
            Card = card,
            Status = room.Status,
            SavedAtUtc = dto.SavedAtUtc
        };
    }

    private void OnCoordinatorFavouriteChanged(FavouriteChangedEventArgs e)
    {
        if (e.IsFavourite)
        {
            if (_recentlyRemoved.TryGetValue(e.RoomId, out var restored))
            {
                _recentlyRemoved.Remove(e.RoomId);
                var insertAt = Math.Clamp(restored.Index, 0, Favourites.Count);
                Favourites.Insert(insertAt, restored.Item);
                var dtoInsertAt = Math.Clamp(restored.Index, 0, _loadedDtos.Count);
                _loadedDtos.Insert(dtoInsertAt, restored.Dto);
                UpdateEmptyOrContentState();
            }
            else
            {
                _isDirty = true;
            }

            return;
        }

        var existingIndex = FindItemIndex(e.RoomId);
        if (existingIndex >= 0)
        {
            var item = Favourites[existingIndex];
            Favourites.RemoveAt(existingIndex);
            var dtoIndex = _loadedDtos.FindIndex(d => string.Equals(d.Room.Id, e.RoomId, StringComparison.Ordinal));
            if (dtoIndex >= 0)
            {
                var dto = _loadedDtos[dtoIndex];
                _recentlyRemoved.Clear();
                _recentlyRemoved[e.RoomId] = (item, dto, existingIndex);
                _loadedDtos.RemoveAt(dtoIndex);
            }

            UpdateEmptyOrContentState();
        }
    }

    private void OnSessionRoleChanged()
    {
        if (_appSession.CurrentRole is null)
        {
            ClearLoadedItems();
            SavedSearches?.ResetForSignedOut();
            IsSearchesTab = false;
            IsGuest = true;
            State = ViewState.Empty;
            return;
        }

        _isDirty = true;
    }

    private void ClearLoadedItems()
    {
        _loadedDtos.Clear();
        _recentlyRemoved.Clear();
        Favourites.Clear();
        _loadedPage = 0;
        _hasMorePages = false;
        _hasLoadedOnce = false;
        _isDirty = true;
        _loadedCampusId = null;
        _lastRefreshWasNetworkError = false;
        HasContent = false;
    }

    private int FindItemIndex(string roomId)
    {
        for (var i = 0; i < Favourites.Count; i++)
        {
            if (string.Equals(Favourites[i].Card.Id, roomId, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private void UpdateEmptyOrContentState()
    {
        HasContent = Favourites.Count > 0;

        if (State == ViewState.Offline)
        {
            return;
        }

        State = HasContent ? ViewState.Content : ViewState.Empty;
    }

    private async Task EnsureCompareTraySyncedAsync()
    {
        if (_compareTrayService is null)
        {
            return;
        }

        await _compareTrayService.EnsureLoadedAsync();
        SyncCompareState();
    }

    private void SyncCompareState()
    {
        if (_compareTrayService is null)
        {
            return;
        }

        CompareCount = _compareTrayService.Count;
        for (var i = 0; i < Favourites.Count; i++)
        {
            var isInCompare = _compareTrayService.Contains(Favourites[i].Card.Id);
            if (Favourites[i].Card.IsInCompare != isInCompare)
            {
                Favourites[i] = Favourites[i] with
                {
                    Card = Favourites[i].Card with { IsInCompare = isInCompare }
                };
            }
        }
    }
}
