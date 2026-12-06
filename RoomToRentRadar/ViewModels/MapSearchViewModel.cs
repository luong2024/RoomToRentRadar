using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Services;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Interactions;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Storage;
using RoomToRentRadar.Helpers;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Models;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.SavedSearches;

namespace RoomToRentRadar.ViewModels;

public partial class MapSearchViewModel : ObservableObject
{
    public const int ResultLimit = 100;

    private readonly IListingsApiClient _listingsApiClient;
    private readonly MapNotificationsController _notifications;
    private readonly MapSavedAreaController _savedAreas;
    private readonly MapAmenitiesController? _amenities;
    private readonly IErrorHandler _errorHandler;
    private CancellationTokenSource? _searchCts;
    private readonly INavigationService? _navigationService;
    private string? _nextCursor;
    private readonly HashSet<Guid> _listingIds = [];
    private bool _restoringArea;
    private bool _areaRejected;

    public MapSearchViewModel(
        IListingsApiClient listingsApiClient,
        ISavedSearchesApiClient savedSearchesApiClient,
        INotificationsApiClient notificationsApiClient,
        ISavedAreaSearchStore savedAreaStore,
        IErrorHandler errorHandler,
        INavigationService? navigationService = null,
        INearbyAmenitiesClient? amenitiesApiClient = null)
    {
        _listingsApiClient = listingsApiClient;
        _notifications = new MapNotificationsController(
            notificationsApiClient,
            errorHandler,
            message => StatusMessage = message);
        _notifications.PropertyChanged += OnNotificationsPropertyChanged;
        _savedAreas = new MapSavedAreaController(savedSearchesApiClient, savedAreaStore);
        _amenities = amenitiesApiClient is null ? null : new MapAmenitiesController(amenitiesApiClient);
        if (_amenities is not null)
        {
            _amenities.PropertyChanged += OnAmenitiesPropertyChanged;
            _amenities.MarkersChanged += OnAmenitiesMarkersChanged;
        }
        _errorHandler = errorHandler;
        _navigationService = navigationService;

        TryLoadSavedAreas();
    }

    /// <summary>Raised when the draft polygon or the pins need to be redrawn.</summary>
    public event EventHandler? MapDataChanged;

    /// <summary>Raised after a polygon is closed so the map can fit its bounds.</summary>
    public event EventHandler? FocusRequested;

    public PolygonDraft Draft { get; } = new();

    public ObservableCollection<MapListingItem> Listings { get; } = [];

    public ReadOnlyObservableCollection<SavedAreaSearch> SavedAreas => _savedAreas.Items;

    public ObservableCollection<MapNotificationItem> Notifications => _notifications.Items;

    public MapAmenitiesController? Amenities => _amenities;

    public IReadOnlyList<MapAmenityFilterChip> AmenityChips => _amenities?.Chips ?? [];

    public IReadOnlyList<MapSortOption> SortOptions { get; } = MapSortOption.All;

