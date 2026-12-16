using System.Windows.Input;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Manipulations;
using Mapsui.Nts;
using Mapsui.Projections;
using Mapsui.Styles;
using Mapsui.Tiling.Layers;
using Mapsui.UI.Maui;
using NetTopologySuite.Geometries;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Services.Maps;
using RoomToRentRadar.Services.Maps.Core;
using MapBrush = Mapsui.Styles.Brush;
using MapColor = Mapsui.Styles.Color;
using MapFont = Mapsui.Styles.Font;
using MapImage = Mapsui.Styles.Image;
using NtsPoint = NetTopologySuite.Geometries.Point;

namespace RoomToRentRadar.Pages.Controls;

/// <summary>
/// ADR-006: the only code that knows the map library. Pages describe what to show with
/// <see cref="MapScene"/> and <see cref="MapCamera"/>, and receive taps and the visible rectangle.
/// </summary>
public sealed partial class RoomMap : ContentView
{
    // Waits for the map to stop moving before reporting what is on screen.
    private static readonly TimeSpan ViewportSettleDelay = TimeSpan.FromMilliseconds(350);

    public static readonly BindableProperty SceneProperty = BindableProperty.Create(
        nameof(Scene), typeof(MapScene), typeof(RoomMap), MapScene.Empty,
        propertyChanged: (view, _, _) => ((RoomMap)view).DrawScene());

    public static readonly BindableProperty CameraProperty = BindableProperty.Create(
        nameof(Camera), typeof(MapCamera), typeof(RoomMap), null,
        propertyChanged: (view, _, _) => ((RoomMap)view).MoveCamera());

    public static readonly BindableProperty TapCommandProperty = BindableProperty.Create(
        nameof(TapCommand), typeof(ICommand), typeof(RoomMap));

    public static readonly BindableProperty ViewportCommandProperty = BindableProperty.Create(
        nameof(ViewportCommand), typeof(ICommand), typeof(RoomMap));

    public static readonly BindableProperty InteractionModeProperty = BindableProperty.Create(
        nameof(InteractionMode), typeof(MapInteractionMode), typeof(RoomMap), MapInteractionMode.Interactive,
        propertyChanged: (view, _, _) => ((RoomMap)view).ApplyInteractionMode());

    public static readonly BindableProperty AttributionModeProperty = BindableProperty.Create(
        nameof(AttributionMode), typeof(MapAttributionMode), typeof(RoomMap), MapAttributionMode.Standard,
        propertyChanged: (view, _, _) => ((RoomMap)view).PlaceAttribution());

    public static readonly BindableProperty AttributionOffsetProperty = BindableProperty.Create(
        nameof(AttributionOffset), typeof(double), typeof(RoomMap), 0.0,
        propertyChanged: (view, _, _) => ((RoomMap)view).PlaceAttribution());

    // The map below, its credit above; the credit stays when the native map is released.
    private readonly Grid _root = new();
    private readonly MapAttributionPill _attribution = new() { Margin = new Thickness(8, 0) };
    private MapControl _control = null!;
    // Preview mode keeps MapControl InputTransparent so the page scrolls while this recognizer handles taps.
    private readonly TapGestureRecognizer _previewTap = new();
    private TileLayer _tiles = null!;
    private MemoryLayer _areaLayer = null!;
    private MemoryLayer _markerLayer = null!;
    private IDispatcherTimer? _viewportTimer;
    // A released map has no native view; what it shows stays in the bindable properties.
    private bool _released;
    // The screen to come back to, and whether the page asked for another one while the map was away.
    private (MPoint Center, double Resolution)? _leftAt;
    private bool _cameraChangedWhileReleased;

    public RoomMap()
    {
        _previewTap.Tapped += (_, _) => OnPreviewTapped();
        _root.Children.Add(_attribution);
        Content = _root;
        PlaceAttribution();
        Build();
        Unloaded += (_, _) => OnUnloaded();
        Loaded += (_, _) => OnLoaded();
    }

