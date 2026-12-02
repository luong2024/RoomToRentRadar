using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Maui.Controls.Maps;
using Microsoft.Maui.Maps;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Shared.Services;
using RoomToRentRadar.ViewModels.MapSearch;
using RoomToRentRadar.Views.Authentication;
#if ANDROID
using Android.Gms.Maps;
using Android.Gms.Maps.Model;
using Microsoft.Maui.Maps.Handlers;
#endif

namespace RoomToRentRadar.Views.MapSearch;

public partial class MapSearchPage : ContentPage
{
    private readonly DrawingCanvasDrawable _drawable = new();
    private int _draggedAnchorIndex = -1;
    private readonly MapSearchViewModel _viewModel;
    private readonly SavedMapAreaActions _savedAreaActions;
    private readonly IAuthenticationSessionService _authenticationSession;
    private readonly ILogger<MapSearchPage> _logger;
    private bool _openingRoomDetail;
#if ANDROID
    private GoogleMap? _lightMap;
#endif

    // Shell can create this page through its XAML DataTemplate.
    public MapSearchPage() : this(
        Application.Current?.Handler?.MauiContext?.Services
        ?? IPlatformApplication.Current?.Services
        ?? throw new InvalidOperationException("Map Search services are unavailable."))
    {
    }

    private MapSearchPage(IServiceProvider services) : this(
        services.GetRequiredService<MapSearchViewModel>(),
        services.GetRequiredService<IAuthenticationSessionService>(),
        services.GetRequiredService<IErrorHandler>(),
        services.GetService<ILogger<MapSearchPage>>())
    {
    }

    public MapSearchPage(
        MapSearchViewModel viewModel,
        IAuthenticationSessionService authenticationSession,
        IErrorHandler errorHandler,
        ILogger<MapSearchPage>? logger = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _authenticationSession = authenticationSession;
        _logger = logger ?? NullLogger<MapSearchPage>.Instance;
        _savedAreaActions = new SavedMapAreaActions(
            this, viewModel, authenticationSession, MoveToSavedBoundary, SynchronizeMapSession);
        BindingContext = viewModel;
        BottomNavigation.TabCommand = ShellNavigationService.CreateBottomTabCommand();

        viewModel.OnNavigateBackRequested = async () =>
        {
            if (Shell.Current is not { } shell)
                return;

            try
            {
                await ShellNavigationService.NavigateAsync(shell, AppRoutes.Explore);
            }
            catch (Exception ex)
            {
                errorHandler.HandleError(ex);
            }
        };

        CanvasView.Drawable = _drawable;

        SearchMap.Loaded += OnSearchMapLoaded;
        SearchMap.PropertyChanged += OnMapPropertyChanged;
        CanvasView.SizeChanged += (_, _) => RefreshBoundary();
        RefreshBoundary();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    protected override void OnAppearing()
    {
        _authenticationSession.CurrentUserChanged -= OnCurrentUserChanged;
        _authenticationSession.CurrentUserChanged += OnCurrentUserChanged;
        SynchronizeMapSession();
        base.OnAppearing();
    }

    protected override async void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        SynchronizeMapSession();
        await _savedAreaActions.ResumeAsync(args.PreviousPage is AuthPage);
    }

    protected override bool OnBackButtonPressed()
    {
        if (_viewModel.HandleBackCommand.CanExecute(null))
            _viewModel.HandleBackCommand.Execute(null);
        return true;
    }

    protected override void OnDisappearing()
    {
        _authenticationSession.CurrentUserChanged -= OnCurrentUserChanged;
        base.OnDisappearing();
        _viewModel.CancelSearch();
        if (_viewModel.IsInteractingMode)
            _viewModel.CancelDrawing();
    }

    private void OnCurrentUserChanged(object? sender, AuthUser? user) =>
        MainThread.BeginInvokeOnMainThread(SynchronizeMapSession);

