using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.PageModels;

public enum DirectionsState
{
    Closed,
    Loading,
    Preview,
    Navigating,
    Rerouting,
    Arrived,
    Error
}

public sealed record DirectionStepItem(
    ManeuverType Maneuver,
    string Instruction,
    string DistanceText,
    string DurationText,
    bool IsLast);

/// <summary>
/// SCR-MAP-02 / UC-18 (T05.4): state and commands for route preview, active turn-by-turn guidance,
/// off-route rerouting, arrival, coarse-location fallback, and offline/rate-limit recovery.
/// </summary>
public partial class DirectionsPageModel : ObservableObject
{
    private const string LocationAskedKey = "map.locationAsked";
    private const double MinBearingStepMeters = 3.0;
    // Shown on a travel mode that has no route.
    private const string NoDuration = "–";

    private readonly IDirectionsGateway _gateway;
    private readonly ILocationService _location;
    private readonly IScreenService _screen;
    private readonly IPreferencesStore _preferences;
    private readonly TimeSpan _rerouteCooldown;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action _onSceneInvalidated;
    private readonly Action _onClosed;
    private readonly Func<Task> _onUnauthorized;

    private string _roomId = string.Empty;
    private string _roomTitle = string.Empty;
    private GeoPoint _destination = null!;
    private string _destinationLabel = string.Empty;
    private string _campusName = string.Empty;
    private GeoPoint _campusPosition = null!;
    private GeoPoint _originPoint = null!;
    private GeoPoint? _currentPosition;
    private GeoPoint? _previousMovementPoint;

    private DirectionsDto? _motorbikeRoute;
    private DirectionsDto? _walkingRoute;
    private DirectionsDto? _activeRoute;
    private RouteTracker? _tracker;
    private RouteProgress? _lastProgress;
    private Exception? _loadError;
    private bool _rerouteFailedNotice;
    private bool _rerouteInFlight;
    private bool _watchingGuidance;
    private DateTimeOffset _lastRerouteAt = DateTimeOffset.MinValue;
    private int _loadEpoch;
    private long _cameraFitVersion;