    // Creates the native map and its layers. A map that left the screen was released, so this runs again
    // when it comes back.
    private void Build()
    {
        _control = new MapControl();
        // The control is created by XAML, so the shared tile pipeline is taken from the app's services.
        _tiles = IPlatformApplication.Current!.Services.GetRequiredService<IMapTileSourceFactory>().CreateTileLayer();
        // Style = null: a MemoryLayer would otherwise paint its default white style over the tiles.
        _areaLayer = new("area") { Style = null };
        _routeLayer = new("route") { Style = null };
        _markerLayer = new("markers") { Style = null };
        _pinLayer = new("pins") { Style = null };

        // The credit is the MAUI pill, which can be read and tapped.
        _tiles.Attribution.Enabled = false;

        var map = _control.Map;
        map.Layers.Add(_tiles);
        map.Layers.Add(_areaLayer);
        map.Layers.Add(_routeLayer);
        map.Layers.Add(_markerLayer);
        map.Layers.Add(_pinLayer);
        // Drawing and "search this area" assume north is always up.
        map.Navigator.RotationLock = true;
        map.Tapped += OnMapTapped;
        map.Navigator.ViewportChanged += OnViewportChanged;

        _released = false;
        _lastViewport = null;
        _root.Children.Insert(0, _control);
        WatchDragging();
    }

    private void OnLoaded()
    {
        if (_released)
        {
            Restore();
        }

        ScheduleViewportReport();
    }

    private void Restore()
    {
        Build();
        ApplyInteractionMode();
        DrawScene();

        if (_leftAt is not { } left || _cameraChangedWhileReleased)
        {
            MoveCamera();
            return;
        }

        _movingCamera = true;
        try
        {
            _control.Map.Navigator.CenterOnAndZoomTo(left.Center, left.Resolution);
        }
        finally
        {
            _movingCamera = false;
        }
    }

    private void OnUnloaded()
    {
        _viewportTimer?.Stop();
        // The view is still being taken off the screen here, so the map goes on the next turn of the UI
        // thread. A view that was only moved is loaded again by then and keeps its map.
        Dispatcher.Dispatch(() =>
        {
            if (!IsLoaded)
            {
                Release();
            }
        });
    }

    // Lets go of the drawing surface and the tiles in memory. The platform keeps pages that were left,
    // so a map off screen must not hold them.
    private void Release()
    {
        if (_released)
        {
            return;
        }

        var map = _control.Map;
        var viewport = map.Navigator.Viewport;
        if (viewport.Width > 0 && viewport.Resolution > 0)
        {
            _leftAt = (new MPoint(viewport.CenterX, viewport.CenterY), viewport.Resolution);
        }

        _cameraChangedWhileReleased = false;
        _released = true;
        _viewportTimer?.Stop();
        map.Tapped -= OnMapTapped;
        map.Navigator.ViewportChanged -= OnViewportChanged;
        UnwatchDragging();
        _root.Children.Remove(_control);
        _control.Handler?.DisconnectHandler();
        _control.Dispose();
        map.Dispose();
        _control = null!;
        _tiles = null!;
        _areaLayer = null!;
        _routeLayer = null!;
        _markerLayer = null!;
        _pinLayer = null!;
    }

