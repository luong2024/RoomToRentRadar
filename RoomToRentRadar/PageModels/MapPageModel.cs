using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadar.PageModels;

public enum MapMode
{
    Browse,
    Drawing,
    Radius,
    Area,
    Editing
}

public sealed partial class RadiusChip : ObservableObject
{
    public RadiusChip(int meters)
    {
        Meters = meters;
        Label = Format(meters);
    }

    public int Meters { get; }

    public string Label { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    public static string Format(int meters) => meters < 1000
        ? string.Create(CultureInfo.CurrentCulture, $"{meters} m")
        : string.Create(CultureInfo.CurrentCulture, $"{meters / 1000} km");
}

public partial class MapPageModel : BasePageModel
{
    private const double CampusViewWidthMeters = 1500;
    private const double RadiusViewFactor = 2.6;

    private readonly IRoomGateway _rooms;
    private readonly ICampusSelectionService _campusSelection;
    private readonly ISearchCriteriaStore _criteria;
    private readonly IAppSession _session;
    private readonly INavigationService _navigation;
    private readonly ILocationService _location;
    private readonly IPreferencesStore _preferences;
    private readonly IShareService _share;
    private readonly Func<RoomDetailPageModel> _detailFactory;
    private readonly ISavedSearchDraftStore? _savedSearchDraftStore;
    private readonly IFavouriteCoordinator? _favouriteCoordinator;
    private readonly TimeSpan _liveCountDelay;

    private bool _initialized;
    private bool _showingRequestedRoom;
    private readonly IMapFocusStore? _mapFocus;
    private volatile bool _visitorChanged;
    private bool _searchScreenWhenReady;
    private bool _searchWhenZoomedIn;
    private bool _aroundUser;
    private double _distanceToCampusKm;
    private int _watchEpoch;
    private string _campusId = ICampusSelectionService.DefaultCampusId;
    private GeoPoint _campusPosition = CampusDefaults.IctuPosition;
    private IReadOnlyList<CampusDto>? _campuses;
    private long _cameraVersion;
    private MapViewport? _screen;
    private MapViewport? _searchedScreen;
    private IReadOnlyList<GeoPoint>? _searchedArea;
    private MapDrawing _drawing = MapDrawing.Empty;
    private int _radiusMeters;
    private int? _resultCount;
    private int? _drawingCount;
    private bool _countFailed;
    private PolygonIssue? _drawingIssue;
    private Exception? _searchError;
    private CancellationTokenSource? _search;
    private CancellationTokenSource? _liveCount;

    public MapPageModel(
        IRoomGateway rooms,
        ICampusSelectionService campusSelection,
        ISearchCriteriaStore criteria,
        IAppSession session,
        INavigationService navigation,
        ILocationService location,
        IPreferencesStore preferences,
        IShareService share,
        Func<RoomDetailPageModel> detailFactory,
        IDirectionsGateway directions,
        IScreenService screen,
        TimeSpan? liveCountDelay = null,
        TimeSpan? rerouteCooldown = null,
        Func<DateTimeOffset>? clock = null,
        ISavedSearchDraftStore? savedSearchDraftStore = null,
        IFavouriteCoordinator? favouriteCoordinator = null,
        IMapFocusStore? mapFocus = null)
    {
        _rooms = rooms ?? throw new ArgumentNullException(nameof(rooms));
        _campusSelection = campusSelection ?? throw new ArgumentNullException(nameof(campusSelection));
        _criteria = criteria ?? throw new ArgumentNullException(nameof(criteria));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _location = location ?? throw new ArgumentNullException(nameof(location));
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
        _share = share ?? throw new ArgumentNullException(nameof(share));
        _detailFactory = detailFactory ?? throw new ArgumentNullException(nameof(detailFactory));
        _savedSearchDraftStore = savedSearchDraftStore;
        _mapFocus = mapFocus;
        _favouriteCoordinator = favouriteCoordinator;
        if (_favouriteCoordinator is not null)
        {
            _favouriteCoordinator.FavouriteChanged += OnCoordinatorFavouriteChanged;
        }
        _liveCountDelay = liveCountDelay ?? TimeSpan.FromMilliseconds(500);

        Directions = new DirectionsPageModel(
            directions, _location, screen, _preferences, SyncDirectionsScene, OnDirectionsClosed,
            () => SignInAsync(), rerouteCooldown, clock);

        RadiusChips = new ObservableCollection<RadiusChip>(
            MapGeometry.RadiusOptionsMeters.Select(meters => new RadiusChip(meters)));
        ActiveFilterCount = _criteria.Current.ActiveFilterCount;
        UpdateTexts();
        _ = new WeakCriteriaSubscription(this, _criteria);
        _session.RoleChanged += (_, _) => _visitorChanged = true;
    }

    public ObservableCollection<RadiusChip> RadiusChips { get; }

    [ObservableProperty]
    public partial MapScene Scene { get; set; } = MapScene.Empty;