    private void SynchronizeMapSession()
    {
        var accountId = _authenticationSession.IsAuthenticated ? _authenticationSession.CurrentUser?.Id : null;
        if (_viewModel.SynchronizeSession(accountId, _authenticationSession.SessionEpoch))
        {
            _savedAreaActions.DiscardPendingAction();
            MoveToDefaultRegion();
        }
    }

    private void OnSearchMapLoaded(object? sender, EventArgs e)
    {
        SynchronizeMapSession();
        if (_viewModel.HasDrawnPolygon)
        {
            MoveToSavedBoundary(_viewModel.PolygonCoordinates);
            return;
        }

        MoveToDefaultRegion();
        _ = InitializeUserLocationAsync();
    }

    private void MoveToDefaultRegion() =>
        SearchMap.MoveToRegion(MapSpan.FromCenterAndRadius(
            new Location(MapSearchViewModel.DefaultLatitude, MapSearchViewModel.DefaultLongitude),
            Distance.FromKilometers(MapSearchViewModel.DefaultDistanceKm)));

    private async Task InitializeUserLocationAsync()
    {
        try
        {
            var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            if (status != PermissionStatus.Granted)
            {
                status = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
            }

            if (status == PermissionStatus.Granted)
            {
                var request = new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(5));
                var location = await Geolocation.Default.GetLocationAsync(request);
                if (location is not null)
                {
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        var userSpan = MapSpan.FromCenterAndRadius(
                            location,
                            Distance.FromKilometers(MapSearchViewModel.DefaultDistanceKm));
                        if (!_viewModel.HasDrawnPolygon && !_viewModel.IsInteractingMode)
                            SearchMap.MoveToRegion(userSpan);
                    });
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to retrieve user location: {ex.Message}");
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MapSearchViewModel.Rooms) or nameof(MapSearchViewModel.IsInteractingMode))
            RefreshRoomPins();

        if (e.PropertyName is nameof(MapSearchViewModel.IsDrawingMode) or
            nameof(MapSearchViewModel.IsEditingMode) or nameof(MapSearchViewModel.HasDrawnPolygon))
        {
            if (_viewModel?.IsEditingMode != true)
            {
                _draggedAnchorIndex = -1;
                _drawable.DraggingAnchorIndex = -1;
            }

            RefreshBoundary();
        }
    }

    private void RefreshRoomPins() =>
        SearchMap.ReplacePins(_viewModel.IsInteractingMode ? [] : _viewModel.Rooms.Select(CreateRoomPin));

    private Pin CreateRoomPin(MapSearchRoom room)
    {
#if ANDROID
        Pin pin = new RoomPricePin(room.PriceTag);
#else
        var pin = new Pin();
#endif
        pin.Type = PinType.SearchResult;
        pin.Label = room.Title;
        pin.Address = room.Address;
        pin.Location = new Location(room.Latitude, room.Longitude);
        pin.MarkerClicked += (_, args) =>
        {
            args.HideInfoWindow = true;
            if (_viewModel.Rooms.Contains(room))
                _viewModel.SelectedRoom = room;
        };
        return pin;
    }

    private void OnClosePreviewClicked(object? sender, EventArgs e) => _viewModel.SelectedRoom = null;

    private async void OnRoomPreviewTapped(object? sender, TappedEventArgs e)
    {
        SynchronizeMapSession();
        if (_openingRoomDetail || _viewModel.SelectedRoom is not { } room || Shell.Current is not { } shell)
            return;

        _openingRoomDetail = true;
        try
        {
            await shell.GoToAsync($"{AppRoutes.RoomDetail}?id={Uri.EscapeDataString(room.Id)}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not open room details for {RoomId} from Map Search.", room.Id);
            try
            {
                await DisplayAlertAsync("Navigation error", "Could not open room details. Please try again.", "OK");
            }
            catch (Exception alertError)
            {
                _logger.LogWarning(alertError, "Could not show the Map Search navigation error.");
            }
        }
        finally
        {
            _openingRoomDetail = false;
        }
    }

    private async void OnSaveAreaClicked(object? sender, EventArgs e) =>
        await _savedAreaActions.SaveAsync();

    private async void OnSavedAreasClicked(object? sender, EventArgs e) =>
        await _savedAreaActions.ManageAsync();

    private void MoveToSavedBoundary(IReadOnlyList<GeoCoordinate> boundary)
    {
        double south = boundary.Min(point => point.Latitude);
        double north = boundary.Max(point => point.Latitude);
        double west = boundary.Min(point => point.Longitude);
        double east = boundary.Max(point => point.Longitude);
        var center = new Location((south + north) / 2, (west + east) / 2);
        SearchMap.MoveToRegion(new MapSpan(center, (north - south) * 1.5, (east - west) * 1.5));
    }

    private void OnMapPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SearchMap.VisibleRegion))
        {
#if ANDROID
            if (SearchMap.Handler is MapHandler { Map: { } map } && !ReferenceEquals(map, _lightMap))
            {
                _lightMap = map;
                map.MapColorScheme = MapColorScheme.Light;
            }
#endif
            RefreshBoundary();
        }
    }

    private void RefreshBoundary()
    {
        if (_viewModel is null)
            return;

        _drawable.IsEditingMode = _viewModel.IsEditingMode;
        CanvasView.InputTransparent = !_viewModel.IsInteractingMode;
        CanvasView.IsVisible = _viewModel.IsInteractingMode || _viewModel.HasDrawnPolygon;
        CanvasView.BackgroundColor = _viewModel.IsInteractingMode
            ? Color.FromArgb("#0A2563EB")
            : Colors.Transparent;

        if (!_viewModel.IsDrawingMode)
            _drawable.Clear();

        var boundary = _viewModel.HasDrawnPolygon && !_viewModel.IsDrawingMode
            ? ConvertGeoLocationsToScreenPoints(_viewModel.PolygonCoordinates)
            : new List<PointF>();
        _drawable.SetAnchors(boundary);
        CanvasView.Invalidate();
    }

    private void OnCanvasStart(object? sender, TouchEventArgs e)
    {
        if (e.Touches.Length == 0 || _viewModel is null) return;
        var pt = e.Touches[0];

        if (_viewModel.IsEditingMode)
        {
            _draggedAnchorIndex = _drawable.HitTestAnchor(pt, radius: 36f);
            _drawable.DraggingAnchorIndex = _draggedAnchorIndex;
            CanvasView.Invalidate();
        }
        else if (_viewModel.IsDrawingMode)
        {
            _drawable.Clear();
            _drawable.AddPoint(pt);
            CanvasView.Invalidate();
        }
    }

    private void OnCanvasDrag(object? sender, TouchEventArgs e)
    {
        if (e.Touches.Length == 0 || _viewModel is null) return;
        var pt = e.Touches[0];

        if (_viewModel.IsEditingMode && _draggedAnchorIndex >= 0)
        {
            if (ConvertSingleScreenPointToGeo(pt) is not { } newGeo)
                return;

            _drawable.UpdateAnchor(_draggedAnchorIndex, pt);
            CanvasView.Invalidate();
            _viewModel.UpdateAnchorPosition(_draggedAnchorIndex, newGeo);
        }
        else if (_viewModel.IsDrawingMode)
        {
            _drawable.AddPoint(pt);
            CanvasView.Invalidate();
        }
    }

    private void OnCanvasEnd(object? sender, TouchEventArgs e)
    {
        if (_viewModel is null) return;

        if (_viewModel.IsEditingMode)
        {
            _draggedAnchorIndex = -1;
            _drawable.DraggingAnchorIndex = -1;
            CanvasView.Invalidate();
        }
        else if (_viewModel.IsDrawingMode)
        {
            var points = _drawable.GetPoints();
            if (points.Count >= 3)
            {
                var geoLocations = ConvertScreenPointsToGeoLocations(points);
                _viewModel.CompleteDrawing(geoLocations);
            }
            else
            {
                _viewModel.CompleteDrawing(Enumerable.Empty<GeoCoordinate>());
            }

            _drawable.Clear();
            CanvasView.Invalidate();
        }
    }

