using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.PageModels;

// SCR-MAP-02 / UC-18 (US05): directions are a state of the map screen. The open panel, the drawn area,
// the radius and the search results stay as they were and come back when directions close.
public partial class MapPageModel
{
    // About two street blocks around the user while guidance follows them.
    private const double GuidanceViewWidthMeters = 350;

    private MapViewport? _screenBeforeDirections;
    private GeoPoint? _browseUserPosition;
    private GeoPoint? _followedPosition;
    private long _fittedRouteVersion = -1;
    // Applied when directions close: the map underneath must not search while they are shown.
    private bool _criteriaChangedDuringDirections;
    private string _directionsCampusId = string.Empty;

    public DirectionsPageModel Directions { get; private set; } = null!;

    private bool IsDirecting => Directions.IsOpen;

    /// <summary>
    /// Directions use the whole screen, including the place of the tab bar; editing an area puts its own
    /// bar there.
    /// </summary>
    public bool ShowTabBar => !IsDirecting && !IsEditing;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task StartDirectionsAsync()
    {
        if (IsGuest || !_initialized || IsDirecting || _selected is not { } room)
        {
            return;
        }

        _screenBeforeDirections = _screen;
        _criteriaChangedDuringDirections = false;
        _followedPosition = null;
        _directionsCampusId = _campusId;

        var destination = new GeoPoint(room.Latitude, room.Longitude);
        var label = CultureFormatting.FormatCompactMoney(room.MonthlyRentVnd, TextCulture);
        await Directions.OpenAsync(room.Id, room.Title, destination, label, _campusPosition, CampusName);
    }

    /// <summary>The user dragged or zoomed the map: guidance stops following until asked again.</summary>
    [RelayCommand]
    private void MapMovedByUser()
    {
        if (IsDirecting)
        {
            Directions.NotifyMapPannedCommand.Execute(null);
        }
    }

    private void SyncDirectionsScene()
    {
        var route = Directions.BuildSceneOverlay(out var routeUserPosition);
        Scene = Scene with { Route = route, UserPosition = routeUserPosition ?? _browseUserPosition };

        if (route is not null)
        {
            MoveRouteCamera(route, routeUserPosition);
        }

        NotifyDirectionsShellProperties();
    }

    private void MoveRouteCamera(MapRouteScene route, GeoPoint? userPosition)
    {
        if (route.IsNavigating)
        {
            if (!route.FollowUser)
            {
                // Forgotten, so that asking to follow again moves the camera at once.
                _followedPosition = null;
            }
            else if (userPosition is { } position && position != _followedPosition)
            {
                _followedPosition = position;
                MoveCamera(position, GuidanceViewWidthMeters);
            }

            return;
        }

        _followedPosition = null;
        if (route.Path.Count >= 2 && route.CameraFitVersion != _fittedRouteVersion)
        {
            _fittedRouteVersion = route.CameraFitVersion;
            var (center, width) = RouteCamera.Fit(
                route.Path,
                ScreenAspect(_screenBeforeDirections),
                Directions.NeedsPreciseLocation ? RouteCamera.TallSheetShare : RouteCamera.SheetShare);
            MoveCamera(center, width);
        }
    }

    private static double ScreenAspect(MapViewport? screen)
    {
        if (screen is null)
        {
            return RouteCamera.DefaultAspect;
        }

        var width = MapGeometry.WidthMeters(screen);
        var (_, height) = MapGeometry.OffsetMeters(
            screen.SouthWest, new(screen.NorthEast.Latitude, screen.SouthWest.Longitude));
        return width > 0 ? Math.Abs(height) / width : RouteCamera.DefaultAspect;
    }

    // A campus picked elsewhere moves a preview that starts at the campus; everything else waits.
    private void OnCriteriaChangedWhileDirecting()
    {
        _criteriaChangedDuringDirections = true;
        var campusId = _campusSelection.SelectedCampusId ?? _campusId;
        if (string.Equals(campusId, _directionsCampusId, StringComparison.Ordinal))
        {
            return;
        }

        _directionsCampusId = campusId;
        var campus = _campusSelection.SelectedCampus;
        var position = campus is null ? DefaultCampusPosition : new GeoPoint(campus.Latitude, campus.Longitude);
        _ = Directions.UpdateCampusIfPreviewFromCampusAsync(position, campus?.ShortName ?? campusId);
    }

    private void OnDirectionsClosed()
    {
        _followedPosition = null;
        NotifyDirectionsShellProperties();
        if (IsGuest || !_initialized)
        {
            return;
        }

        // Back to the view the user left, so the same search is still the one on screen.
        if (_screenBeforeDirections is { } screen)
        {
            MoveCamera(screen.Center, MapGeometry.WidthMeters(screen));
        }

        if (_criteriaChangedDuringDirections)
        {
            _criteriaChangedDuringDirections = false;
            OnCriteriaChanged(_criteria.Current);
        }

        _ = ResumeLocationAsync();
    }

    private void NotifyDirectionsShellProperties()
    {
        OnPropertyChanged(nameof(ShowTabBar));
        OnPropertyChanged(nameof(ShowControls));
        OnPropertyChanged(nameof(ShowTopRow));
        OnPropertyChanged(nameof(ShowListButton));
        OnPropertyChanged(nameof(IsNoPanel));
        OnPropertyChanged(nameof(ShowMapBackButton));
        OnPropertyChanged(nameof(ShowPreview));
        OnPropertyChanged(nameof(ShowDetails));
        OnPropertyChanged(nameof(ShowFullDetails));
        OnPropertyChanged(nameof(ShowList));
        OnPropertyChanged(nameof(ShowResultChip));
        OnPropertyChanged(nameof(ShowAreaCard));
        OnPropertyChanged(nameof(ShowEmptyResult));
        OnPropertyChanged(nameof(ShowClearInEmptyState));
        OnPropertyChanged(nameof(ShowLocateButton));
        OnPropertyChanged(nameof(ShowLocationOff));
        OnPropertyChanged(nameof(ShowAreaKept));
        OnPropertyChanged(nameof(ShowDragHint));
        SyncAreaInteraction();
    }
}
