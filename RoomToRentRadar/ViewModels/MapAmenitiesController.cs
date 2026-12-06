using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.ViewModels;

/// <summary>
/// Keeps the map's nearby-amenity markers in sync with the visible viewport
/// (US16 AC9). Requests are debounced and coalesced, markers are capped per
/// response, and a failed refresh keeps the previous markers on screen while
/// only the status line changes.
/// </summary>
public sealed partial class MapAmenitiesController : ObservableObject
{
    public const int MaximumMarkers = 60;

    public const double MinRadiusKm = 0.5;

    public const double MaxRadiusKm = 5;

    public static readonly TimeSpan DefaultDebounceDelay = TimeSpan.FromMilliseconds(350);

    private readonly INearbyAmenitiesClient _client;
    private readonly TimeSpan _debounceDelay;

    private CancellationTokenSource? _refreshCancellation;
    private double? _lastLat;
    private double? _lastLng;
    private double? _lastRadiusKm;

    public MapAmenitiesController(INearbyAmenitiesClient client, TimeSpan? debounceDelay = null)
    {
        _client = client;
        _debounceDelay = debounceDelay ?? DefaultDebounceDelay;
        Chips =
        [
            new(AmenityCategory.Education),
            new(AmenityCategory.Shopping),
            new(AmenityCategory.Transport),
            new(AmenityCategory.Health),
            new(AmenityCategory.Administration),
            new(AmenityCategory.FoodLeisure)
        ];
    }

    public IReadOnlyList<MapAmenityFilterChip> Chips { get; }

    public ObservableCollection<MapAmenityMarkerItem> Markers { get; } = [];