    public DirectionsPageModel(
        IDirectionsGateway gateway,
        ILocationService location,
        IScreenService screen,
        IPreferencesStore preferences,
        Action onSceneInvalidated,
        Action onClosed,
        Func<Task> onUnauthorized,
        TimeSpan? rerouteCooldown = null,
        Func<DateTimeOffset>? clock = null)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _location = location ?? throw new ArgumentNullException(nameof(location));
        _screen = screen ?? throw new ArgumentNullException(nameof(screen));
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
        _onSceneInvalidated = onSceneInvalidated ?? throw new ArgumentNullException(nameof(onSceneInvalidated));
        _onClosed = onClosed ?? throw new ArgumentNullException(nameof(onClosed));
        _onUnauthorized = onUnauthorized ?? throw new ArgumentNullException(nameof(onUnauthorized));
        _rerouteCooldown = rerouteCooldown ?? TimeSpan.FromSeconds(15);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(IsOpen), nameof(IsLoading), nameof(IsPreview), nameof(IsNavigating), nameof(IsRerouting),
        nameof(IsArrived), nameof(HasError), nameof(CanStart), nameof(ShowReCentre),
        nameof(ShowEstimateNote), nameof(ShowFallbackBanner), nameof(ShowRouteBanner), nameof(ShowBottomBar))]
    [NotifyPropertyChangedFor(nameof(ShowRouteDetails), nameof(NeedsPreciseLocation), nameof(ShowTripCard))]
    public partial DirectionsState State { get; set; } = DirectionsState.Closed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMotorbike), nameof(IsWalking), nameof(ShowEstimateNote))]
    public partial TravelMode SelectedMode { get; set; } = TravelMode.Motorbike;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsPreciseLocation), nameof(CanStart))]
    public partial bool HasPreciseLocation { get; set; }

    [ObservableProperty]
    public partial bool OriginIsUserLocation { get; set; }

    [ObservableProperty]
    public partial bool ServicesOff { get; set; }

    [ObservableProperty]
    public partial string OriginText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DestinationText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MotorbikeChipDescription))]
    public partial string MotorbikeDurationText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WalkingChipDescription))]
    public partial string WalkingDurationText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DurationText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DistanceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FallbackMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsFallback { get; set; }

    [ObservableProperty]
    public partial string RemainingDurationText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RemainingStatsText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NextTurnDescription))]
    public partial string DistanceToTurnText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NextTurnDescription))]
    public partial string NextTurnInstruction { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ManeuverType NextTurnManeuver { get; set; } = ManeuverType.Continue;

    [ObservableProperty]
    public partial string FollowingInstruction { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ManeuverType FollowingTurnManeuver { get; set; } = ManeuverType.Continue;

    [ObservableProperty]
    public partial bool HasFollowingStep { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRouteBanner))]
    public partial string RouteBannerText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ErrorText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsOffline { get; set; }

    [ObservableProperty]
    public partial string ArrivedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ArrivedSubtitleText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsStepsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowReCentre))]
    public partial bool FollowUser { get; set; } = true;

    [ObservableProperty]
    public partial double? HeadingDegrees { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<DirectionStepItem> Steps { get; set; } = [];

    public bool IsOpen => State != DirectionsState.Closed;

    public bool IsLoading => State == DirectionsState.Loading;

    public bool IsPreview => State == DirectionsState.Preview;

    public bool IsNavigating => State is DirectionsState.Navigating or DirectionsState.Rerouting;

    public bool IsRerouting => State == DirectionsState.Rerouting;

    public bool IsArrived => State == DirectionsState.Arrived;

    public bool HasError => State == DirectionsState.Error;

    /// <summary>The from/to bar gives way to the turn banner while guidance runs.</summary>
    public bool ShowTripCard => IsLoading || IsPreview || HasError;

    public string MotorbikeChipDescription => $"{AppResources.GetString("Dir_Motorbike", Culture)}, {MotorbikeDurationText}";

    public string WalkingChipDescription => $"{AppResources.GetString("Dir_Walking", Culture)}, {WalkingDurationText}";

    public string NextTurnDescription => $"{DistanceToTurnText}, {NextTurnInstruction}";

    public bool IsMotorbike => SelectedMode == TravelMode.Motorbike;

    public bool IsWalking => SelectedMode == TravelMode.Walking;

    public bool NeedsPreciseLocation => IsPreview && !HasPreciseLocation;

    /// <summary>Guidance needs a real route and the user's precise position (BR-DIR-02, UC-18 A1).</summary>
    public bool CanStart => IsPreview && HasPreciseLocation && IsDrivable(_activeRoute);

    /// <summary>Duration, distance, summary and steps exist only for a real route (UC-18 E1).</summary>
    public bool ShowRouteDetails => IsPreview && IsDrivable(_activeRoute);

    public bool ShowEstimateNote => ShowRouteDetails && SelectedMode == TravelMode.Motorbike;

    public bool ShowFallbackBanner => IsPreview && IsFallback && _activeRoute is not null;

    public bool ShowRouteBanner => (IsRerouting || _rerouteFailedNotice) && RouteBannerText.Length > 0;

    public bool ShowReCentre => IsNavigating && !FollowUser;

    public bool ShowBottomBar => IsNavigating;

    public async Task OpenAsync(
        string roomId,
        string roomTitle,
        GeoPoint destination,
        string destinationLabel,
        GeoPoint campusPosition,
        string campusName)
    {
        _roomId = roomId;
        _roomTitle = roomTitle;
        _destination = destination;
        _destinationLabel = destinationLabel;
        _campusPosition = campusPosition;
        _campusName = campusName;

        SelectedMode = TravelMode.Motorbike;
        IsStepsOpen = false;
        FollowUser = true;
        DestinationText = roomTitle;
        _rerouteFailedNotice = false;
        RouteBannerText = string.Empty;
        // Nothing of an earlier visit may show while the new routes are loading.
        OriginIsUserLocation = false;
        HasPreciseLocation = false;
        IsFallback = false;
        _currentPosition = null;
        OriginText = string.Empty;
        MotorbikeDurationText = NoDuration;
        WalkingDurationText = NoDuration;

        await LoadRoutesFromBestOriginAsync();
    }

    public async Task UpdateCampusIfPreviewFromCampusAsync(GeoPoint campusPosition, string campusName)
    {
        _campusPosition = campusPosition;
        _campusName = campusName;

        if (!IsOpen || OriginIsUserLocation || IsNavigating || IsArrived)
        {
            return;
        }

        await LoadRoutesFromBestOriginAsync();
    }

    public async Task ResumeAsync()
    {
        if (!IsOpen)
        {
            return;
        }

        if (IsNavigating)
        {
            _screen.SetKeepScreenOn(true);
            await StartGuidanceWatchingAsync();
            return;
        }

        if ((IsPreview || HasError) && !HasPreciseLocation && await _location.IsPreciseGrantedAsync() &&
            // Asking takes a moment, in which the screen may have been closed.
            (IsPreview || HasError))
        {
            await LoadRoutesFromBestOriginAsync();
        }
    }

    public void Pause()
    {
        if (!IsOpen)
        {
            return;
        }

        StopGuidanceWatching();
        _screen.SetKeepScreenOn(false);
    }

    public void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        _loadEpoch++;
        StopGuidanceWatching();
        _screen.SetKeepScreenOn(false);
        _motorbikeRoute = null;
        _walkingRoute = null;
        _activeRoute = null;
        _tracker = null;
        _lastProgress = null;
        _loadError = null;
        _rerouteFailedNotice = false;
        _rerouteInFlight = false;
        _currentPosition = null;
        _previousMovementPoint = null;

        IsStepsOpen = false;
        FollowUser = true;
        IsFallback = false;
        Steps = [];
        RouteBannerText = string.Empty;
        ErrorText = string.Empty;
        State = DirectionsState.Closed;

        _onSceneInvalidated();
        _onClosed();
    }

    public bool HandleBack()
    {
        if (!IsOpen)
        {
            return false;
        }

        if (IsStepsOpen)
        {
            IsStepsOpen = false;
            return true;
        }

        if (State is DirectionsState.Navigating or DirectionsState.Rerouting or DirectionsState.Arrived)
        {
            ReturnToPreview();
            return true;
        }

        Close();
        return true;
    }

    public void RefreshLanguage()
    {
        if (!IsOpen)
        {
            return;
        }

        UpdateTexts();
    }

    public MapRouteScene? BuildSceneOverlay(out GeoPoint? userPositionOverride)
    {
        userPositionOverride = OriginIsUserLocation ? (_currentPosition ?? _originPoint) : null;
        if (!IsOpen)
        {
            return null;
        }

        // A fallback has no route, only the straight line; nothing is drawn while loading.
        GeoPoint[] path = _activeRoute switch
        {
            null => [],
            { } route when IsDrivable(route) =>
                [.. route.Path.Select(p => new GeoPoint(p.Latitude, p.Longitude))],
            _ => [_originPoint, _destination]
        };

        return new MapRouteScene(
            Path: path,
            TraversedSegmentIndex: IsNavigating && _lastProgress is not null ? _lastProgress.SegmentIndex : 0,
            TraversedSplitPoint: IsNavigating && _lastProgress is not null ? _lastProgress.SnappedPosition : null,
            Destination: _destination,
            DestinationLabel: _destinationLabel,
            IsFallback: _activeRoute?.IsFallback ?? false,
            IsNavigating: IsNavigating,
            HeadingDegrees: HeadingDegrees,
            FollowUser: FollowUser,
            CameraFitVersion: _cameraFitVersion);
    }

    [RelayCommand]
    private async Task SelectModeAsync(TravelMode mode)
    {
        if (!IsPreview || mode == TravelMode.Bus || SelectedMode == mode)
        {
            return;
        }

        SelectedMode = mode;
        var cached = mode == TravelMode.Motorbike ? _motorbikeRoute : _walkingRoute;
        if (cached is not null)
        {
            ApplyPreviewRoute(cached, refitCamera: true);
            return;
        }

        await LoadRoutesFromBestOriginAsync();
    }

    [RelayCommand]
    private async Task StartGuidanceAsync()
    {
        if (!CanStart || _activeRoute is not { } route)
        {
            return;
        }

        _tracker = new RouteTracker(route, _destination);
        _lastProgress = _tracker.Update(_currentPosition ?? _originPoint);
        _previousMovementPoint = _currentPosition ?? _originPoint;
        // Until the user has moved, the arrow points along the first stretch of the route.
        HeadingDegrees = ComputeBearingDegrees(
            new(route.Path[0].Latitude, route.Path[0].Longitude),
            new(route.Path[1].Latitude, route.Path[1].Longitude));
        _rerouteFailedNotice = false;
        RouteBannerText = string.Empty;
        FollowUser = true;
        IsStepsOpen = false;

        if (_lastProgress.HasArrived)
        {
            EnterArrivedState();
            return;
        }

        State = DirectionsState.Navigating;
        UpdateActiveTexts(_lastProgress);
        _screen.SetKeepScreenOn(true);
        await StartGuidanceWatchingAsync();
        _onSceneInvalidated();
    }

    [RelayCommand]
    private void OpenSteps()
    {
        if ((IsPreview || IsNavigating) && IsDrivable(_activeRoute))
        {
            IsStepsOpen = true;
        }
    }

    [RelayCommand]
    private void CloseSteps() => IsStepsOpen = false;

    /// <summary>The arrow of the from/to bar does what the Back button does.</summary>
    [RelayCommand]
    private void Back() => HandleBack();

    [RelayCommand]
    private void EndGuidance() => Close();

    [RelayCommand]
    private void ReCentre()
    {
        if (!IsNavigating)
        {
            return;
        }

        FollowUser = true;
        _onSceneInvalidated();
    }

    [RelayCommand]
    private void NotifyMapPanned()
    {
        if (IsNavigating && FollowUser)
        {
            FollowUser = false;
            _onSceneInvalidated();
        }
    }

    [RelayCommand]
    private Task RetryAsync() => HasError ? LoadRoutesFromBestOriginAsync() : Task.CompletedTask;

    [RelayCommand]
    private async Task TurnOnPreciseLocationAsync()
    {
        if (!NeedsPreciseLocation)
        {
            return;
        }

        if (ServicesOff)
        {
            _location.OpenSettings(deviceLocation: true);
            return;
        }

        var askedBefore = _preferences.GetString(LocationAskedKey) is not null;
        var rationaleBefore = _location.ShouldShowRationale();
        _preferences.SetString(LocationAskedKey, "1");
        await _location.RequestAsync();
        var precise = await _location.IsPreciseGrantedAsync();
        // Closed meanwhile, or already reloading because the app came back with the permission.
        if (!NeedsPreciseLocation)
        {
            return;
        }

        if (precise)
        {
            await LoadRoutesFromBestOriginAsync();
            return;
        }

        // BR-LOC-01: only when the system showed no dialog can the settings still change the answer; a
        // user who has just said no is left where they are.
        if (LocationPermissionFlow.NeedsSettings(askedBefore, rationaleBefore, _location.ShouldShowRationale()))
        {
            _location.OpenSettings(deviceLocation: false);
        }
    }

    private void ReturnToPreview()
    {
        // A new route still on its way belongs to the guidance that just ended.
        _loadEpoch++;
        StopGuidanceWatching();
        _screen.SetKeepScreenOn(false);
        _tracker = null;
        _lastProgress = null;
        _rerouteFailedNotice = false;
        RouteBannerText = string.Empty;
        IsStepsOpen = false;
        FollowUser = true;
        State = DirectionsState.Preview;
        if (_activeRoute is not null)
        {
            ApplyPreviewRoute(_activeRoute, refitCamera: true);
        }
        else
        {
            _onSceneInvalidated();
        }
    }

    private async Task LoadRoutesFromBestOriginAsync()
    {
        var epoch = ++_loadEpoch;
        IsStepsOpen = false;
        State = DirectionsState.Loading;
        ErrorText = string.Empty;
        IsOffline = false;
        _loadError = null;
        _motorbikeRoute = null;
        _walkingRoute = null;
        _activeRoute = null;
        IsFallback = false;
        NotifyRouteProperties();
        _onSceneInvalidated();

        var precise = await _location.IsPreciseGrantedAsync();
        LocationReading reading = new(null);
        if (precise)
        {
            reading = await _location.GetCurrentAsync();
        }

        if (epoch != _loadEpoch)
        {
            return;
        }

        ServicesOff = reading.ServicesOff;
        if (precise && !reading.ServicesOff && reading.Position is { } userPos)
        {
            HasPreciseLocation = true;
            OriginIsUserLocation = true;
            _originPoint = userPos;
            _currentPosition = userPos;
        }
        else
        {
            HasPreciseLocation = false;
            OriginIsUserLocation = false;
            _originPoint = _campusPosition;
            _currentPosition = null;
        }

        UpdateOriginAndDestinationTexts();

        var originDto = new GeoPointDto(_originPoint.Latitude, _originPoint.Longitude);
        var motoTask = TryFetchAsync(new DirectionsRequest(originDto, TravelMode.Motorbike));
        var walkTask = TryFetchAsync(new DirectionsRequest(originDto, TravelMode.Walking));
        await Task.WhenAll(motoTask, walkTask);

        if (epoch != _loadEpoch)
        {
            return;
        }

        var (motoRoute, motoError) = motoTask.Result;
        var (walkRoute, walkError) = walkTask.Result;

        if (IsUnauthorized(motoError) || IsUnauthorized(walkError))
        {
            Close();
            await _onUnauthorized();
            return;
        }

        _motorbikeRoute = motoRoute;
        _walkingRoute = walkRoute;

        var selected = SelectedMode == TravelMode.Motorbike ? motoRoute : walkRoute;
        if (selected is null && motoRoute is null && walkRoute is null)
        {
            _loadError = (SelectedMode == TravelMode.Motorbike ? motoError : walkError) ?? motoError ?? walkError;
            IsOffline = _loadError is ApiException { IsNetworkError: true };
            ErrorText = ErrorMessageMapper.Map(_loadError, Culture);
            State = DirectionsState.Error;
            _onSceneInvalidated();
            return;
        }

        if (selected is null)
        {
            SelectedMode = motoRoute is not null ? TravelMode.Motorbike : TravelMode.Walking;
            selected = motoRoute ?? walkRoute;
        }

        State = DirectionsState.Preview;
        ApplyPreviewRoute(selected!, refitCamera: true);
    }

    private async Task<(DirectionsDto? Route, Exception? Error)> TryFetchAsync(DirectionsRequest request)
    {
        try
        {
            var route = await _gateway.GetRoomDirectionsAsync(_roomId, request);
            return (route, null);
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or OperationCanceledException)
        {
            return (null, ex);
        }
    }

    private void ApplyPreviewRoute(DirectionsDto route, bool refitCamera)
    {
        _activeRoute = route;
        IsFallback = route.IsFallback;
        if (refitCamera)
        {
            _cameraFitVersion++;
        }

        UpdatePreviewTexts(route);
        // The route is not an observable property, so what depends on it is announced here.
        NotifyRouteProperties();
        _onSceneInvalidated();
    }

    private void NotifyRouteProperties()
    {
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(ShowRouteDetails));
        OnPropertyChanged(nameof(ShowEstimateNote));
        OnPropertyChanged(nameof(ShowFallbackBanner));
    }

    private static bool IsDrivable(DirectionsDto? route) => route is { IsFallback: false, Path.Count: >= 2 };

    private async Task StartGuidanceWatchingAsync()
    {
        if (!_watchingGuidance)
        {
            _watchingGuidance = true;
            _location.ReadingChanged += OnLocationReadingChanged;
        }

        await _location.StartWatchingAsync(highAccuracy: true);
    }

    private void StopGuidanceWatching()
    {
        if (_watchingGuidance)
        {
            _watchingGuidance = false;
            _location.ReadingChanged -= OnLocationReadingChanged;
        }

        _location.StopWatching();
    }

    private void OnLocationReadingChanged(object? sender, LocationReading reading)
    {
        if (!IsNavigating || _tracker is null || reading.Position is not { } position)
        {
            return;
        }

        var progress = _tracker.Update(position, reading.AccuracyMeters);
        if (progress.IsReadingIgnored)
        {
            return;
        }

        TurnTheArrow(position);
        _currentPosition = position;
        _lastProgress = progress;

        if (progress.HasArrived)
        {
            EnterArrivedState();
            return;
        }

        if (progress.IsOffRoute)
        {
            var now = _clock();
            if (!_rerouteInFlight && now - _lastRerouteAt >= _rerouteCooldown)
            {
                _ = RerouteAsync(position, _loadEpoch);
            }
        }
        else if (_rerouteFailedNotice)
        {
            _rerouteFailedNotice = false;
            RouteBannerText = string.Empty;
        }

        UpdateActiveTexts(progress);
        _onSceneInvalidated();
    }

    // The direction actually travelled. The platform's course stays at zero on some devices, and
    // means nothing while the user stands still; short jitters are ignored.
    private void TurnTheArrow(GeoPoint position)
    {
        if (_previousMovementPoint is not { } previous)
        {
            _previousMovementPoint = position;
        }
        else if (MapGeometry.DistanceMeters(previous, position) >= MinBearingStepMeters)
        {
            HeadingDegrees = ComputeBearingDegrees(previous, position);
            _previousMovementPoint = position;
        }
    }

    private async Task RerouteAsync(GeoPoint origin, int epoch)
    {
        _rerouteInFlight = true;
        _lastRerouteAt = _clock();
        _rerouteFailedNotice = false;
        State = DirectionsState.Rerouting;
        RouteBannerText = AppResources.GetString("Dir_OffRouteRerouting", Culture);
        _onSceneInvalidated();

        try
        {
            var newRoute = await _gateway.GetRoomDirectionsAsync(
                _roomId,
                new DirectionsRequest(new GeoPointDto(origin.Latitude, origin.Longitude), SelectedMode));

            if (epoch != _loadEpoch || !IsNavigating)
            {
                return;
            }

            // UC-18 A2: a straight line is no route to follow, so the old one stays.
            if (!IsDrivable(newRoute))
            {
                KeepRouteAfterFailedReroute(AppResources.GetString("Dir_RerouteFailed", Culture));
                return;
            }

            _activeRoute = newRoute;
            if (SelectedMode == TravelMode.Motorbike)
            {
                _motorbikeRoute = newRoute;
            }
            else
            {
                _walkingRoute = newRoute;
            }

            _tracker = new RouteTracker(newRoute, _destination);
            _lastProgress = _tracker.Update(origin);
            RouteBannerText = string.Empty;
            State = DirectionsState.Navigating;
            UpdatePreviewTexts(newRoute);
            UpdateActiveTexts(_lastProgress);
            _onSceneInvalidated();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or OperationCanceledException)
        {
            if (epoch != _loadEpoch || !IsNavigating)
            {
                return;
            }

            if (IsUnauthorized(ex))
            {
                Close();
                await _onUnauthorized();
                return;
            }

            KeepRouteAfterFailedReroute(ex is ApiException { ErrorCode: ProblemCodes.RateLimited }
                ? ErrorMessageMapper.Map(ex, Culture)
                : AppResources.GetString("Dir_RerouteFailed", Culture));
        }
        finally
        {
            _rerouteInFlight = false;
        }
    }

    // UC-18 A2: keep the existing route on screen and show a non-blocking status message.
    private void KeepRouteAfterFailedReroute(string message)
    {
        _rerouteFailedNotice = true;
        RouteBannerText = message;
        State = DirectionsState.Navigating;
        _onSceneInvalidated();
    }

    private void EnterArrivedState()
    {
        StopGuidanceWatching();
        _screen.SetKeepScreenOn(false);
        IsStepsOpen = false;
        RouteBannerText = string.Empty;
        _rerouteFailedNotice = false;
        State = DirectionsState.Arrived;
        UpdateArrivedTexts();
        _onSceneInvalidated();
    }

    private void UpdateTexts()
    {
        UpdateOriginAndDestinationTexts();
        if (_activeRoute is not null)
        {
            UpdatePreviewTexts(_activeRoute);
        }

        if (IsNavigating && _lastProgress is not null)
        {
            UpdateActiveTexts(_lastProgress);
        }

        if (IsRerouting)
        {
            RouteBannerText = AppResources.GetString("Dir_OffRouteRerouting", Culture);
        }
        else if (_rerouteFailedNotice)
        {
            RouteBannerText = AppResources.GetString("Dir_RerouteFailed", Culture);
        }

        if (IsArrived)
        {
            UpdateArrivedTexts();
        }

        if (HasError && _loadError is not null)
        {
            ErrorText = ErrorMessageMapper.Map(_loadError, Culture);
        }
    }

    private void UpdateOriginAndDestinationTexts()
    {
        OriginText = OriginIsUserLocation
            ? AppResources.GetString("Dir_YourLocation", Culture)
            : _campusName;
        DestinationText = _roomTitle;
    }

    private void UpdatePreviewTexts(DirectionsDto route)
    {
        var culture = Culture;
        MotorbikeDurationText = IsDrivable(_motorbikeRoute)
            ? DirectionTexts.FormatDuration(_motorbikeRoute!.DurationSeconds, culture)
            : NoDuration;
        WalkingDurationText = IsDrivable(_walkingRoute)
            ? DirectionTexts.FormatDuration(_walkingRoute!.DurationSeconds, culture)
            : NoDuration;

        var drivable = IsDrivable(route);
        DurationText = drivable ? DirectionTexts.FormatDuration(route.DurationSeconds, culture) : string.Empty;
        DistanceText = drivable
            ? $"({DirectionTexts.FormatDistance(route.DistanceMeters, culture)})"
            : string.Empty;
        SummaryText = drivable ? DirectionTexts.FormatSummary(route.Steps, culture) : string.Empty;
        FallbackMessage = route.IsFallback
            ? string.Format(
                culture,
                AppResources.GetString("Dir_FallbackRoute", culture),
                DirectionTexts.FormatDistance(route.StraightLineMeters, culture))
            : string.Empty;

        Steps = route.Steps
            .Select((step, idx) => new DirectionStepItem(
                step.Maneuver,
                DirectionTexts.FormatStepInstruction(step, culture),
                step.DistanceMeters > 0 ? DirectionTexts.FormatDistance(step.DistanceMeters, culture) : string.Empty,
                step.DurationSeconds > 0 ? DirectionTexts.FormatDuration(step.DurationSeconds, culture) : string.Empty,
                idx == route.Steps.Count - 1))
            .ToArray();
    }

    private void UpdateActiveTexts(RouteProgress progress)
    {
        var culture = Culture;
        RemainingDurationText = DirectionTexts.FormatDuration(progress.RemainingDurationSeconds, culture);
        var eta = DirectionTexts.FormatArrivalTime(_clock().ToLocalTime(), progress.RemainingDurationSeconds, culture);
        var left = string.Format(
            culture,
            AppResources.GetString("Dir_RemainingStats", culture),
            DirectionTexts.FormatDistance(progress.RemainingDistanceMeters, culture),
            eta);
        RemainingStatsText = left;

        DistanceToTurnText = DirectionTexts.FormatDistance(progress.DistanceToNextTurnMeters, culture);
        if (progress.CurrentTurnStep is { } nextStep)
        {
            NextTurnManeuver = nextStep.Maneuver;
            // Still some way off, the last step is not "you have arrived" yet.
            NextTurnInstruction = nextStep.Maneuver == ManeuverType.Arrive
                ? AppResources.GetString("Dir_Step_ArriveAhead", culture)
                : DirectionTexts.FormatStepInstruction(nextStep, culture);
        }

        if (progress.FollowingStep is { } following)
        {
            HasFollowingStep = true;
            FollowingTurnManeuver = following.Maneuver;
            FollowingInstruction = DirectionTexts.FormatThenInstruction(
                following, progress.FollowingStepDistanceMeters, culture);
        }
        else
        {
            HasFollowingStep = false;
            FollowingInstruction = string.Empty;
        }
    }

    private void UpdateArrivedTexts()
    {
        ArrivedText = AppResources.GetString("Dir_ArrivedTitle", Culture);
        ArrivedSubtitleText = AppResources.GetString("Dir_ArrivedSubtitle", Culture);
    }

    private static bool IsUnauthorized(Exception? ex) =>
        ex is ApiException { StatusCode: HttpStatusCode.Unauthorized };

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentCulture;

    private static double ComputeBearingDegrees(GeoPoint from, GeoPoint to)
    {
        var lat1 = from.Latitude * Math.PI / 180.0;
        var lat2 = to.Latitude * Math.PI / 180.0;
        var dLon = (to.Longitude - from.Longitude) * Math.PI / 180.0;
        var y = Math.Sin(dLon) * Math.Cos(lat2);
        var x = Math.Cos(lat1) * Math.Sin(lat2) - Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(dLon);
        var deg = Math.Atan2(y, x) * 180.0 / Math.PI;
        return (deg + 360.0) % 360.0;
    }
}
