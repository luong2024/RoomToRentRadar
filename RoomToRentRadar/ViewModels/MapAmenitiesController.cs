using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.ViewModels;

/// <summary>
/// Drives the amenity markers of the map. The page feeds the current viewport
/// (debounced) and the controller fetches the area endpoint, filters by category
/// and clusters items by geohash cell at low zoom.
/// </summary>
public sealed partial class MapAmenitiesController : ObservableObject
{
    public const int MarkerLimit = 200;
    public const double MinRadiusKm = 0.5;
    public const double MaxRadiusKm = 5;

    private static readonly (AmenityCategory Category, string Label, Color DotColor)[] CategoryVisuals =
    [
        (AmenityCategory.Education, AmenityCategoryLabels.Get(AmenityCategory.Education), Color.FromArgb("#2563EB")),
        (AmenityCategory.Shopping, AmenityCategoryLabels.Get(AmenityCategory.Shopping), Color.FromArgb("#D97706")),
        (AmenityCategory.Transport, AmenityCategoryLabels.Get(AmenityCategory.Transport), Color.FromArgb("#059669")),
        (AmenityCategory.Health, AmenityCategoryLabels.Get(AmenityCategory.Health), Color.FromArgb("#DC2626")),
        (AmenityCategory.Administration, AmenityCategoryLabels.Get(AmenityCategory.Administration), Color.FromArgb("#7C3AED")),
        (AmenityCategory.FoodLeisure, AmenityCategoryLabels.Get(AmenityCategory.FoodLeisure), Color.FromArgb("#DB2777"))
    ];

    private readonly INearbyAmenitiesClient? _client;
    private readonly List<NearbyAmenityItemDto> _items = [];
    private CancellationTokenSource? _refresh;
    private string? _loadedKey;
    private double _latitude;
    private double _longitude;
    private double _radiusKm = 2;
    private int _clusterPrecision = GeohashCell.DefaultPrecision;

    public MapAmenitiesController(INearbyAmenitiesClient? client)
    {
        _client = client;
        Filters = CategoryVisuals
            .Select(visual => new MapAmenityFilter(visual.Category, visual.Label, visual.DotColor, Toggle))
            .ToList();
    }

    public event EventHandler? MarkersChanged;

    public IReadOnlyList<MapAmenityFilter> Filters { get; }

    public IReadOnlyList<MapAmenityMarker> Markers { get; private set; } = [];

    public bool HasMarkers => Markers.Count > 0;

    public bool HasLoadedItems => _items.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedAmenity))]
    public partial MapAmenityMarker? SelectedMarker { get; set; }

    public bool HasSelectedAmenity => SelectedMarker is not null;

    public double RadiusKm => _radiusKm;

    public void UpdateView(double latitude, double longitude, double radiusKm, int clusterPrecision)
    {
        _latitude = latitude;
        _longitude = longitude;
        _radiusKm = Math.Clamp(radiusKm, MinRadiusKm, MaxRadiusKm);

        var precision = Math.Clamp(clusterPrecision, 1, GeohashCell.DefaultPrecision);
        var precisionChanged = precision != _clusterPrecision;
        _clusterPrecision = precision;

        if (precisionChanged && _items.Count > 0)
        {
            RebuildMarkers();
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_client is null)
        {
            return;
        }

        var key = BuildRequestKey();
        if (key == _loadedKey)
        {
            return;
        }

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var previous = Interlocked.Exchange(ref _refresh, cancellation);
        previous?.Cancel();

        try
        {
            var result = await _client.GetForAreaAsync(
                _latitude,
                _longitude,
                _radiusKm,
                categories: null,
                cancellation.Token);

            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            // Rate-limited or unavailable: keep whatever the map is already showing.
            if (result.Outcome != NearbyAmenitiesFetchOutcome.Found || result.Amenities is null)
            {
                return;
            }

            _items.Clear();
            foreach (var group in result.Amenities.Groups)
            {
                var remaining = MarkerLimit - _items.Count;
                if (remaining <= 0)
                {
                    break;
                }

                _items.AddRange(group.Items.Take(remaining));
            }

            _loadedKey = key;
            RebuildMarkers();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // A newer viewport replaced this request.
        }
        catch (Exception)
        {
            // Keep the previous markers; panning again retries because the key is not recorded.
        }
        finally
        {
            if (ReferenceEquals(_refresh, cancellation))
            {
                _refresh = null;
            }

            cancellation.Dispose();
        }
    }

    public void Select(MapAmenityMarker? marker) => SelectedMarker = marker;

    [RelayCommand]
    private void Close() => SelectedMarker = null;

    private void Toggle(MapAmenityFilter filter)
    {
        filter.IsEnabled = !filter.IsEnabled;
        RebuildMarkers();
    }

    private string BuildRequestKey()
    {
        var radius = string.Create(CultureInfo.InvariantCulture, $"{_radiusKm:0.###}");
        return $"{GeohashCell.Encode(_latitude, _longitude)}:{radius}";
    }

    private void RebuildMarkers()
    {
        var enabled = Filters
            .Where(filter => filter.IsEnabled)
            .Select(filter => filter.Category)
            .ToHashSet();
        var visible = _items
            .Where(item => enabled.Contains(item.Category))
            .Take(MarkerLimit)
            .ToList();

        Markers = _clusterPrecision >= GeohashCell.DefaultPrecision
            ? visible.Select(ToSingleMarker).ToList()
            : visible
                .GroupBy(item => GeohashCell.Encode(item.Latitude, item.Longitude, _clusterPrecision))
                .Select(ToClusterMarker)
                .ToList();

        if (SelectedMarker is { } selected && !Markers.Contains(selected))
        {
            SelectedMarker = null;
        }

        OnPropertyChanged(nameof(Markers));
        OnPropertyChanged(nameof(HasMarkers));
        OnPropertyChanged(nameof(HasLoadedItems));
        MarkersChanged?.Invoke(this, EventArgs.Empty);
    }

    private static MapAmenityMarker ToSingleMarker(NearbyAmenityItemDto item)
        => new(
            item.Latitude,
            item.Longitude,
            1,
            item.Name,
            string.IsNullOrWhiteSpace(item.Address)
                ? AmenityCategoryLabels.Get(item.Category)
                : item.Address,
            item.Category);

    private static MapAmenityMarker ToClusterMarker(IGrouping<string, NearbyAmenityItemDto> cell)
    {
        var items = cell.ToList();

        return new MapAmenityMarker(
            items.Average(item => item.Latitude),
            items.Average(item => item.Longitude),
            items.Count,
            $"{items.Count} địa điểm",
            string.Join(", ", items.Take(2).Select(item => item.Name)),
            Category: null);
    }
}