    [ObservableProperty]
    public partial MapCamera? Camera { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBrowsing), nameof(IsDrawing), nameof(ShowControls), nameof(ShowMapLegend), nameof(ShowResultChip), nameof(ShowAreaCard), nameof(ShowLocationOff),
        nameof(ShowLocateButton), nameof(ShowClearInEmptyState), nameof(ShowAreaKept))]
    [NotifyPropertyChangedFor(nameof(ShowTopRow), nameof(ShowListButton))]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(IsShapingArea), nameof(ShowTabBar), nameof(ShowDrawStatus),
        nameof(ShowEmptyResult), nameof(ShowDragHint), nameof(ShowErrorCard), nameof(ShowTruncated),
        nameof(ShowSearching))]
    public partial MapMode Mode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBrowsing), nameof(ShowControls), nameof(ShowMapLegend), nameof(ShowResultChip), nameof(ShowAreaCard), nameof(ShowLocationOff),
        nameof(ShowLocateButton))]
    [NotifyPropertyChangedFor(nameof(ShowTopRow), nameof(ShowListButton))]
    public partial bool IsGuest { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLocationOff), nameof(ShowControls), nameof(ShowMapLegend), nameof(ShowLocateButton))]
    [NotifyPropertyChangedFor(nameof(ShowTopRow), nameof(ShowListButton))]
    public partial bool ShowLocationPrompt { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLocationOff))]
    public partial bool IsLocationOff { get; set; }

    [ObservableProperty]
    public partial string LocationOffText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyResult), nameof(ShowClearInEmptyState), nameof(ShowLocateButton),
        nameof(ShowDragHint), nameof(ShowMapLegend))]
    public partial bool ShowNoRoomsNearby { get; set; }

    [ObservableProperty]
    public partial string NoRoomsNearbyText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ShowCampusRoomsText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowListEmpty), nameof(ShowSearching))]
    public partial bool IsSearching { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowResultChip), nameof(ShowAreaCard))]
    public partial bool HasResult { get; set; }

    [ObservableProperty]
    public partial string ResultText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ResultSubtitle { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(ShowEmptyResult), nameof(ShowClearInEmptyState), nameof(ShowResultChip), nameof(ShowAreaCard),
        nameof(ShowDragHint))]
    public partial bool IsEmptyResult { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowListTruncated), nameof(ShowTruncated))]
    public partial bool IsTruncated { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(ShowAreaKept), nameof(ShowListEmpty), nameof(ShowErrorCard))]
    public partial string ErrorText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsOffline { get; set; }

    [ObservableProperty]
    public partial bool ShowSearchThisArea { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SearchThisAreaText), nameof(ListEmptyText))]
    public partial bool CanSearchThisArea { get; set; } = true;

    partial void OnCanSearchThisAreaChanged(bool value)
    {
        if (Panel == MapPanel.List)
        {
            RefreshList();
        }
    }

    [ObservableProperty]
    public partial string DrawTitleText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DrawHintText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDrawStatus))]
    public partial string DrawStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDrawError))]
    public partial string DrawErrorText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanUndo { get; set; }

    [ObservableProperty]
    public partial bool CanShowRooms { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CampusChipDescription), nameof(CampusChipText))]
    public partial string CampusName { get; set; } = ICampusSelectionService.DefaultCampusId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FiltersDescription), nameof(HasActiveFilters))]
    public partial int ActiveFilterCount { get; set; }

    public bool IsBrowsing => Mode == MapMode.Browse && !IsGuest;

    public bool IsDrawing => Mode == MapMode.Drawing;

    public bool ShowControls => !IsDirecting && !IsGuest && !ShowLocationPrompt && !IsShapingArea;

    [ObservableProperty]
    public partial bool IsLegendExpanded { get; set; }

    public bool ShowMapLegend => ShowControls && IsNoPanel && !ShowNoRoomsNearby;

    [RelayCommand]
    private void ToggleLegend() => IsLegendExpanded = !IsLegendExpanded;

    public bool IsEditing => Mode == MapMode.Editing;

    public bool IsShapingArea => Mode is MapMode.Drawing or MapMode.Editing;

    public bool ShowDrawStatus => IsShapingArea && DrawStatusText.Length > 0;

    public bool ShowErrorCard => HasError && !IsEditing;

    public bool ShowTruncated => IsTruncated && !IsEditing;

    public bool ShowSearching => IsSearching && !IsEditing;

    public bool ShowDragHint => ShowEmptyResult && Mode == MapMode.Area;

    public bool ShowResultChip => !IsDirecting && IsBrowsing && HasResult && !IsEmptyResult;

    public bool ShowAreaCard =>
        !IsDirecting && !IsGuest && Mode is MapMode.Radius or MapMode.Area && HasResult && !IsEmptyResult;

    public bool ShowLocateButton => !IsDirecting && IsBrowsing && !ShowLocationPrompt && !ShowNoRoomsNearby;

    public bool ShowLocationOff => !IsDirecting && IsBrowsing && IsLocationOff && !ShowLocationPrompt;

    public bool ShowEmptyResult => !IsDirecting && !IsEditing && IsEmptyResult && !ShowNoRoomsNearby;

    public bool ShowClearInEmptyState => ShowEmptyResult && !IsBrowsing;

    public bool ShowAreaKept => !IsDirecting && HasError && Mode == MapMode.Area;

    public string CampusChipText => Text("Map_Near", CampusName);

    public bool HasError => ErrorText.Length > 0;

    public bool HasDrawError => DrawErrorText.Length > 0;

    public bool HasActiveFilters => ActiveFilterCount > 0;

    public string SearchThisAreaText => AppResources.GetString(
        CanSearchThisArea ? "Map_SearchThisArea" : "Map_ZoomToSearch");

    public string CampusChipDescription => string.Format(
        CultureInfo.CurrentCulture, AppResources.GetString("Explore_CampusChipDescription"), CampusName);

    public string FiltersDescription => string.Format(
        CultureInfo.CurrentCulture, AppResources.GetString("Map_FiltersDescription"), ActiveFilterCount);

    public async Task InitializeAsync()
    {
        if (_visitorChanged)
        {
            _visitorChanged = false;
            Reset();
        }

        var requested = _mapFocus?.Consume();
        if (_session.CurrentRole is null)
        {
            EnterGuest();
            return;
        }

        IsGuest = false;
        if (_initialized)
        {
            if (FindCampus(ResolveCampusId()) is null)
            {
                await LoadCampusesAsync();
                ApplyCampus(moveCamera: false);
            }

            if (requested is { } room)
            {
                ShowRequestedRoom(room);
            }
            else if (await TryApplyPendingSavedAreaAsync())
            {
                return;
            }

            if (IsDirecting)
            {
                await Directions.ResumeAsync();
            }
            else if (!ShowLocationPrompt)
            {
                await ResumeLocationAsync();
            }

            return;
        }

        await LoadCampusesAsync();
        _initialized = true;
        ApplyCampus(moveCamera: true);

        if (requested is { } position)
        {
            ShowRequestedRoom(position);
        }
        else if (await TryApplyPendingSavedAreaAsync())
        {
            return;
        }

        if (!await _location.IsGrantedAsync() && _preferences.GetString(LocationPermissionFlow.LocationExplainedKey) is null)
        {
            ShowLocationPrompt = true;
            return;
        }

        await StartMapAsync();
    }

    private void ShowRequestedRoom(GeoPoint position)
    {
        Directions.Close();
        CancelSearches();
        _listOnly = null;
        CloseRoom();
        ResetDrawnAreaState();
        HideResult();
        _showingRequestedRoom = true;
        _aroundUser = false;
        _searchScreenWhenReady = true;
        MoveCamera(position, IMapFocusStore.RoomViewWidthMeters);
    }

    public void StopLocationUpdates()
    {
        _watchEpoch++;
        _location.PositionChanged -= OnPositionChanged;
        _location.StopWatching();
        Directions.Pause();
    }

    public void RememberView()
    {
        if (!_initialized || _searchScreenWhenReady || _screen is not { } screen)
        {
            return;
        }

        MoveCamera(screen.Center, MapGeometry.WidthMeters(screen));
    }

    [RelayCommand]
    private async Task AllowLocationAsync()
    {
        ShowLocationPrompt = false;
        LocationPermissionFlow.MarkExplained(_preferences);
        LocationPermissionFlow.MarkAsked(_preferences);
        IsLocationOff = !await _location.RequestAsync();
        await StartMapAsync();
    }

    [RelayCommand]
    private Task SkipLocationAsync()
    {
        ShowLocationPrompt = false;
        LocationPermissionFlow.MarkExplained(_preferences);
        return StartMapAsync();
    }

    [RelayCommand]
    private Task LocateAsync() => GoToUserAsync();

    [RelayCommand]
    private async Task TurnOnLocationAsync()
    {
        if (IsLocationOff && await _location.IsGrantedAsync())
        {
            _location.OpenSettings(deviceLocation: true);
            return;
        }

        await GoToUserAsync();
    }

    [RelayCommand]
    private void ShowCampusRooms()
    {
        if (IsGuest || !_initialized)
        {
            return;
        }

        SearchAroundCampus();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ViewportChangedAsync(MapViewport screen)
    {
        _screen = screen;
        return IsGuest || !_initialized ? Task.CompletedTask : OnScreenChangedAsync(screen);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SearchThisAreaAsync()
    {
        if (!IsBrowsing || _screen is null || MapGeometry.ViewportArea(_screen) is null)
        {
            return Task.CompletedTask;
        }

        _searchScreenWhenReady = false;
        return SearchScreenAsync(_screen);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SelectRadiusAsync(RadiusChip chip)
    {
        if (IsGuest || !_initialized || IsEditing)
        {
            return Task.CompletedTask;
        }

        if (Mode == MapMode.Radius && _radiusMeters == chip.Meters)
        {
            return ClearAreaAsync();
        }

        Mode = MapMode.Radius;
        return SearchRadiusAsync(chip.Meters);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ClearAreaAsync()
    {
        if (IsGuest || IsEditing)
        {
            return Task.CompletedTask;
        }

        CancelSearches();
        ResetDrawnAreaState();
        HideResult();

        if (_screen is null)
        {
            _searchScreenWhenReady = true;
            _aroundUser = false;
            return Task.CompletedTask;
        }

        if (MapGeometry.ViewportArea(_screen) is not null)
        {
            return SearchScreenAsync(_screen);
        }

        _searchScreenWhenReady = false;
        _searchWhenZoomedIn = true;
        CanSearchThisArea = false;
        ShowSearchThisArea = true;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task SaveAreaAsync()
    {
        if (IsGuest || _searchedArea is not { Count: >= 3 } area)
        {
            return;
        }

        var criteria = _criteria.Current;
        var dto = SavedSearchHelper.ToSearchCriteriaDto(criteria, _campusId, area);
        var campusDisplay = string.IsNullOrWhiteSpace(CampusName) ? _campusId : CampusName;
        _savedSearchDraftStore?.SetPendingDraft(new SavedSearchDraft(dto, campusDisplay, IsAreaSearch: true));
        await _navigation.GoToAsync(AppRoutes.SavedSearches);
    }

    private Task<bool> TryApplyPendingSavedAreaAsync()
    {
        if (_savedSearchDraftStore?.ConsumePendingMapArea() is not { Polygon.Count: >= 3 } pending)
        {
            return Task.FromResult(false);
        }

        if (!string.IsNullOrWhiteSpace(pending.CampusId))
        {
            var campus = FindCampus(pending.CampusId);
            _campusId = pending.CampusId;
            _campusPosition = campus is null
                ? CampusDefaults.IctuPosition
                : new GeoPoint(campus.Latitude, campus.Longitude);

            CampusName = !string.IsNullOrWhiteSpace(campus?.ShortName)
                ? campus.ShortName
                : (string.IsNullOrWhiteSpace(pending.CampusDisplayName) ? _campusId : pending.CampusDisplayName);
        }

        var points = pending.Polygon.Select(p => new GeoPoint(p.Latitude, p.Longitude)).ToArray();
        ShowLocationPrompt = false;
        CancelSearches();
        SelectChip(null);
        Mode = MapMode.Area;
        Scene = Scene with
        {
            Campus = FindCampus(_campusId) is null ? null : new MapMarker(_campusPosition, CampusName),
            AreaPoints = points,
            IsAreaClosed = true,
            ShowAreaPoints = false,
            IsAreaInvalid = false
        };
        UpdateTexts();
        var centerLat = points.Average(p => p.Latitude);
        var centerLng = points.Average(p => p.Longitude);
        MoveCamera(new GeoPoint(centerLat, centerLng), 3500);
        return ApplyAndReturnTrueAsync(points);
    }

    private async Task<bool> ApplyAndReturnTrueAsync(IReadOnlyList<GeoPoint> points)
    {
        await SearchAsync(points);
        return true;
    }

    [RelayCommand]
    private void StartDrawing()
    {
        if (IsGuest || !_initialized || IsEditing)
        {
            return;
        }

        CancelSearches();
        CloseRoom();
        HideResult();
        _searchScreenWhenReady = false;
        ShowSearchThisArea = false;
        SelectChip(null);
        _drawing = MapDrawing.Empty;
        Mode = MapMode.Drawing;
        _ = RefreshDrawingAsync();
    }

    [RelayCommand]
    private Task CancelDrawingAsync()
    {
        CancelSearches();
        ShowDrawingIssue(null);
        return ClearAreaAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task TapMapAsync(MapTap tap)
    {
        if (IsDirecting)
        {
            return Task.CompletedTask;
        }

        if (Mode != MapMode.Drawing)
        {
            if (Panel is MapPanel.Preview or MapPanel.Details)
            {
                CloseRoom();
            }

            return Task.CompletedTask;
        }

        _drawing = _drawing.Tap(tap.Position, tap.ToleranceMeters, out var result);
        switch (result)
        {
            case DrawingTap.Closed:
                return SearchDrawingAsync();
            case DrawingTap.Added:
                return RefreshDrawingAsync();
            case DrawingTap.LimitReached:
                ShowDrawingIssue(PolygonIssue.VertexCount);
                break;
            case DrawingTap.CannotClose:
                ShowDrawingIssue(_drawing.Issue);
                break;
        }

        return Task.CompletedTask;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task UndoPointAsync()
    {
        if (!IsShapingArea)
        {
            return Task.CompletedTask;
        }

        _drawing = _drawing.Undo();
        return RefreshDrawingAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ClearDrawingAsync()
    {
        if (Mode != MapMode.Drawing)
        {
            return Task.CompletedTask;
        }

        _drawing = MapDrawing.Empty;
        return RefreshDrawingAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ShowRoomsAsync()
    {
        if (Mode != MapMode.Drawing)
        {
            return Task.CompletedTask;
        }

        _drawing = _drawing.Close();
        return _drawing.IsClosed ? SearchDrawingAsync() : Task.CompletedTask;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task RetrySearchAsync() =>
        !IsGuest && !IsEditing && _searchedArea is not null ? SearchAsync(_searchedArea) : Task.CompletedTask;

    [RelayCommand]
    private Task OpenFiltersAsync() => _navigation.GoToAsync(AppRoutes.SearchFilters);

    [RelayCommand]
    private Task OpenCampusAsync() => _navigation.GoToAsync(AppRoutes.AccountCampus);

    [RelayCommand]
    private Task SignInAsync() => _navigation.RequireSignInAsync("//" + AppRoutes.Map);

    [RelayCommand]
    private Task CreateAccountAsync() => _navigation.GoToAsync(AppRoutes.RoleSelection);

    [RelayCommand]
    private Task BackToListAsync() => _navigation.GoToTabAsync(AppRoutes.Explore);

    protected override void OnLanguageChanged()
    {
        UpdateTexts();
        RefreshRooms();
        Directions.RefreshLanguage();
    }

    private void EnterGuest()
    {
        Reset();
        IsGuest = true;
        ApplyCampus(moveCamera: true);
    }

    private void Reset()
    {
        _initialized = false;
        _criteriaChangedDuringDirections = false;
        Directions.Close();
        CancelSearches();
        _listOnly = null;
        CloseRoom();
        Mode = MapMode.Browse;
        _searchScreenWhenReady = false;
        _showingRequestedRoom = false;
        _aroundUser = false;
        ShowLocationPrompt = false;
        IsLocationOff = false;
        StopLocationUpdates();
        _screen = null;
        _screenBeforeDirections = null;
        _browseUserPosition = null;
        _searchedArea = null;
        _searchedScreen = null;
        _drawing = MapDrawing.Empty;
        ForgetEdit();
        SelectChip(null);
        ShowSearchThisArea = false;
        HideResult();
        Scene = Scene with
        {
            AreaPoints = [], IsAreaClosed = false, ShowAreaPoints = false, IsAreaInvalid = false, UserPosition = null
        };
    }

    private async Task LoadCampusesAsync()
    {
        try
        {
            var loaded = await _campusSelection.GetCampusesAsync();
            if (loaded is { Count: > 0 })
            {
                _campuses = loaded;
            }
        }
        catch (Exception exception) when (exception is ApiException or HttpRequestException or OperationCanceledException)
        {
        }
    }

    private async Task StartMapAsync()
    {
        var epoch = _watchEpoch;
        var position = await _location.IsGrantedAsync() ? await ReadPositionAsync() : null;
        if (IsGuest || !_initialized)
        {
            return;
        }

        if (position is not null)
        {
            await WatchPositionAsync(epoch);
        }

        if (_showingRequestedRoom || Mode != MapMode.Browse || _searchedArea is not null || _searchWhenZoomedIn)
        {
            return;
        }

        _aroundUser = position is not null;
        _searchScreenWhenReady = true;
        MoveCamera(position ?? _campusPosition, CampusViewWidthMeters);
    }

    private async Task ResumeLocationAsync()
    {
        var epoch = _watchEpoch;
        if (!await _location.IsGrantedAsync())
        {
            StopLocationUpdates();
            _browseUserPosition = null;
            Scene = Scene with { UserPosition = null };
            return;
        }

        if (Scene.UserPosition is null || IsLocationOff)
        {
            await ReadPositionAsync();
        }

        await WatchPositionAsync(epoch);
    }

    private async Task GoToUserAsync()
    {
        if (IsGuest || !_initialized)
        {
            return;
        }

        var epoch = _watchEpoch;
        if (!await _location.IsGrantedAsync() && !await AskAgainAsync())
        {
            return;
        }

        if (await ReadPositionAsync() is { } position && !IsGuest)
        {
            await WatchPositionAsync(epoch);
            MoveCamera(position, CampusViewWidthMeters);
        }
    }

    private async Task<bool> AskAgainAsync()
    {
        var result = await LocationPermissionFlow.RequestAsync(_location, _preferences);
        if (result.IsGranted)
        {
            return true;
        }

        IsLocationOff = true;
        if (result.ShouldOpenSettings)
        {
            _location.OpenSettings(deviceLocation: false);
        }

        return false;
    }

    private async Task<GeoPoint?> ReadPositionAsync()
    {
        var reading = await _location.GetCurrentAsync();
        if (IsGuest)
        {
            return null;
        }

        IsLocationOff = reading.ServicesOff;
        if (reading.Position is { } position)
        {
            ShowUserPosition(position);
        }

        return reading.Position;
    }

    private Task WatchPositionAsync(int epoch)
    {
        if (epoch != _watchEpoch)
        {
            return Task.CompletedTask;
        }

        _location.PositionChanged -= OnPositionChanged;
        _location.PositionChanged += OnPositionChanged;
        return _location.StartWatchingAsync();
    }

    private void OnPositionChanged(object? sender, GeoPoint position)
    {
        if (!IsGuest)
        {
            IsLocationOff = false;
            ShowUserPosition(position);
        }
    }

    private void ShowUserPosition(GeoPoint position)
    {
        _browseUserPosition = position;
        if (!IsDirecting)
        {
            Scene = Scene with { UserPosition = position };
        }
    }

    private string ResolveCampusId() =>
        !string.IsNullOrWhiteSpace(_criteria.Current.CampusId)
            ? _criteria.Current.CampusId!
            : !string.IsNullOrWhiteSpace(_campusSelection.SelectedCampusId)
                ? _campusSelection.SelectedCampusId
                : ICampusSelectionService.DefaultCampusId;

    private CampusDto? FindCampus(string campusId) =>
        _campusSelection.CachedCampuses?.FirstOrDefault(
            c => string.Equals(c.Id, campusId, StringComparison.Ordinal))
        ?? _campuses?.FirstOrDefault(
            c => string.Equals(c.Id, campusId, StringComparison.Ordinal))
        ?? (_campusSelection.SelectedCampus is { } selected &&
            string.Equals(selected.Id, campusId, StringComparison.Ordinal)
            ? selected
            : null);

    private void ApplyCampus(bool moveCamera)
    {
        _campusId = ResolveCampusId();
        var campus = FindCampus(_campusId);
        _campusPosition = campus is null
            ? CampusDefaults.IctuPosition
            : new GeoPoint(campus.Latitude, campus.Longitude);
        CampusName = campus?.ShortName
            ?? (!string.IsNullOrWhiteSpace(_criteria.Current.CampusDisplayName) &&
                string.Equals(_criteria.Current.CampusId, _campusId, StringComparison.Ordinal)
                    ? _criteria.Current.CampusDisplayName
                    : _campusId);
        Scene = Scene with { Campus = campus is null ? null : new MapMarker(_campusPosition, CampusName) };
        UpdateTexts();

        if (moveCamera)
        {
            MoveCamera(_campusPosition, CampusViewWidthMeters);
        }
    }

    private void MoveCamera(GeoPoint center, double widthMeters) =>
        Camera = new MapCamera(center, widthMeters, ++_cameraVersion);

    private Task OnScreenChangedAsync(MapViewport screen)
    {
        if (IsDirecting)
        {
            return Task.CompletedTask;
        }

        if (_searchScreenWhenReady)
        {
            var searchable = MapGeometry.ViewportArea(screen) is not null;
            if (Camera is { } camera && Contains(screen, camera.Center) && searchable)
            {
                _searchScreenWhenReady = false;
                var aroundUser = _aroundUser;
                _aroundUser = false;
                return aroundUser ? SearchAroundUserAsync(screen, camera.Center) : SearchScreenAsync(screen);
            }

            ShowSearchThisArea = IsBrowsing;
            CanSearchThisArea = searchable;
            return Task.CompletedTask;
        }

        if (_searchWhenZoomedIn)
        {
            if (MapGeometry.ViewportArea(screen) is null)
            {
                return Task.CompletedTask;
            }

            CanSearchThisArea = true;
            return SearchScreenAsync(screen);
        }

        ShowSearchThisArea = IsBrowsing && _searchedScreen is not null &&
                             MapGeometry.HasMovedFrom(_searchedScreen, screen);
        CanSearchThisArea = MapGeometry.ViewportArea(screen) is not null;
        return Task.CompletedTask;
    }

    private static bool Contains(MapViewport screen, GeoPoint point) =>
        point.Latitude >= screen.SouthWest.Latitude && point.Latitude <= screen.NorthEast.Latitude &&
        point.Longitude >= screen.SouthWest.Longitude && point.Longitude <= screen.NorthEast.Longitude;

    private void OnCriteriaChanged(RoomSearchCriteria criteria)
    {
        ActiveFilterCount = criteria.ActiveFilterCount;
        if (IsGuest || !_initialized)
        {
            return;
        }

        if (IsDirecting)
        {
            OnCriteriaChangedWhileDirecting();
            return;
        }

        if (ShowLocationPrompt)
        {
            ApplyCampus(moveCamera: false);
            return;
        }

        var campusChanged = !string.Equals(
            ResolveCampusId(), _campusId, StringComparison.Ordinal);
        if (campusChanged)
        {
            DropSelection();
            ApplyCampus(moveCamera: false);
        }

        switch (Mode)
        {
            case MapMode.Drawing:
                _ = RefreshDrawingAsync();
                break;
            case MapMode.Editing when !campusChanged:
                _staleAfterEdit = true;
                _ = RefreshDrawingAsync();
                break;
            case MapMode.Radius when campusChanged:
                _ = SearchRadiusAsync(_radiusMeters);
                break;
            case MapMode.Area or MapMode.Editing when campusChanged:
                ResetDrawnAreaState();
                SearchAroundCampus();
                break;
            case MapMode.Browse when campusChanged:
                SearchAroundCampus();
                break;
            default:
                if (_searchedArea is not null)
                {
                    _ = SearchAsync(_searchedArea);
                }

                break;
        }
    }

    private void ResetDrawnAreaState()
    {
        _searchedArea = null;
        _searchedScreen = null;
        _searchWhenZoomedIn = false;
        Mode = MapMode.Browse;
        _drawing = MapDrawing.Empty;
        ForgetEdit();
        SelectChip(null);
        Scene = Scene with { AreaPoints = [], IsAreaClosed = false, ShowAreaPoints = false, IsAreaInvalid = false };
    }

    private Task SearchScreenAsync(MapViewport screen)
    {
        _searchedScreen = screen;
        ShowSearchThisArea = false;
        return SearchAsync(MapGeometry.ViewportArea(screen)!);
    }

    private void SearchAroundCampus()
    {
        CancelSearches();
        DropSelection();
        HideResult();
        ShowSearchThisArea = false;
        _aroundUser = false;
        _searchScreenWhenReady = true;
        MoveCamera(_campusPosition, CampusViewWidthMeters);
    }

    private async Task SearchAroundUserAsync(MapViewport screen, GeoPoint user)
    {
        await SearchScreenAsync(screen);

        if (IsBrowsing && _searchedScreen == screen && IsEmptyResult && !Contains(screen, _campusPosition))
        {
            _distanceToCampusKm = HaversineDistanceCalculator.CalculateDistanceKm(
                user.Latitude, user.Longitude, _campusPosition.Latitude, _campusPosition.Longitude);
            UpdateTexts();
            ShowNoRoomsNearby = true;
        }
    }

    private Task SearchRadiusAsync(int meters)
    {
        _radiusMeters = meters;
        SelectChip(meters);
        _drawing = MapDrawing.Empty;
        _searchScreenWhenReady = false;
        ShowSearchThisArea = false;
        var circle = MapGeometry.CircleAround(_campusPosition, meters);
        Scene = Scene with { AreaPoints = circle, IsAreaClosed = true, ShowAreaPoints = false, IsAreaInvalid = false };
        MoveCamera(_campusPosition, meters * RadiusViewFactor);
        return SearchAsync(circle);
    }

    private Task SearchDrawingAsync()
    {
        CancelLiveCount();
        ShowDrawingIssue(null);
        Mode = MapMode.Area;
        Scene = Scene with
        {
            AreaPoints = _drawing.Points, IsAreaClosed = true, ShowAreaPoints = false, IsAreaInvalid = false
        };
        return SearchAsync(_drawing.Points);
    }

    private async Task SearchAsync(IReadOnlyList<GeoPoint> area)
    {
        _searchWhenZoomedIn = false;
        _search?.Cancel();
        var search = _search = new CancellationTokenSource();
        _searchedArea = area;
        _searchError = null;
        ErrorText = string.Empty;
        IsOffline = false;
        HideResult();
        IsSearching = true;

        try
        {
            var request = AreaSearchRequestFactory.Create(_criteria.Current, _campusId, area);
            var result = await _rooms.SearchRoomsInAreaAsync(request, search.Token);

            if (search == _search)
            {
                _resultSort = request.Sort;
                ShowResultOf(result);
            }
        }
        catch (Exception) when (search != _search || search.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _searchError = exception;
            IsOffline = exception is ApiException { IsNetworkError: true };
            ErrorText = ErrorMessageMapper.Map(exception, null);
            DropSelection();
        }
        finally
        {
            if (search == _search)
            {
                IsSearching = false;
            }
        }
    }

    private void ShowResultOf(AreaSearchResultDto result)
    {
        _resultCount = result.TotalCount;
        IsEmptyResult = result.TotalCount == 0;
        IsTruncated = result.Truncated;
        UpdateTexts();
        ShowRooms(result.Items);
        HasResult = true;
    }

    private void HideResult()
    {
        _resultCount = null;
        HasResult = false;
        IsEmptyResult = false;
        IsTruncated = false;
        ShowNoRoomsNearby = false;
        IsSearching = false;
        _searchError = null;
        ErrorText = string.Empty;
        IsOffline = false;
        HideRooms();
    }

    private void CancelSearches()
    {
        _searchWhenZoomedIn = false;
        _search?.Cancel();
        _search = null;
        CancelLiveCount();
    }

    private void CancelLiveCount()
    {
        _liveCount?.Cancel();
        _liveCount = null;
    }

    private async Task RefreshDrawingAsync()
    {
        CancelLiveCount();
        _drawingCount = null;
        _countFailed = false;
        var points = _drawing.Points;
        var issue = points.Count >= GeoPolygon.MinVertices ? _drawing.Issue : null;
        CanUndo = _drawing.CanUndo;
        CanShowRooms = _drawing.Issue is null;
        Scene = Scene with
        {
            AreaPoints = points,
            IsAreaClosed = points.Count >= GeoPolygon.MinVertices,
            ShowAreaPoints = Mode == MapMode.Drawing,
            IsAreaInvalid = issue is not null
        };
        ShowDrawingIssue(issue);
        UpdateTexts();

        if (!CanShowRooms)
        {
            return;
        }

        var count = _liveCount = new CancellationTokenSource();
        try
        {
            await Task.Delay(_liveCountDelay, count.Token);
            var result = await _rooms.SearchRoomsInAreaAsync(
                AreaSearchRequestFactory.Create(_criteria.Current, _campusId, points), count.Token);
            if (count == _liveCount)
            {
                _drawingCount = result.TotalCount;
                UpdateTexts();
            }
        }
        catch (Exception)
        {
            if (count == _liveCount)
            {
                _countFailed = true;
                UpdateTexts();
            }
        }
    }

    private void ShowDrawingIssue(PolygonIssue? issue)
    {
        _drawingIssue = issue;
        DrawErrorText = issue switch
        {
            null => string.Empty,
            PolygonIssue.VertexCount => AppResources.GetString("Map_IssueVertexCount"),
            PolygonIssue.DuplicateVertex => AppResources.GetString("Map_IssueDuplicate"),
            PolygonIssue.SelfIntersecting => AppResources.GetString("Map_IssueCrossing"),
            _ => AppResources.GetString("Map_IssueArea")
        };
    }

    private void SelectChip(int? meters)
    {
        foreach (var chip in RadiusChips)
        {
            chip.IsSelected = chip.Meters == meters;
        }
    }

    private void UpdateTexts()
    {
        var radius = RadiusChip.Format(_radiusMeters);

        if (_resultCount is { } count)
        {
            (ResultText, ResultSubtitle) = Mode switch
            {
                MapMode.Radius => (Counted("Map_Radius", count, radius), Text("Map_RadiusFrom", CampusName)),
                MapMode.Area or MapMode.Editing => (Counted("Map_Area", count), Text("Map_AreaDrawn")),
                _ => (Counted("Map_Rooms", count), string.Empty)
            };
        }

        DrawTitleText = Text(IsEditing ? "Map_Edit_Title" : "Map_Draw_Title");
        DrawHintText = Text(IsEditing ? "Map_Edit_Hint" : "Map_Draw_Hint");
        ShowDrawingIssue(_drawingIssue);
        DrawStatusText = IsEditing ? EditStatus() : DrawingStatus();
        if (_searchError is not null)
        {
            ErrorText = ErrorMessageMapper.Map(_searchError, null);
        }

        foreach (var chip in RadiusChips)
        {
            chip.Description = Text("Map_RadiusChipDescription", chip.Label, CampusName);
        }

        LocationOffText = Text("Map_LocationOff", CampusName);
        ShowCampusRoomsText = Text("Map_NoNearbyShow", CampusName);
        NoRoomsNearbyText = Text(
            "Map_NoNearbyMessage",
            _distanceToCampusKm.ToString(_distanceToCampusKm < 10 ? "N1" : "N0", CultureInfo.CurrentCulture),
            CampusName);

        OnPropertyChanged(nameof(SearchThisAreaText));
        OnPropertyChanged(nameof(ListEmptyText));
        OnPropertyChanged(nameof(CampusChipDescription));
        OnPropertyChanged(nameof(CampusChipText));
        OnPropertyChanged(nameof(FiltersDescription));
    }

    private string DrawingStatus()
    {
        var points = Text("Map_Draw_Points", _drawing.Points.Count, GeoPolygon.MaxVertices);
        return _drawingCount is { } inside ? $"{points} · {Counted("Map_Draw_Inside", inside)}" : points;
    }

    private string EditStatus()
    {
        if (_drawingIssue is not null || _countFailed)
        {
            return string.Empty;
        }

        return _drawingCount is { } inside ? Counted("Map_Draw_Inside", inside) : Text("Map_Edit_Counting");
    }

    private static string Counted(string key, int count, params object[] rest) =>
        Text(key + (count == 1 ? "One" : "Many"), [count, .. rest]);

    private static string Text(string key, params object[] arguments) => string.Format(
        CultureInfo.CurrentCulture, AppResources.GetString(key), arguments);

    private sealed class WeakCriteriaSubscription
    {
        private readonly WeakReference<MapPageModel> _target;
        private readonly ISearchCriteriaStore _store;

        public WeakCriteriaSubscription(MapPageModel target, ISearchCriteriaStore store)
        {
            _target = new WeakReference<MapPageModel>(target);
            _store = store;
            _store.CriteriaChanged += OnChanged;
        }

        private void OnChanged(object? sender, RoomSearchCriteria criteria)
        {
            if (_target.TryGetTarget(out var target))
            {
                target.OnCriteriaChanged(criteria);
                return;
            }

            _store.CriteriaChanged -= OnChanged;
        }
    }
}
