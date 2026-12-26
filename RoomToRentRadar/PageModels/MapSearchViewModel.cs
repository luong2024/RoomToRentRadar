using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models.Contracts;
using RoomToRentRadar.Services;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadar.PageModels;

public partial class MapSearchViewModel : ObservableObject
{
    private readonly ISpatialSearchService _spatialSearchService;
    private readonly INavigationService? _navigationService;

    private bool _isDrawingMode;
    private bool _hasPolygon;
    private bool _isSearching;
    private int _resultCount;
    private string _statusMessage = "Bấm \"Vẽ khoanh vùng\" rồi khoanh vùng khu vực tìm trọ";
    private bool _hasError;
    private string _errorMessage = string.Empty;
    private MapPinItemModel? _selectedPin;
    private string _savedAreaNameInput = string.Empty;
    private bool _isApplyingSavedArea;
    private int _searchVersion;

    private readonly IAuthSessionService? _session;

    public MapSearchViewModel(ISpatialSearchService spatialSearchService, INavigationService? navigationService = null, IAuthSessionService? session = null)
    {
        _session = session;
        _spatialSearchService = spatialSearchService;
        _navigationService = navigationService;

        ToggleDrawModeCommand = new RelayCommand(ToggleDrawMode);
        ClearPolygonCommand = new RelayCommand(ClearPolygon);
        SelectPinCommand = new RelayCommand<MapPinItemModel>(SelectPin);
        SelectNextPinCommand = new RelayCommand(SelectNextPin);
        SelectPreviousPinCommand = new RelayCommand(SelectPreviousPin);
        ClosePinPreviewCommand = new RelayCommand(ClosePinPreview);
        OpenSelectedPinDetailCommand = new RelayCommand(OpenSelectedPinDetail);
        SaveCurrentAreaCommand = new RelayCommand(SaveCurrentArea);
        ApplySavedAreaCommand = new AsyncRelayCommand<SavedSearchAreaModel>(ApplySavedAreaAsync);
        RemoveSavedAreaCommand = new RelayCommand<SavedSearchAreaModel>(RemoveSavedArea);

        if (session is null) SeedDefaultSavedAreas();
        else session.Changed += (_, _) => { SavedAreas.Clear(); OnPropertyChanged(nameof(HasSavedAreas)); };
    }

    /// <summary>Danh sách phòng khớp vùng vẽ (kết quả của T05.1 và đầu vào cho T05.3).</summary>
    public ObservableCollection<SpatialSearchPinDto> MatchedRooms { get; } = [];

    /// <summary>Danh sách ghim bản đồ hiển thị trực quan và mở Preview Card (T05.3).</summary>
    public ObservableCollection<MapPinItemModel> MapPins { get; } = [];

    /// <summary>Danh sách các khu vực polygon đã lưu để lọc nhanh quanh ICTU (T05.3).</summary>
    public ObservableCollection<SavedSearchAreaModel> SavedAreas { get; } = [];

    /// <summary>Vòng tọa độ GeoJSON [lng, lat] đã khép kín hiện tại.</summary>
    public IReadOnlyList<double[]> CurrentPolygonGeoJson { get; private set; } = [];

    public bool IsDrawingMode
    {
        get => _isDrawingMode;
        set
        {
            if (SetProperty(ref _isDrawingMode, value))
            {
                OnPropertyChanged(nameof(DrawToggleButtonText));
                StatusMessage = value
                    ? "Rê ngón tay trên bản đồ để khoanh khu vực tìm phòng"
                    : HasPolygon
                        ? $"Tìm thấy {ResultCount} phòng trong vùng đã vẽ"
                        : "Bấm \"Vẽ khoanh vùng\" rồi khoanh vùng khu vực tìm trọ";
            }
        }
    }

    public bool HasPolygon
    {
        get => _hasPolygon;
        set
        {
            if (SetProperty(ref _hasPolygon, value))
            {
                OnPropertyChanged(nameof(CanSaveCurrentArea));
            }
        }
    }

    public bool IsSearching
    {
        get => _isSearching;
        set => SetProperty(ref _isSearching, value);
    }

