using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Pages;

public partial class MapSearchPage : ContentPage
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string MapOrigin = "https://github.com/luong2024/RoomToRentRadar/";
    private readonly MapSearchViewModel _viewModel;
    private readonly SafetyZonesViewModel _safetyZones;
    private readonly MapPlacesService _placesService;
    private readonly ILogger<MapSearchPage> _logger;
    private IReadOnlyList<MapPlace> _places = [];
    private bool _ready;
    private bool _loading;
    private bool _hasLoaded;

    public MapSearchViewModel ViewModel => _viewModel;

    public MapSearchPage(MapSearchViewModel viewModel, SafetyZonesViewModel safetyZones,
        MapPlacesService placesService, ILogger<MapSearchPage> logger)
    {
        _viewModel = viewModel;
        _safetyZones = safetyZones;
        _placesService = placesService;
        _logger = logger;
        BindingContext = viewModel;
        InitializeComponent();
        SafetyZoneControls.BindingContext = safetyZones;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.MapPinsChanged += OnMapPinsChanged;
        _viewModel.SavedAreaPolygonApplied += OnSavedAreaPolygonApplied;
        _viewModel.RoomDetailNavigationRequested += OnRoomDetailNavigationRequested;
        _safetyZones.PropertyChanged += OnSafetyZonesChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!_hasLoaded) await LoadMapAsync();
    }

    private async Task LoadMapAsync()
    {
        if (_loading) return;
        _loading = true;
        _ready = false;
        MapLoadStatus.Text = "Đang tải bản đồ...";
        RetryMapButton.IsVisible = false;
        try
        {
            using var stream = await FileSystem.OpenAppPackageFileAsync("leaflet-map.html");
            using var reader = new StreamReader(stream);
            CampusMap.Source = new HtmlWebViewSource { BaseUrl = MapOrigin, Html = await reader.ReadToEndAsync() };
            var result = await _placesService.LoadAsync();
            _places = result.Items;
            MapLoadStatus.Text = result.IsFromLiveApi
                ? $"Địa điểm trên bản đồ: {_places.Count}"
                : "Danh sách địa điểm tạm thời. API địa điểm chưa khả dụng.";
            _hasLoaded = true;
            await RenderPlacesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load map.");
            ShowMapError();
        }
        finally { _loading = false; }
    }

    private void ShowMapError()
    {
        MapLoadStatus.Text = "Không tải được bản đồ. Vui lòng thử lại.";
        RetryMapButton.IsVisible = true;
    }

    private async void OnRetryMapClicked(object? sender, EventArgs e) => await LoadMapAsync();

    private async void OnMapNavigated(object? sender, WebNavigatedEventArgs e)
    {
        if (e.Result != WebNavigationResult.Success)
        {
            if (!_ready) ShowMapError();
            return;
        }
        // Some WebView implementations complete the document before delivering the bridge navigation.
        try
        {
            var ready = await CampusMap.EvaluateJavaScriptAsync("typeof window.radarMap !== 'undefined'");
            if (!_ready && ready == "true") await InitializeMapAsync();
            else if (!_ready) ShowMapError();
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not inspect Leaflet state."); }
    }

    private async void OnMapNavigating(object? sender, WebNavigatingEventArgs e)
    {
        if (!Uri.TryCreate(e.Url, UriKind.Absolute, out var uri)) return;
        if (uri.Scheme != "radar-map" || uri.Host != "event")
        {
            if (e.Url != MapOrigin && e.Url != "about:blank" && uri.Scheme is "http" or "https")
            {
                e.Cancel = true;
                if ((uri.Host == "www.openstreetmap.org" && uri.AbsolutePath == "/copyright")
                    || (uri.Host == "openstreetmap.de" && uri.AbsolutePath == "/germanstyle/"))
                {
                    try { await Launcher.Default.OpenAsync(uri); }
                    catch (Exception ex) { _logger.LogWarning(ex, "Could not open map attribution."); }
                }
            }
            return;
        }

        e.Cancel = true;
        try
        {
            var data = uri.Query.StartsWith("?data=", StringComparison.Ordinal)
                ? Uri.UnescapeDataString(uri.Query[6..]) : "null";
            switch (uri.AbsolutePath.Trim('/'))
            {
                case "ready":
                    await InitializeMapAsync();
                    break;
                case "error":
                    ShowMapError();
                    break;
                case "pin":
                    _viewModel.SelectPinById(JsonSerializer.Deserialize<string>(data));
                    break;
                case "point":
                    if (!_viewModel.IsDrawingMode && JsonSerializer.Deserialize<double[]>(data) is { Length: 2 } point)
                        _safetyZones.SelectZone(point[1], point[0]);
                    break;
                case "polygon":
                    if (!_viewModel.IsDrawingMode || _viewModel.IsSearching) break;
                    var ring = JsonSerializer.Deserialize<double[][]>(data) ?? [];
                    if (ring.Length < 4 || ring.Any(p => p.Length != 2 || !double.IsFinite(p[0]) || !double.IsFinite(p[1])
                        || p[0] is < -180 or > 180 || p[1] is < -90 or > 90))
                        ring = [];
                    await _viewModel.ExecuteSpatialSearchAsync(ring);
                    await RenderSearchAsync();
                    await RenderRoomsAsync();
                    break;
            }
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not process map interaction."); }
    }

    private async Task InitializeMapAsync()
    {
        _ready = true;
        RetryMapButton.IsVisible = false;
        await RenderPlacesAsync();
        await RenderRoomsAsync();
        await RenderSafetyAsync();
        await RenderSearchAsync();
        await RunAsync("setDrawing", _viewModel.IsDrawingMode);
    }

    private async Task RunAsync(string function, params object?[] args)
    {
        if (!_ready) return;
        try
        {
            var parameters = string.Join(",", args.Select(a => JsonSerializer.Serialize(a, JsonOptions)));
            await CampusMap.EvaluateJavaScriptAsync($"window.radarMap.{function}({parameters})");
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not update Leaflet map."); }
    }

    private Task RenderPlacesAsync() => RunAsync("setPlaces", _places);

    private Task RenderRoomsAsync() => RunAsync("setRooms", _viewModel.MapPins.Select(p => new
    {
        p.Id, p.Title, p.Latitude, p.Longitude, Price = p.PriceShortLabel
    }).ToArray(), _viewModel.SelectedPin?.Id);

    private Task RenderSafetyAsync() => RunAsync("setSafety", (object)(_safetyZones.IsEnabled
        ? _safetyZones.Zones.Select(z => new
        {
            Ring = z.Geometry.Coordinates[0],
            Color = SafetyZoneTiers.Get(z.Properties.Tier.Trim()).ColorHex,
            Opacity = Math.Clamp(z.Properties.FillOpacity, 0, 1)
        }).ToArray() : []));

    private Task RenderSearchAsync(bool fit = false) =>
        RunAsync("setSearch", _viewModel.CurrentPolygonGeoJson, fit);

    private async void OnSafetyZonesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SafetyZonesViewModel.IsEnabled) or nameof(SafetyZonesViewModel.Zones))
            await RenderSafetyAsync();
    }

    private async void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MapSearchViewModel.IsDrawingMode))
            await RunAsync("setDrawing", _viewModel.IsDrawingMode);
        else if (e.PropertyName == nameof(MapSearchViewModel.SelectedPin))
            await RenderRoomsAsync();
        else if (e.PropertyName == nameof(MapSearchViewModel.HasPolygon))
            await RenderSearchAsync();
    }

    private async void OnMapPinsChanged() => await RenderRoomsAsync();
    private async void OnSavedAreaPolygonApplied(IReadOnlyList<double[]> ring) => await RenderSearchAsync(fit: true);

    private async void OnRoomDetailNavigationRequested(MapPinItemModel pin)
    {
        try
        {
            if (Shell.Current is not null)
                await Shell.Current.GoToAsync("roomdetail", new Dictionary<string, object> { ["id"] = pin.Id });
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not open map room."); }
    }

    private async void OnCenterIctuTapped(object? sender, TappedEventArgs e) => await RunAsync("center");
}