#if ANDROID
    private (Projection Projection, MapCanvasTransform Transform)? GetAndroidProjection()
    {
        if (SearchMap.Handler is not MapHandler { Map: { } map, PlatformView: { Width: > 0, Height: > 0 } mapView } ||
            CanvasView.Handler?.PlatformView is not global::Android.Views.View canvas ||
            canvas.Resources?.DisplayMetrics?.Density is not float density || density <= 0f)
            return null;

        var mapOrigin = new int[2];
        var canvasOrigin = new int[2];
        mapView.GetLocationInWindow(mapOrigin);
        canvas.GetLocationInWindow(canvasOrigin);

        return (map.Projection,
            new MapCanvasTransform(density, canvasOrigin[0] - mapOrigin[0], canvasOrigin[1] - mapOrigin[1]));
    }

    private static GeoCoordinate? ProjectCanvasPoint(Projection projection, MapCanvasTransform transform, PointF point)
    {
        var (x, y) = transform.ToMapPixels(point);
        using var pixels = new global::Android.Graphics.Point(x, y);
        using var location = projection.FromScreenLocation(pixels);
        return location is null ? null : new GeoCoordinate(location.Latitude, location.Longitude);
    }

    private List<GeoCoordinate> ConvertScreenPointsToGeoLocations(IReadOnlyList<PointF> screenPoints)
    {
        if (GetAndroidProjection() is not { } native)
            return [];

        using var projection = native.Projection;
        var boundary = new List<GeoCoordinate>(screenPoints.Count);
        foreach (var point in screenPoints)
        {
            if (ProjectCanvasPoint(projection, native.Transform, point) is not { } coordinate)
                return [];

            boundary.Add(coordinate);
        }

        return boundary;
    }

    private GeoCoordinate? ConvertSingleScreenPointToGeo(PointF point)
    {
        if (GetAndroidProjection() is not { } native)
            return null;

        using var projection = native.Projection;
        return ProjectCanvasPoint(projection, native.Transform, point);
    }

    private List<PointF> ConvertGeoLocationsToScreenPoints(IEnumerable<GeoCoordinate> coordinates)
    {
        if (GetAndroidProjection() is not { } native)
            return [];

        using var projection = native.Projection;
        var boundary = new List<PointF>();
        foreach (var coordinate in coordinates)
        {
            using var location = new LatLng(coordinate.Latitude, coordinate.Longitude);
            using var pixels = projection.ToScreenLocation(location);
            if (pixels is null)
                return [];

            boundary.Add(native.Transform.ToCanvasPoint(pixels.X, pixels.Y));
        }

        return boundary;
    }
#else
    private MapViewportProjection? GetViewportProjection() =>
        MapViewportProjection.Create(SearchMap.VisibleRegion, CanvasView.Width, CanvasView.Height);

    private List<GeoCoordinate> ConvertScreenPointsToGeoLocations(IReadOnlyList<PointF> screenPoints)
    {
        if (GetViewportProjection() is not { } projection)
            return [];

        var coordinates = new List<GeoCoordinate>(screenPoints.Count);
        foreach (var point in screenPoints)
            coordinates.Add(projection.ToGeoCoordinate(point));

        return coordinates;
    }

    private GeoCoordinate? ConvertSingleScreenPointToGeo(PointF point) =>
        GetViewportProjection()?.ToGeoCoordinate(point);

    private List<PointF> ConvertGeoLocationsToScreenPoints(IEnumerable<GeoCoordinate> coordinates)
    {
        if (GetViewportProjection() is not { } projection)
            return [];

        var screenPoints = new List<PointF>();
        foreach (var coordinate in coordinates)
        {
            var point = projection.ToCanvasPoint(coordinate);
            if (!float.IsNaN(point.X) && !float.IsNaN(point.Y))
                screenPoints.Add(point);
        }

        return screenPoints;
    }
#endif
}