    [ObservableProperty]
    public partial bool IsDrawing { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingMore { get; set; }

    public bool CanLoadMore => _nextCursor is not null && !IsBusy && !IsLoadingMore && HasPolygon;

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanLoadMore));
        OnPropertyChanged(nameof(CanSaveCurrentArea));
        NotifyPresentationChanged();
    }
    partial void OnIsLoadingMoreChanged(bool value)
    {
        OnPropertyChanged(nameof(CanLoadMore));
        NotifyPresentationChanged();
    }

    [ObservableProperty]
    public partial string StatusMessage { get; set; }
        = "Chạm “Vẽ khu vực”, sau đó chạm lên bản đồ để thêm đỉnh.";

    [ObservableProperty]
    public partial string ResultsText { get; set; } = "";

    [ObservableProperty]
    public partial MapListingItem? SelectedListing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedAmenity))]
    [NotifyPropertyChangedFor(nameof(ShowAmenityPreview))]
    public partial MapAmenityMarkerItem? SelectedAmenity { get; set; }

    [ObservableProperty]
    public partial int SelectedSortIndex { get; set; } = 1;

    [ObservableProperty]
    public partial string NewAreaName { get; set; } = "";

    [ObservableProperty]
    public partial SavedAreaSearch? SelectedSavedArea { get; set; }

    [ObservableProperty]
    public partial bool IsSavedPanelOpen { get; set; }

    [ObservableProperty]
    public partial bool IsNotificationsPanelOpen { get; set; }

    public bool IsNotificationsBusy => _notifications.IsBusy;

    [ObservableProperty]
    public partial bool IsAlertBusy { get; set; }

    public bool HasPolygon => Draft.IsClosed;
    public bool HasDraft => Draft.Vertices.Count > 0;
    public int DraftVertexCount => Draft.Vertices.Count;
    public string DrawingHint => IsDrawing
        ? StatusMessage
        : HasPolygon ? $"Vùng đã chọn · {DraftVertexCount} điểm" : "Vẽ vùng quanh nơi bạn muốn tìm trọ.";

    public bool HasSelection => SelectedListing is not null;

    /// <summary>The preview and the saved-area panel share the bottom corner on phones.</summary>
    public bool ShowPreviewCard => HasSelection && SelectedAmenity is null
        && !IsSavedPanelOpen && !IsNotificationsPanelOpen;

    public bool HasSelectedAmenity => SelectedAmenity is not null;

    public bool ShowAmenityPreview => HasSelectedAmenity
        && !IsSavedPanelOpen && !IsNotificationsPanelOpen && !IsDrawing;

    public bool AmenityLayerEnabled => _amenities?.IsEnabled ?? false;

    public bool ShowAmenityFilters => AmenityLayerEnabled && !IsDrawing;

    public bool IsAmenityLoading => _amenities?.IsLoading ?? false;

    public string AmenityStatusText => _amenities?.StatusMessage ?? "";

    public bool HasAmenityStatus => !string.IsNullOrWhiteSpace(AmenityStatusText);

    public string AmenityAttribution => _amenities?.Attribution ?? "";

    public bool HasAmenityAttribution => !string.IsNullOrWhiteSpace(AmenityAttribution);

    public bool IsAmenityDataStale => _amenities?.IsStale ?? false;

    public bool HasResults => Listings.Count > 0;

    public bool HasSavedAreas => SavedAreas.Count > 0;

    public bool HasNotifications => _notifications.HasNotifications;

    public string NotificationsTitle => _notifications.Title;

    public bool HasSelectedSavedArea => SelectedSavedArea is not null;

    public bool CanToggleAlert => SelectedSavedArea is not null && !IsAlertBusy;

    public string AlertToggleText => SelectedSavedArea?.AlertState switch
    {
        SavedSearchAlertState.Active => "Tạm dừng",
        SavedSearchAlertState.Paused => "Bật lại",
        _ => "Bật thông báo"
    };

    public string AlertStateText => SelectedSavedArea?.AlertStateText
        ?? "Chọn một khu vực đã lưu để bật thông báo.";

    public bool ShowStartDrawing => !IsDrawing;

    public bool ShowDrawingTools => IsDrawing;

    public bool CanFinishDrawing => IsDrawing && Draft.Vertices.Count >= PolygonDraft.MinimumVertices;

    public bool CanSaveCurrentArea => HasPolygon && !_areaRejected && !IsBusy && !IsDrawing
        && !string.IsNullOrWhiteSpace(NewAreaName);

    public bool ShowSearchButton => HasPolygon && !IsDrawing;

    partial void OnIsDrawingChanged(bool value)
    {
        OnPropertyChanged(nameof(DrawingHint));
        OnPropertyChanged(nameof(ShowStartDrawing));
        OnPropertyChanged(nameof(ShowDrawingTools));
        OnPropertyChanged(nameof(CanFinishDrawing));
        OnPropertyChanged(nameof(CanSaveCurrentArea));
        OnPropertyChanged(nameof(ShowSearchButton));
        OnPropertyChanged(nameof(ShowAmenityFilters));
        OnPropertyChanged(nameof(ShowAmenityPreview));
        NotifyPresentationChanged();
    }

    partial void OnStatusMessageChanged(string value)
    {
        OnPropertyChanged(nameof(DrawingHint));
        NotifyPresentationChanged();
    }

    partial void OnSelectedListingChanged(MapListingItem? value)
    {
        if (value is not null && SelectedAmenity is not null)
        {
            SelectedAmenity = null;
        }

        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(ShowPreviewCard));
        MapDataChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedAmenityChanged(MapAmenityMarkerItem? value)
    {
        if (value is not null && SelectedListing is not null)
        {
            SelectedListing = null;
        }

        MapDataChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnIsSavedPanelOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowPreviewCard));
        OnPropertyChanged(nameof(ShowAmenityPreview));
        NotifyPresentationChanged();
    }

    partial void OnIsNotificationsPanelOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowPreviewCard));
        OnPropertyChanged(nameof(ShowAmenityPreview));
        NotifyPresentationChanged();
    }

    partial void OnIsAlertBusyChanged(bool value) => OnPropertyChanged(nameof(CanToggleAlert));

    partial void OnNewAreaNameChanged(string value) => OnPropertyChanged(nameof(CanSaveCurrentArea));

    partial void OnSelectedSavedAreaChanged(SavedAreaSearch? value)
    {
        OnPropertyChanged(nameof(HasSelectedSavedArea));
        OnPropertyChanged(nameof(CanToggleAlert));
        OnPropertyChanged(nameof(AlertToggleText));
        OnPropertyChanged(nameof(AlertStateText));
    }

    partial void OnSelectedSortIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SelectedSortLabel));
        if (Draft.IsClosed && !_restoringArea)
            SearchCommand.Execute(null);
    }

    public void AddVertex(double latitude, double longitude)
    {
        if (IsDrawing && Draft.Vertices.Count >= SavedAreaSearch.MaximumVertices)
        {
            StatusMessage = $"Khu vực có tối đa {SavedAreaSearch.MaximumVertices} đỉnh.";
            return;
        }
        if (!IsDrawing || !Draft.Add(new GeoPoint(latitude, longitude)))
            return;

        StatusMessage = Draft.Vertices.Count < PolygonDraft.MinimumVertices
            ? $"Đã thêm {Draft.Vertices.Count} điểm · tiếp tục chấm quanh vùng muốn tìm."
            : $"Đã thêm {Draft.Vertices.Count} điểm · tiếp tục chấm hoặc bấm Tìm phòng để khép vùng.";
        NotifyDraftChanged();
    }

    public void SelectListing(MapListingItem? listing)
        => SelectedListing = listing is null ? null : Listings.FirstOrDefault(item => item.Listing.Id == listing.Listing.Id);

    public void CancelPendingSearch()
    {
        Interlocked.Exchange(ref _searchCts, null)?.Cancel();
        IsBusy = false;
        IsLoadingMore = false;
    }

    private void ClearResults()
    {
        HasCompletedSearch = false;
        SearchFailed = false;
        SelectedListing = null;
        SelectedAmenity = null;
        Listings.Clear();
        _listingIds.Clear();
        _nextCursor = null;
        ResultsText = "";
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(CanLoadMore));
        MapDataChanged?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void StartDrawing()
    {
        CancelPendingSearch();
        Draft.Clear();
        ClearResults();
        _areaRejected = false;
        IsSavedPanelOpen = false;
        IsNotificationsPanelOpen = false;
        IsDrawing = true;
        OnPropertyChanged(nameof(HasResults));
        StatusMessage = "Chạm để chấm nhiều điểm quanh khu vực. Bấm Tìm phòng khi đã vẽ xong.";
        NotifyDraftChanged();
    }

    [RelayCommand]
    private void UndoVertex()
    {
        if (!IsDrawing || !Draft.RemoveLast())
            return;

        StatusMessage = Draft.Vertices.Count == 0
            ? "Chạm lên bản đồ để thêm đỉnh đầu tiên."
            : $"Còn {Draft.Vertices.Count} điểm · chạm để thêm hoặc bấm Tìm phòng khi đã vẽ xong.";
        NotifyDraftChanged();
    }

    [RelayCommand]
    private async Task FinishDrawingAsync()
    {
        if (Draft.CanClose && !Draft.HasValidGeometry)
        {
            StatusMessage = "Vùng bị tự cắt hoặc các điểm nằm trên một đường thẳng. Hãy hoàn tác điểm rồi vẽ lại.";
            return;
        }
        if (!Draft.Close())
        {
            StatusMessage = $"Cần ít nhất {PolygonDraft.MinimumVertices} đỉnh trước khi hoàn tất.";
            NotifyDraftChanged();
            return;
        }

        IsDrawing = false;
        StatusMessage = "Đang tìm phòng trong khu vực…";
        NotifyDraftChanged();
        FocusRequested?.Invoke(this, EventArgs.Empty);
        await SearchInternalAsync();
    }

    [RelayCommand]
    private void CancelDrawing()
    {
        CancelPendingSearch();
        Draft.Clear();
        ClearResults();
        IsDrawing = false;
        StatusMessage = "Đã xóa khu vực đang vẽ.";
        NotifyDraftChanged();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Search() => SearchInternalAsync();

    [RelayCommand]
    private Task LoadMoreAsync() => CanLoadMore ? SearchInternalAsync(true) : Task.CompletedTask;

    [RelayCommand]
    private async Task OpenSelectedListingAsync()
    {
        if (_navigationService is null || SelectedListing is not { } selected
            || !Listings.Contains(selected))
            return;
        try { await _navigationService.GoToRoomDetailAsync(selected.Listing.Id); }
        catch (Exception ex) { _errorHandler.HandleError(ex); }
    }

    private async Task SearchInternalAsync(bool append = false)
    {
        if (!Draft.IsClosed)
            return;

        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _searchCts, cts)?.Cancel();
        var cursor = append ? _nextCursor : null;
        var centroid = Draft.Centroid;
        if (!append)
        {
            ClearResults();
            _areaRejected = false;
            IsNotificationsPanelOpen = false;
        }
        SearchFailed = false;
        IsLoadingMore = append;
        IsBusy = !append;
        StatusMessage = append ? "Đang tải thêm phòng…" : "Đang tìm phòng trong khu vực…";
        try
        {
            var request = new AreaSearchRequest
            {
                Area = new AreaPolygon
                {
                    Type = "Polygon",
                    Coordinates = Draft.ToGeoJsonCoordinates()
                },
                Sort = SortOptions[Math.Clamp(SelectedSortIndex, 0, SortOptions.Count - 1)].WireValue,
                Limit = ResultLimit,
                Cursor = cursor
            };

            var result = await _listingsApiClient.SearchByAreaAsync(request, cts.Token);
            if (cts.IsCancellationRequested)
                return;

            foreach (var listing in result.Data)
            {
                if (!_listingIds.Add(listing.Id))
                    continue;
                Listings.Add(new MapListingItem(
                    listing,
                    GeoDistance.DistanceKm(centroid.Lat, centroid.Lng, listing.Lat, listing.Lng)));
            }

            HasCompletedSearch = true;
            _nextCursor = result.Pagination.HasMore ? result.Pagination.NextCursor : null;
            ResultsText = result.TotalCountCapped
                ? $"Hiển thị {Listings.Count} / {result.TotalCount}+ phòng"
                : $"Hiển thị {Listings.Count} / {result.TotalCount} phòng";
            StatusMessage = Listings.Count == 0
                ? "Không có phòng nào trong khu vực này."
                : $"Tìm thấy {result.TotalCount} phòng trong khu vực.";
        }
        catch (OperationCanceledException)
        {
            if (!cts.IsCancellationRequested)
            {
                SearchFailed = true;
                StatusMessage = "Tìm kiếm quá lâu. Vui lòng thử lại.";
            }
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.UnprocessableEntity)
        {
            if (!cts.IsCancellationRequested)
            {
                _areaRejected = true;
                SearchFailed = true;
                StatusMessage = InvalidAreaStatusMessage(ex.Code);
            }
        }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested)
                return;

            SearchFailed = true;
            StatusMessage = "Không thể tìm phòng trong khu vực. Kiểm tra kết nối và thử lại.";
            _errorHandler.HandleError(ex);
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                _searchCts = null;
                IsBusy = false;
                IsLoadingMore = false;
                OnPropertyChanged(nameof(HasResults));
                NotifyPresentationChanged();
                MapDataChanged?.Invoke(this, EventArgs.Empty);
            }

            cts.Dispose();
        }
    }

    private static string InvalidAreaStatusMessage(string? code) => code switch
    {
        "area_too_large" => "Khu vực quá lớn (tối đa 100 km²). Hãy xóa và vẽ khu vực nhỏ hơn.",
        "self_intersecting_area" => "Khu vực bị tự cắt. Hãy xóa và vẽ lại.",
        "invalid_area_vertex_count" => "Khu vực có quá nhiều đỉnh (tối đa 200). Hãy xóa và vẽ lại.",
        _ => "Khu vực vẽ không hợp lệ (có thể bị tự cắt hoặc quá lớn). Hãy xóa và vẽ lại."
    };

    [RelayCommand]
    private void SaveArea()
    {
        if (!Draft.IsClosed || IsBusy || IsDrawing || _areaRejected)
        {
            StatusMessage = "Hãy hoàn tất khu vực trước khi lưu.";
            return;
        }

        if (!TryLoadSavedAreas())
            return;

        var sortWire = SortOptions[Math.Clamp(SelectedSortIndex, 0, SortOptions.Count - 1)].WireValue;
        var result = _savedAreas.Save(NewAreaName.Trim(), Draft.Vertices.ToArray(), sortWire);
        StatusMessage = result.Message;
        if (!result.Succeeded)
            return;

        SelectedSavedArea = result.Area;
        NewAreaName = "";
        OnPropertyChanged(nameof(HasSavedAreas));
    }

    [RelayCommand]
    private void ApplySavedArea()
    {
        if (SelectedSavedArea is not { } saved || !SavedAreas.Contains(saved) || !saved.IsValid)
            return;

        CancelPendingSearch();
        ClearResults();
        if (!Draft.Load(saved.Vertices))
        {
            StatusMessage = $"Khu vực “{saved.Name}” không hợp lệ.";
            NotifyDraftChanged();
            return;
        }

        IsDrawing = false;
        IsSavedPanelOpen = false;
        _restoringArea = true;
        try { SelectedSortIndex = saved.Sort == ListingSortWire.PriceAsc ? 0 : 1; }
        finally { _restoringArea = false; }
        SelectedListing = null;
        Listings.Clear();
        ResultsText = "";
        OnPropertyChanged(nameof(HasResults));
        StatusMessage = $"Đang tìm phòng trong khu vực “{saved.Name}”…";
        NotifyDraftChanged();
        FocusRequested?.Invoke(this, EventArgs.Empty);
        SearchCommand.Execute(null);
    }

    [RelayCommand]
    private async Task DeleteSavedAreaAsync()
    {
        if (SelectedSavedArea is not { } saved)
            return;

        var result = await _savedAreas.DeleteAsync(saved);
        StatusMessage = result.Message;
        if (result.Error is { } error)
        {
            _errorHandler.HandleError(error);
        }
        if (!result.Succeeded)
            return;

        SelectedSavedArea = SavedAreas.FirstOrDefault();
        OnPropertyChanged(nameof(HasSavedAreas));
    }

    [RelayCommand]
    private async Task ToggleSavedAreaAlertAsync()
    {
        if (SelectedSavedArea is not { } area || IsAlertBusy)
            return;

        IsAlertBusy = true;
        try
        {
            var result = await _savedAreas.ToggleAlertAsync(area);
            StatusMessage = result.Message;
            if (result.Error is { } error)
            {
                _errorHandler.HandleError(error);
            }
            if (result.Area is { } updatedArea)
            {
                SelectSavedArea(updatedArea);
            }
        }
        finally
        {
            IsAlertBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleNotificationsAsync()
    {
        if (IsNotificationsPanelOpen)
        {
            IsNotificationsPanelOpen = false;
            return;
        }

        IsSavedPanelOpen = false;
        IsNotificationsPanelOpen = true;
        await _notifications.RefreshAsync();
    }

    [RelayCommand]
    private void ClearSelection() => SelectedListing = null;

    [RelayCommand]
    private void ClearAmenitySelection() => SelectedAmenity = null;

    [RelayCommand]
    private void ToggleAmenityLayer()
    {
        if (_amenities is null)
        {
            return;
        }

        _amenities.SetEnabled(!_amenities.IsEnabled);
        if (!_amenities.IsEnabled)
        {
            SelectedAmenity = null;
        }
    }

    [RelayCommand]
    private void ToggleAmenityCategory(MapAmenityFilterChip? chip)
    {
        if (chip is null)
        {
            return;
        }

        _amenities?.ToggleCategory(chip.Category);
    }

    public void SelectAmenity(MapAmenityMarkerItem marker) => SelectedAmenity = marker;

    public bool IsAmenitySelected(MapAmenityMarkerItem marker)
        => SelectedAmenity?.Id == marker.Id;

    public void RefreshAmenitiesForViewport(double lat, double lng, double radiusKm)
        => _amenities?.UpdateViewport(lat, lng, radiusKm);

    public void CancelAmenityRefresh() => _amenities?.Cancel();

    [RelayCommand]
    private void ToggleSavedAreas()
    {
        if (!IsSavedPanelOpen)
            IsNotificationsPanelOpen = false;
        IsSavedPanelOpen = !IsSavedPanelOpen;
    }

    private void OnAmenitiesMarkersChanged(object? sender, EventArgs e)
    {
        // A refreshed or filtered marker set can no longer contain the selected amenity;
        // never leave the preview card pointing at a marker that is not on the map.
        if (SelectedAmenity is { } selected
            && (_amenities is null
                || !_amenities.Markers.Any(marker => marker.Id == selected.Id)
                || !_amenities.IsCategorySelected(selected.Category)))
        {
            SelectedAmenity = null;
        }
    }

    private void OnAmenitiesPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MapAmenitiesController.IsEnabled):
                OnPropertyChanged(nameof(AmenityLayerEnabled));
                OnPropertyChanged(nameof(ShowAmenityFilters));
                MapDataChanged?.Invoke(this, EventArgs.Empty);
                break;
            case nameof(MapAmenitiesController.IsLoading):
                OnPropertyChanged(nameof(IsAmenityLoading));
                break;
            case nameof(MapAmenitiesController.StatusMessage):
                OnPropertyChanged(nameof(AmenityStatusText));
                OnPropertyChanged(nameof(HasAmenityStatus));
                break;
            case nameof(MapAmenitiesController.Attribution):
                OnPropertyChanged(nameof(AmenityAttribution));
                OnPropertyChanged(nameof(HasAmenityAttribution));
                break;
            case nameof(MapAmenitiesController.IsStale):
                OnPropertyChanged(nameof(IsAmenityDataStale));
                break;
        }
    }

    private void OnNotificationsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MapNotificationsController.IsBusy):
                OnPropertyChanged(nameof(IsNotificationsBusy));
                break;
            case nameof(MapNotificationsController.HasNotifications):
                OnPropertyChanged(nameof(HasNotifications));
                break;
            case nameof(MapNotificationsController.Title):
                OnPropertyChanged(nameof(NotificationsTitle));
                break;
        }
    }

    private void SelectSavedArea(SavedAreaSearch updatedArea)
    {
        SelectedSavedArea = updatedArea;
        OnPropertyChanged(nameof(AlertToggleText));
        OnPropertyChanged(nameof(AlertStateText));
        OnPropertyChanged(nameof(CanToggleAlert));
    }

    private bool TryLoadSavedAreas()
    {
        if (!_savedAreas.TryLoad(out var error))
        {
            StatusMessage = error;
            return false;
        }

        OnPropertyChanged(nameof(HasSavedAreas));
        return true;
    }

    private void NotifyDraftChanged()
    {
        OnPropertyChanged(nameof(HasDraft));
        OnPropertyChanged(nameof(DraftVertexCount));
        OnPropertyChanged(nameof(DrawingHint));
        OnPropertyChanged(nameof(HasPolygon));
        OnPropertyChanged(nameof(CanFinishDrawing));
        OnPropertyChanged(nameof(CanSaveCurrentArea));
        OnPropertyChanged(nameof(ShowSearchButton));
        NotifyPresentationChanged();
        MapDataChanged?.Invoke(this, EventArgs.Empty);
    }
}