    public MapScene Scene
    {
        get => (MapScene)GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    public MapCamera? Camera
    {
        get => (MapCamera?)GetValue(CameraProperty);
        set => SetValue(CameraProperty, value);
    }

    /// <summary>Executed with a <see cref="MapTap"/>.</summary>
    public ICommand? TapCommand
    {
        get => (ICommand?)GetValue(TapCommandProperty);
        set => SetValue(TapCommandProperty, value);
    }

    /// <summary>Executed with a <see cref="MapViewport"/> after the map stops moving.</summary>
    public ICommand? ViewportCommand
    {
        get => (ICommand?)GetValue(ViewportCommandProperty);
        set => SetValue(ViewportCommandProperty, value);
    }

    /// <summary>What a finger may do on this map. Camera changes from the page work in every mode.</summary>
    public MapInteractionMode InteractionMode
    {
        get => (MapInteractionMode)GetValue(InteractionModeProperty);
        set => SetValue(InteractionModeProperty, value);
    }

    /// <summary>
    /// Hidden when something over the map shows the credit itself; otherwise the map credits what it draws.
    /// </summary>
    public MapAttributionMode AttributionMode
    {
        get => (MapAttributionMode)GetValue(AttributionModeProperty);
        set => SetValue(AttributionModeProperty, value);
    }

    /// <summary>Lifts the credit above anything drawn over the bottom of the map.</summary>
    public double AttributionOffset
    {
        get => (double)GetValue(AttributionOffsetProperty);
        set => SetValue(AttributionOffsetProperty, value);
    }

    private void OnMapTapped(object? sender, MapEventArgs e)
    {
        if (SwallowTapAfterDrag(e))
        {
            return;
        }

        // The preview's own gesture answers for it.
        if (InteractionMode == MapInteractionMode.Preview)
        {
            e.Handled = true;
            return;
        }

        // A double tap zooms; only a single tap means "here".
        if (e.GestureType != GestureType.SingleTap)
        {
            return;
        }

        if (TryTapPin(e))
        {
            e.Handled = true;
            return;
        }

        var (longitude, latitude) = SphericalMercator.ToLonLat(e.WorldPosition.X, e.WorldPosition.Y);
        var tolerance = MapGestureStateMachine.TapRadius * _control.Map.Navigator.Viewport.Resolution * Math.Cos(latitude * Math.PI / 180.0);
        if (TryPoint(latitude, longitude) is { } point)
        {
            e.Handled = true;
            TapCommand?.Execute(new MapTap(point, tolerance));
        }
    }

    private void OnPreviewTapped() =>
        TapCommand?.Execute(Camera is { } camera ? new MapTap(camera.Center, 0) : null);

    private void ApplyInteractionMode()
    {
        if (_released)
        {
            return;
        }

        CancelDrag();
        var preview = InteractionMode == MapInteractionMode.Preview;
        _control.Map.Navigator.PanLock = preview;
        _control.Map.Navigator.ZoomLock = preview;
        // Touches pass the preview's map by, so the page scrolls and the control takes the tap.
        _control.InputTransparent = preview;
        GestureRecognizers.Remove(_previewTap);
        if (preview)
        {
            GestureRecognizers.Add(_previewTap);
        }
    }

    private void OnViewportChanged(object? sender, ViewportChangedEventArgs e)
    {
        CancelDragAfterZoom();
        NoticeUserMove();
        ScheduleViewportReport();
    }

    private void ScheduleViewportReport() => Dispatcher.Dispatch(() =>
    {
        if (_released)
        {
            return;
        }

        if (_viewportTimer is null)
        {
            _viewportTimer = Dispatcher.CreateTimer();
            _viewportTimer.Interval = ViewportSettleDelay;
            _viewportTimer.IsRepeating = false;
            _viewportTimer.Tick += (_, _) => ReportViewport();
        }

        _viewportTimer.Stop();
        _viewportTimer.Start();
    });

    private void ReportViewport()
    {
        // A map that is no longer shown must not report a screen to the page model it still binds to.
        if (_released || !IsLoaded)
        {
            return;
        }

        var viewport = _control.Map.Navigator.Viewport;
        if (viewport.Width <= 0 || viewport.Height <= 0 || viewport.Resolution <= 0)
        {
            return;
        }

        RegroupPinsAfterZoom();

        var halfWidth = viewport.Width * viewport.Resolution / 2.0;
        var halfHeight = viewport.Height * viewport.Resolution / 2.0;
        var west = SphericalMercator.ToLonLat(viewport.CenterX - halfWidth, viewport.CenterY - halfHeight);
        var east = SphericalMercator.ToLonLat(viewport.CenterX + halfWidth, viewport.CenterY + halfHeight);

        if (TryPoint(west.lat, west.lon) is { } southWest && TryPoint(east.lat, east.lon) is { } northEast)
        {
            ViewportCommand?.Execute(new MapViewport(southWest, northEast));
        }
    }

    // Zoomed far out, the screen can reach past the edges of the world.
    private static GeoPoint? TryPoint(double latitude, double longitude) =>
        double.IsFinite(latitude) && double.IsFinite(longitude) &&
        latitude is >= -90.0 and <= 90.0 && longitude is >= -180.0 and <= 180.0
            ? new GeoPoint(latitude, longitude)
            : null;

    private void MoveCamera()
    {
        if (_released)
        {
            _cameraChangedWhileReleased = true;
            return;
        }

        if (Camera is not { } camera)
        {
            return;
        }

        var width = _control.Width > 0
            ? _control.Width
            : DeviceDisplay.Current.MainDisplayInfo.Width / DeviceDisplay.Current.MainDisplayInfo.Density;
        // Mercator metres are longer than ground metres away from the equator.
        var groundToMap = 1.0 / Math.Cos(camera.Center.Latitude * Math.PI / 180.0);
        var resolution = camera.WidthMeters * groundToMap / Math.Max(width, 1.0);
        _movingCamera = true;
        try
        {
            _control.Map.Navigator.CenterOnAndZoomTo(ToWorld(camera.Center), resolution);
        }
        finally
        {
            _movingCamera = false;
        }

        ScheduleViewportReport();
    }

    private void PlaceAttribution()
    {
        var mode = AttributionMode != MapAttributionMode.Hidden && Scene?.Route is not null
            ? MapAttributionMode.Route
            : AttributionMode;
        _attribution.Show(AttributionLayoutCalculator.Compute(mode, AttributionOffset));
    }

    private void DrawScene()
    {
        if (_released)
        {
            return;
        }

        var scene = Scene ?? MapScene.Empty;
        DrawArea(scene);
        _markerLayer.Features = MarkerFeatures(scene).ToArray();
        _markerLayer.DataHasChanged();
        DrawRoute();
        DrawPins();
        _control.Map.RefreshGraphics();
    }

    private static IEnumerable<IFeature> AreaFeatures(MapScene scene, int? draggedPoint = null)
    {
        if (scene.AreaPoints.Count == 0)
        {
            yield break;
        }

        var navy = Token("Navy700", "#163A5F");
        var teal = Token("Teal500", "#4CB5AE");
        var line = scene.IsAreaInvalid ? Token("Red700", "#B91C1C") : navy;
        var coordinates = scene.AreaPoints.Select(p =>
        {
            var world = ToWorld(p);
            return new Coordinate(world.X, world.Y);
        }).ToArray();
        var factory = new GeometryFactory();

        var closed = scene.IsAreaClosed && coordinates.Length >= 3;
        // A searched area is dashed; solid while it is being reshaped.
        var outline = scene.IsEditingArea ? PenStyle.Solid : PenStyle.Dash;
        if (closed)
        {
            var ring = factory.CreatePolygon([.. coordinates, coordinates[0]]);
            yield return Shape(ring, new VectorStyle
            {
                Fill = new MapBrush(new MapColor(teal.R, teal.G, teal.B, 46)),
                // While drawing, the edges are drawn below so that only the closing one is dashed.
                Outline = scene.ShowAreaPoints ? null : new Pen(line, 2.5) { PenStyle = outline }
            });
        }

        if (coordinates.Length >= 2 && (!closed || scene.ShowAreaPoints))
        {
            yield return Shape(factory.CreateLineString(coordinates), Stroke(new Pen(line, 2.5)));
        }

        if (closed && scene.ShowAreaPoints)
        {
            yield return Shape(
                factory.CreateLineString([coordinates[^1], coordinates[0]]),
                Stroke(new Pen(line, 2.0) { PenStyle = PenStyle.Dash }));
        }

        // Points that can be dragged are shown, also on an area that is already searched.
        if (!scene.ShowAreaPoints && !scene.CanDragPoints)
        {
            yield break;
        }

        // A ring around the point under the finger, which hides the point itself.
        if (draggedPoint is { } held && held < coordinates.Length)
        {
            yield return Shape(factory.CreatePoint(coordinates[held]), new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                SymbolScale = 1.7,
                Fill = new MapBrush(new MapColor(teal.R, teal.G, teal.B, 70)),
                Outline = new Pen(line, 1.5)
            });
        }

        for (var i = 0; i < coordinates.Length; i++)
        {
            // While drawing, the first point is larger because tapping it closes the area, and the
            // newest one is filled.
            var first = scene.ShowAreaPoints && i == 0;
            var newest = scene.ShowAreaPoints && i > 0 && i == coordinates.Length - 1;
            yield return Shape(factory.CreatePoint(coordinates[i]), new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                SymbolScale = first ? 0.6 : 0.45,
                Fill = new MapBrush(newest ? teal : MapColor.White),
                Outline = new Pen(line, first ? 3.5 : 3)
            });
        }
    }

    private static IEnumerable<IFeature> MarkerFeatures(MapScene scene)
    {
        var navy = Token("Navy700", "#163A5F");
        var factory = new GeometryFactory();

        if (scene.Campus is { } campus)
        {
            var world = ToWorld(campus.Position);
            var feature = new GeometryFeature(factory.CreatePoint(new Coordinate(world.X, world.Y)));
            feature.Styles.Add(new ImageStyle
            {
                Image = new MapImage { Source = "svg-content://" + CampusIconSvg }
            });
            feature.Styles.Add(new LabelStyle
            {
                Text = campus.Label,
                ForeColor = navy,
                BackColor = new MapBrush(MapColor.White),
                CornerRounding = 6,
                Halo = null,
                Font = new MapFont { Size = 11, Bold = true },
                Offset = new Offset(0, 28)
            });
            yield return feature;
        }

        if (scene.UserPosition is { } guided && scene.Route is { IsNavigating: true } route)
        {
            yield return HeadingArrow(guided, route.HeadingDegrees);
        }
        else if (scene.UserPosition is { } user)
        {
            var ocean = Token("Ocean600", "#256D85");
            var world = ToWorld(user);
            var point = factory.CreatePoint(new Coordinate(world.X, world.Y));
            yield return Shape(point, new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                SymbolScale = 1.6,
                Fill = new MapBrush(new MapColor(ocean.R, ocean.G, ocean.B, 40)),
                Outline = null
            });
            yield return Shape(point, new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                SymbolScale = 0.55,
                Fill = new MapBrush(ocean),
                Outline = new Pen(MapColor.White, 5)
            });
        }
    }

    // Without a null outline the library draws a grey border around every line.
    private static VectorStyle Stroke(Pen pen) => new() { Line = pen, Outline = null };

    private static GeometryFeature Shape(Geometry geometry, IStyle style)
    {
        var feature = new GeometryFeature(geometry);
        feature.Styles.Add(style);
        return feature;
    }

    private static MPoint ToWorld(GeoPoint point)
    {
        var (x, y) = SphericalMercator.FromLonLat(point.Longitude, point.Latitude);
        return new MPoint(x, y);
    }

    private static MapColor Token(string key, string fallback)
    {
        var color = Application.Current?.Resources.TryGetValue(key, out var value) == true &&
                    value is Microsoft.Maui.Graphics.Color token
            ? token
            : Microsoft.Maui.Graphics.Color.FromArgb(fallback);
        color.ToRgb(out var r, out var g, out var b);
        return new MapColor(r, g, b);
    }

    // The campus marker of the approved design: a navy square with a graduation cap.
    private const string CampusIconSvg =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"34\" height=\"34\" viewBox=\"0 0 34 34\">" +
        "<rect width=\"34\" height=\"34\" rx=\"10\" fill=\"#163A5F\"/>" +
        "<g transform=\"translate(7 7) scale(0.8333)\" fill=\"none\" stroke=\"#5CE1D6\" stroke-width=\"2\" " +
        "stroke-linecap=\"round\" stroke-linejoin=\"round\">" +
        "<path d=\"M21.42 10.92a1 1 0 0 0-.02-1.84L12.83 5.18a2 2 0 0 0-1.66 0L2.6 9.08a1 1 0 0 0 0 1.83l8.57 3.91a2 2 0 0 0 1.66 0z\"/>" +
        "<path d=\"M22 10v6\"/><path d=\"M6 12.5V16a6 3 0 0 0 12 0v-3.5\"/></g></svg>";
}