    /// <summary>Raised whenever the page should redraw the amenity layer.</summary>
    public event EventHandler? MarkersChanged;

    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = true;

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string? StatusMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAttribution))]
    public partial string? Attribution { get; set; }

    [ObservableProperty]
    public partial bool IsStale { get; set; }

    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);

    public bool HasAttribution => !string.IsNullOrWhiteSpace(Attribution);

    public bool HasMarkers => Markers.Count > 0;

    /// <summary>The task of the last debounced refresh, exposed for tests.</summary>
    public Task PendingRefresh { get; private set; } = Task.CompletedTask;

    public bool IsCategorySelected(AmenityCategory category)
        => Chips.First(chip => chip.Category == category).IsSelected;

    public void ToggleCategory(AmenityCategory category)
    {
        var chip = Chips.First(item => item.Category == category);

        // The layer never goes blank by accident: keep the last category on.
        if (chip.IsSelected && Chips.Count(item => item.IsSelected) == 1)
        {
            StatusMessage = "Chọn ít nhất một nhóm tiện ích.";
            return;
        }

        chip.IsSelected = !chip.IsSelected;
        MarkersChanged?.Invoke(this, EventArgs.Empty);
        StatusMessage = null;
        RequestRefresh();
    }

    public void SetEnabled(bool enabled)
    {
        if (IsEnabled == enabled)
        {
            return;
        }

        IsEnabled = enabled;

        if (!enabled)
        {
            Cancel();
            MarkersChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        RequestRefresh();
    }

    /// <summary>Stores the viewport centre and radius; the page also redraws clusters itself.</summary>
    public void UpdateViewport(double lat, double lng, double radiusKm)
    {
        _lastLat = lat;
        _lastLng = lng;
        _lastRadiusKm = ClampRadius(radiusKm);
        RequestRefresh();
    }

    /// <summary>Runs (or joins) the debounced refresh for the given centre.</summary>
    public Task RequestRefreshAsync(double lat, double lng, double radiusKm)
    {
        _lastLat = lat;
        _lastLng = lng;
        var clampedRadius = ClampRadius(radiusKm);
        _lastRadiusKm = clampedRadius;
        CancelPending();

        var cancellation = new CancellationTokenSource();
        _refreshCancellation = cancellation;
        PendingRefresh = RunRefreshAsync(lat, lng, clampedRadius, cancellation);
        return PendingRefresh;
    }

    public void Cancel()
    {
        CancelPending();
        PendingRefresh = Task.CompletedTask;
    }

    private void RequestRefresh()
    {
        if (!IsEnabled
            || _lastLat is not { } lat
            || _lastLng is not { } lng
            || _lastRadiusKm is not { } radiusKm)
        {
            return;
        }

        CancelPending();
        var cancellation = new CancellationTokenSource();
        _refreshCancellation = cancellation;
        PendingRefresh = RunRefreshAsync(lat, lng, radiusKm, cancellation);
    }

    private static double ClampRadius(double radiusKm)
        => Math.Clamp(radiusKm, MinRadiusKm, MaxRadiusKm);

    private void CancelPending()
    {
        // The owning task disposes the source in its finally block.
        Interlocked.Exchange(ref _refreshCancellation, null)?.Cancel();
    }

    private async Task RunRefreshAsync(
        double lat,
        double lng,
        double radiusKm,
        CancellationTokenSource cancellation)
    {
        try
        {
            if (_debounceDelay > TimeSpan.Zero)
            {
                await Task.Delay(_debounceDelay, cancellation.Token);
            }

            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            await LoadAsync(lat, lng, radiusKm, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            // A newer viewport or a page exit replaced this request.
        }
        catch (Exception)
        {
            // LoadAsync reports provider failures through StatusMessage.
        }
        finally
        {
            if (ReferenceEquals(_refreshCancellation, cancellation))
            {
                _refreshCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private async Task LoadAsync(
        double lat,
        double lng,
        double radiusKm,
        CancellationToken cancellationToken)
    {
        var categories = Chips
            .Where(chip => chip.IsSelected)
            .Select(chip => chip.Category)
            .ToList();

        if (categories.Count == 0)
        {
            StatusMessage = "Chọn ít nhất một nhóm tiện ích.";
            return;
        }

        IsLoading = true;
        try
        {
            var result = await _client.GetForAreaAsync(lat, lng, radiusKm, categories, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (result.Outcome != NearbyAmenitiesFetchOutcome.Found || result.Amenities is not { } amenities)
            {
                StatusMessage = DescribeFailure(result.Outcome, result.RetryAfter);
                return;
            }

            Attribution = amenities.Attribution;
            IsStale = amenities.Stale;

            if (amenities.Unavailable)
            {
                StatusMessage =
                    "Một phần tiện ích quanh đây chưa tải được. Các điểm đang hiển thị có thể chưa đầy đủ.";
                return;
            }

            var items = amenities.Groups
                .SelectMany(group => group.Items)
                .OrderBy(item => item.DistanceM)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Take(MaximumMarkers)
                .ToList();

            Markers.Clear();
            foreach (var item in items)
            {
                Markers.Add(new MapAmenityMarkerItem(item));
            }

            OnPropertyChanged(nameof(HasMarkers));
            MarkersChanged?.Invoke(this, EventArgs.Empty);
            StatusMessage = items.Count == 0
                ? "Không tìm thấy tiện ích nào quanh khu vực này."
                : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                StatusMessage =
                    "Không tải được tiện ích quanh khu vực này. Kiểm tra kết nối rồi thử lại.";
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static string DescribeFailure(NearbyAmenitiesFetchOutcome outcome, TimeSpan? retryAfter)
        => outcome switch
        {
            NearbyAmenitiesFetchOutcome.RateLimited => retryAfter is { } delay
                ? $"Hệ thống đang nhận nhiều yêu cầu. Thử lại sau {(int)Math.Ceiling(delay.TotalSeconds)} giây."
                : "Hệ thống đang nhận nhiều yêu cầu. Thử lại sau ít phút.",
            NearbyAmenitiesFetchOutcome.NotFound or NearbyAmenitiesFetchOutcome.MissingCoordinates
                => "Không xác định được vị trí trên bản đồ để tải tiện ích.",
            _ => "Không tải được tiện ích quanh khu vực này. Kiểm tra kết nối rồi thử lại."
        };
}