    public int ResultCount
    {
        get => _resultCount;
        set => SetProperty(ref _resultCount, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public bool HasError
    {
        get => _hasError;
        set => SetProperty(ref _hasError, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        set => SetProperty(ref _errorMessage, value);
    }

    public string DrawToggleButtonText => IsDrawingMode ? "Đang vẽ..." : "Vẽ khoanh vùng";

    public MapPinItemModel? SelectedPin
    {
        get => _selectedPin;
        set
        {
            if (SetProperty(ref _selectedPin, value))
            {
                MapSearchHelper.SetSelectedPin(MapPins, value);
                OnPropertyChanged(nameof(HasSelectedPin));
                OnPropertyChanged(nameof(SelectedPinPositionText));
            }
        }
    }

    public bool HasSelectedPin => SelectedPin is not null;

    public bool HasMatchedPins => MapPins.Count > 0;

    public bool CanSaveCurrentArea => HasPolygon && CurrentPolygonGeoJson.Count >= 4;

    public bool HasSavedAreas => SavedAreas.Count > 0;

    public string SavedAreaNameInput
    {
        get => _savedAreaNameInput;
        set => SetProperty(ref _savedAreaNameInput, value);
    }

    public string? LastOpenedRoomDetailId { get; private set; }

    public string SelectedPinPositionText => MapSearchHelper.FormatPinPosition(MapPins, SelectedPin);

    public event Action? MapPinsChanged;
    public event Action<IReadOnlyList<double[]>>? SavedAreaPolygonApplied;
    public event Action<MapPinItemModel>? RoomDetailNavigationRequested;

    public IRelayCommand ToggleDrawModeCommand { get; }
    public IRelayCommand ClearPolygonCommand { get; }
    public IRelayCommand<MapPinItemModel> SelectPinCommand { get; }
    public IRelayCommand SelectNextPinCommand { get; }
    public IRelayCommand SelectPreviousPinCommand { get; }
    public IRelayCommand ClosePinPreviewCommand { get; }
    public IRelayCommand OpenSelectedPinDetailCommand { get; }
    public IRelayCommand SaveCurrentAreaCommand { get; }
    public IAsyncRelayCommand<SavedSearchAreaModel> ApplySavedAreaCommand { get; }
    public IRelayCommand<SavedSearchAreaModel> RemoveSavedAreaCommand { get; }

    public void SelectPinById(string? roomId)
    {
        var match = MapSearchHelper.FindPinById(MapPins, roomId);
        if (match is not null)
        {
            SelectedPin = match;
        }
    }

    public async Task ExecuteSpatialSearchAsync(
        IReadOnlyList<double[]> geoJsonRing,
        CancellationToken cancellationToken = default)
    {
        if (geoJsonRing.Count < 4)
        {
            IsDrawingMode = false;
            StatusMessage = "Vùng vẽ cần ít nhất 3 điểm. Vui lòng vẽ lại rộng hơn.";
            return;
        }

        var version = ++_searchVersion;

        if (!_isApplyingSavedArea)
        {
            MapSearchHelper.SetActiveSavedArea(SavedAreas, active: null);
        }

        try
        {
            IsSearching = true;
            HasError = false;
            ErrorMessage = string.Empty;
            CurrentPolygonGeoJson = geoJsonRing;
            HasPolygon = true;
            IsDrawingMode = false;
            StatusMessage = "Đang tìm phòng trong vùng đã vẽ...";

            var response = await _spatialSearchService.SearchInPolygonAsync(
                geoJsonRing,
                "distance",
                cancellationToken);

            if (version != _searchVersion) return;

            MapSearchHelper.ReplaceCollection(MatchedRooms, response.Items);
            MapSearchHelper.ReplaceCollection(MapPins, MapSearchHelper.ToMapPins(response.Items));

            SelectedPin = MapPins.FirstOrDefault();
            ResultCount = response.TotalCount > 0 ? response.TotalCount : MatchedRooms.Count;

            NotifyPinStateChanged();

            StatusMessage = ResultCount > 0
                ? $"Tìm thấy {ResultCount} phòng trong vùng đã khoanh"
                : "Không có phòng nào trong vùng vừa vẽ. Thử khoanh rộng hơn quanh khu vực trường.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (version != _searchVersion) return;
            HasError = true;
            ErrorMessage = $"Lỗi tìm kiếm khu vực: {ex.Message}";
            StatusMessage = "Không thể tìm kiếm khu vực vừa vẽ.";
        }
        finally
        {
            if (version == _searchVersion) IsSearching = false;
        }
    }

    [RelayCommand]
    public async Task OpenRoomDetailAsync(SpatialSearchPinDto? room)
    {
        if (room is null || _navigationService is null)
            return;

        await _navigationService.GoToAsync("roomdetail", new Dictionary<string, object>
        {
            ["id"] = room.Id
        });
    }

    private void ToggleDrawMode()
    {
        if (IsSearching) return;
        HasError = false;
        ErrorMessage = string.Empty;
        IsDrawingMode = !IsDrawingMode;
    }

    private void ClearPolygon()
    {
        _searchVersion++;
        IsSearching = false;
        CurrentPolygonGeoJson = [];
        MatchedRooms.Clear();
        MapPins.Clear();
        SelectedPin = null;
        ResultCount = 0;
        HasPolygon = false;
        IsDrawingMode = false;
        HasError = false;
        ErrorMessage = string.Empty;

        MapSearchHelper.SetActiveSavedArea(SavedAreas, active: null);
        NotifyPinStateChanged();
        StatusMessage = "Đã xóa vùng vẽ. Bấm \"Vẽ khoanh vùng\" để khoanh lại";
    }

    private void SelectPin(MapPinItemModel? pin) => SelectedPin = pin;

    private void SelectNextPin() => SelectedPin = MapSearchHelper.GetAdjacentPin(MapPins, SelectedPin, step: 1);

    private void SelectPreviousPin() => SelectedPin = MapSearchHelper.GetAdjacentPin(MapPins, SelectedPin, step: -1);

    private void ClosePinPreview() => SelectedPin = null;

    private void OpenSelectedPinDetail()
    {
        if (SelectedPin is null)
            return;

        LastOpenedRoomDetailId = SelectedPin.Id;
        OnPropertyChanged(nameof(LastOpenedRoomDetailId));
        StatusMessage = $"Đang mở chi tiết phòng {SelectedPin.Title}";
        RoomDetailNavigationRequested?.Invoke(SelectedPin);
    }

    private void SaveCurrentArea()
    {
        if (_session is not null && _session.UserRole != "Student")
        {
            StatusMessage = "Đăng nhập bằng tài khoản sinh viên để lưu khu vực tìm kiếm.";
            return;
        }
        if (!CanSaveCurrentArea)
        {
            StatusMessage = "Hãy vẽ hoặc chọn một khu vực trước khi lưu.";
            return;
        }

        MapSearchHelper.SetActiveSavedArea(SavedAreas, active: null);
        var matchedCount = ResultCount > 0 ? ResultCount : MapPins.Count;
        var newArea = MapSearchHelper.CreateSavedArea(
            SavedAreaNameInput,
            SavedAreas.Count,
            CurrentPolygonGeoJson,
            matchedCount);

        SavedAreas.Insert(0, newArea);
        SavedAreaNameInput = string.Empty;
        OnPropertyChanged(nameof(HasSavedAreas));
        StatusMessage = $"Đã lưu khu vực \"{newArea.Name}\" ({newArea.MatchedRoomCount} phòng).";
    }

    private async Task ApplySavedAreaAsync(SavedSearchAreaModel? area)
    {
        if (IsSearching || area is null || area.PolygonGeoJson.Count < 4)
            return;

        MapSearchHelper.SetActiveSavedArea(SavedAreas, active: area);
        _isApplyingSavedArea = true;
        try
        {
            await ExecuteSpatialSearchAsync(area.PolygonGeoJson);
            if (!ReferenceEquals(CurrentPolygonGeoJson, area.PolygonGeoJson)) return;
            area.MatchedRoomCount = ResultCount;
            area.IsActive = true;
            SavedAreaPolygonApplied?.Invoke(area.PolygonGeoJson);
            StatusMessage = $"Đã áp dụng khu vực \"{area.Name}\" • {ResultCount} phòng";
        }
        finally
        {
            _isApplyingSavedArea = false;
        }
    }

    private void RemoveSavedArea(SavedSearchAreaModel? area)
    {
        if (area is null)
            return;

        SavedAreas.Remove(area);
        OnPropertyChanged(nameof(HasSavedAreas));
        StatusMessage = $"Đã xóa khu vực \"{area.Name}\".";
    }

    private void SeedDefaultSavedAreas()
    {
        MapSearchHelper.ReplaceCollection(SavedAreas, MapSearchHelper.CreateDefaultSavedAreas());
        OnPropertyChanged(nameof(HasSavedAreas));
    }

    private void NotifyPinStateChanged()
    {
        OnPropertyChanged(nameof(HasMatchedPins));
        OnPropertyChanged(nameof(CanSaveCurrentArea));
        OnPropertyChanged(nameof(SelectedPinPositionText));
        MapPinsChanged?.Invoke();
    }
}
