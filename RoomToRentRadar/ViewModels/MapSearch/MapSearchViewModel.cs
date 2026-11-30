using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models.MapSearch;

namespace RoomToRentRadar.ViewModels.MapSearch;

public partial class MapSearchViewModel : ObservableObject
{
    // Default initial location: ICTU Campus (Thai Nguyen University of Information and Communication Technology)
    public const double DefaultLatitude = 21.5855;
    public const double DefaultLongitude = 105.8075;
    public const double DefaultDistanceKm = 2.0;

    /// <summary>
    /// Minimum enclosed search area in square meters (approx 20m x 20m = 400 mÂ²).
    /// </summary>
    public const double MinimumPolygonAreaSquareMeters = MapBoundaryGeometry.MinimumAreaSquareMeters;

    /// <summary>
    /// Backwards compatibility alias for MinimumPolygonAreaSquareMeters.
    /// </summary>
    public const double MinimumPolygonAreaThreshold = MinimumPolygonAreaSquareMeters;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartDrawing))]
    [NotifyPropertyChangedFor(nameof(IsInteractingMode))]
    [NotifyPropertyChangedFor(nameof(ShowCompletedToolbar))]
    [NotifyPropertyChangedFor(nameof(BackButtonText))]
    private bool _isDrawingMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartDrawing))]
    [NotifyPropertyChangedFor(nameof(IsInteractingMode))]
    [NotifyPropertyChangedFor(nameof(ShowCompletedToolbar))]
    [NotifyPropertyChangedFor(nameof(BackButtonText))]
    private bool _isEditingMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartDrawing))]
    [NotifyPropertyChangedFor(nameof(ShowCompletedToolbar))]
    private bool _hasDrawnPolygon;

    public bool CanStartDrawing => !IsDrawingMode && !IsEditingMode && !HasDrawnPolygon;
    public bool IsInteractingMode => IsDrawingMode || IsEditingMode;
    public bool ShowCompletedToolbar => HasDrawnPolygon && !IsDrawingMode && !IsEditingMode;
    public string BackButtonText => IsInteractingMode ? "Back" : "Home";

    [ObservableProperty]
    private int _vertexCount;

    [ObservableProperty]
    private string _statusMessage = "Tap 'Draw area' to search rooms by neighbourhood";

    [ObservableProperty]
    private bool _isAreaConfirmed;

    private (GeoCoordinate[] Points, bool Confirmed)? _boundaryBeforeEdit;

    private readonly ObservableCollection<GeoCoordinate> _polygonCoordinates = new();

    public ReadOnlyObservableCollection<GeoCoordinate> PolygonCoordinates { get; }

    public ObservableCollection<EditableAnchorPin> EditAnchorPins { get; } = new();

    public Action? OnNavigateBackRequested { get; set; }

    public Func<string, string, string, Task>? AlertHandler { get; set; }

    public MapSearchViewModel()
    {
        PolygonCoordinates = new(_polygonCoordinates);
    }

    [RelayCommand]
    public void StartDrawing()
    {
        if (IsEditingMode)
            CancelDrawing();
        IsEditingMode = false;
        IsDrawingMode = true;
        StatusMessage = "Draw a freehand loop around the area you care about";
    }

    [RelayCommand]
    public void StartEditing()
    {
        if (!HasDrawnPolygon || IsEditingMode)
            return;

        IsDrawingMode = false;
        _boundaryBeforeEdit = (PolygonCoordinates.ToArray(), IsAreaConfirmed);
        IsEditingMode = true;
        BuildEditAnchors();
        StatusMessage = "Drag pins to adjust boundary shape";
    }

    [RelayCommand]
    public void FinishEditing()
    {
        if (!HasValidBoundary())
        {
            SetInvalidBoundaryStatus();
            return;
        }

        _boundaryBeforeEdit = null;
        IsEditingMode = false;
        StatusMessage = "Boundary updated";
    }

    [RelayCommand]
    public void HandleBack()
    {
        if (IsDrawingMode)
        {
            IsDrawingMode = false;
        }
        else if (IsEditingMode)
        {
            CancelDrawing();
        }
        else
        {
            OnNavigateBackRequested?.Invoke();
        }
    }

    [RelayCommand]
    public void CancelDrawing()
    {
        if (_boundaryBeforeEdit is { } snapshot)
        {
            for (int i = 0; i < snapshot.Points.Length; i++)
            {
                _polygonCoordinates[i] = snapshot.Points[i];
            }
            BuildEditAnchors();
            IsAreaConfirmed = snapshot.Confirmed;
            _boundaryBeforeEdit = null;
        }
        IsDrawingMode = false;
        IsEditingMode = false;
        StatusMessage = HasDrawnPolygon
            ? "Search area defined"
            : "Tap 'Draw area' to search rooms by neighbourhood";
    }

    [RelayCommand]
    public void ClearPolygon()
    {
        _boundaryBeforeEdit = null;
        _polygonCoordinates.Clear();
        EditAnchorPins.Clear();
        HasDrawnPolygon = false;
        IsDrawingMode = false;
        IsEditingMode = false;
        IsAreaConfirmed = false;
        VertexCount = 0;
        StatusMessage = "Tap 'Draw area' to search rooms by neighbourhood";
    }

    [RelayCommand]
    public void DrawAgain()
    {
        ClearPolygon();
        StartDrawing();
    }

    /// <summary>
    /// Confirms the defined search area boundary.
    /// </summary>
    [RelayCommand]
    public async Task ConfirmAreaAsync()
    {
        if (!HasDrawnPolygon || PolygonCoordinates.Count < 3)
        {
            StatusMessage = "Please draw a valid area before confirming.";
            return;
        }

        if (!HasValidBoundary())
        {
            StartEditing();
            SetInvalidBoundaryStatus();
            return;
        }

        IsAreaConfirmed = true;
        StatusMessage = $"Area confirmed with {VertexCount} vertices.";

        if (AlertHandler is { } showAlert)
        {
            await showAlert(
                "Search Area Confirmed",
                $"Search boundary with {VertexCount} vertices has been recorded.",
                "OK");
        }
    }

    private bool HasValidBoundary() =>
        MapBoundaryGeometry.IsValidBoundary(PolygonCoordinates);

    private void SetInvalidBoundaryStatus()
    {
        IsAreaConfirmed = false;
        StatusMessage = "Adjust the points to form a valid search area.";
    }

    /// <summary>
    /// Alias for backwards compatibility with ViewProperties command.
    /// </summary>
    [RelayCommand]
    public Task ViewPropertiesAsync() => ConfirmAreaAsync();

    public void CompleteDrawing(IEnumerable<GeoCoordinate> geoPoints)
    {
        _boundaryBeforeEdit = null;
        IsAreaConfirmed = false;
        _polygonCoordinates.Clear();

        var (points, area, error) = MapBoundaryGeometry.PrepareBoundary(geoPoints);
        if (error is { } boundaryError)
        {
            HasDrawnPolygon = false;
            VertexCount = 0;
            StatusMessage = boundaryError switch
            {
                MapBoundaryError.TooFewPoints => "Area is too small. Please draw at least 3 distinct points.",
                MapBoundaryError.InvalidOutline => "Draw a clearer outline and try again.",
                MapBoundaryError.AreaTooSmall =>
                    $"Drawn area is too flat or small. Draw at least {MapBoundaryGeometry.MinimumAreaSquareMeters:F0} m² and try again.",
                MapBoundaryError.TooManyTurns => "Draw a simpler outline with fewer turns and try again.",
                _ => throw new ArgumentOutOfRangeException(nameof(boundaryError))
            };
            IsDrawingMode = true;
            return;
        }

        foreach (var point in points)
        {
            _polygonCoordinates.Add(point);
        }

        HasDrawnPolygon = true;
        VertexCount = points.Count;
        StatusMessage = $"Search area defined ({VertexCount} points, {area:F0} m²)";
        IsDrawingMode = false;
    }

    public void UpdateAnchorPosition(int index, GeoCoordinate newCoord)
    {
        if (index >= 0 && index < PolygonCoordinates.Count)
        {
            if (!double.IsFinite(newCoord.Latitude) || !double.IsFinite(newCoord.Longitude) ||
                PolygonCoordinates[index] == newCoord)
                return;

            IsAreaConfirmed = false;
            _polygonCoordinates[index] = newCoord;
            if (index < EditAnchorPins.Count)
            {
                EditAnchorPins[index].Latitude = newCoord.Latitude;
                EditAnchorPins[index].Longitude = newCoord.Longitude;
            }
        }
    }

    private void BuildEditAnchors()
    {
        EditAnchorPins.Clear();
        foreach (var p in PolygonCoordinates)
        {
            int i = EditAnchorPins.Count;
            EditAnchorPins.Add(new EditableAnchorPin(i, p.Latitude, p.Longitude));
        }
    }
}
