using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Models.Contracts;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// ViewModel bộ lọc tìm kiếm nhiều tiêu chí theo kiến trúc STAY.TN (US04 / T04.2).
/// </summary>
public class SearchFilterViewModel : ObservableObject
{
    private const double DefaultMinArea = 10.0;
    private const double DefaultMaxArea = 50.0;
    private const int DefaultMaxDistanceMeters = 3000;
    private const string AllRoomTypesValue = "Tất cả";

    private readonly ISearchFilterService _searchFilterService;
    private readonly IAppNavigationService? _navigationService;
    private readonly HashSet<string> _savedRoomIds = ["room-2026-001"];
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _toastCts;

    private string _searchText = string.Empty, _minRentText = string.Empty, _maxRentText = string.Empty;
    private string _selectedRoomType = AllRoomTypesValue, _toastMessage = string.Empty;
    private string? _lastToggledSavedId;
    private bool _lastToggledWasSaved;
    private double _minArea = DefaultMinArea, _maxArea = DefaultMaxArea, _maxDistanceMeters = DefaultMaxDistanceMeters;
    private bool _onlyVerified = true, _onlySaved, _isSearching, _isFromLiveApi;
    private bool _isMobilePreviewMode, _isFilterDrawerOpen, _isQuickViewOpen, _isToastVisible;
    private int _totalResultCount, _totalCatalogCount = 8;
    private SearchSortOptionModel _selectedSortOption;
    private FilteredRoomCardModel? _selectedQuickViewRoom;

    public SearchFilterViewModel(
        ISearchFilterService searchFilterService,
        IAppNavigationService? navigationService = null)
    {
        ArgumentNullException.ThrowIfNull(searchFilterService);
        _searchFilterService = searchFilterService;
        _navigationService = navigationService;
        _selectedSortOption = SortOptions[0];

        ClearFiltersCommand = new AsyncRelayCommand(ClearFiltersAsync);
        ApplyFiltersCommand = new AsyncRelayCommand(() => ApplyFiltersAsync());
        ApplyDrawerAndCloseCommand = new AsyncRelayCommand(ApplyDrawerAndCloseAsync);
        SelectRoomTypeCommand = new RelayCommand<RoomTypeOptionModel>(SelectRoomType);
        RemoveFilterChipCommand = new RelayCommand<ActiveFilterChipModel>(RemoveFilterChip);
        ApplyPricePresetCommand = new RelayCommand<string>(ApplyPricePreset);
        ApplyAreaPresetCommand = new RelayCommand<string>(ApplyAreaPreset);
        OpenRoomDetailCommand = new AsyncRelayCommand<FilteredRoomCardModel>(OpenRoomDetailAsync);
        ClearSearchCommand = new RelayCommand(() => SearchText = string.Empty);
        ToggleFilterDrawerCommand = new RelayCommand(() => IsFilterDrawerOpen = !IsFilterDrawerOpen);
        CloseFilterDrawerCommand = new RelayCommand(() => IsFilterDrawerOpen = false);
        SetDesktopModeCommand = new RelayCommand(() => IsMobilePreviewMode = false);
        SetMobileModeCommand = new RelayCommand(() => IsMobilePreviewMode = true);
        ToggleOnlySavedCommand = new RelayCommand(() => OnlySaved = !OnlySaved);
        ToggleSaveRoomCommand = new RelayCommand<FilteredRoomCardModel>(ToggleSaveRoom);
        UndoSaveCommand = new RelayCommand(UndoSave);
        OpenQuickViewCommand = new RelayCommand<FilteredRoomCardModel>(OpenQuickView);
        CloseQuickViewCommand = new RelayCommand(() => IsQuickViewOpen = false);

        foreach (var option in SearchFilterLinqHelper.CreateRoomTypeOptions(AllRoomTypesValue))
        {
            RoomTypeOptions.Add(option);
        }

        _ = ApplyFiltersAsync();
    }

    public IReadOnlyList<SearchSortOptionModel> SortOptions { get; } =
    [
        new("distance", "Gần ICTU nhất"),
        new("price_asc", "Giá thấp đến cao"),
        new("price_desc", "Giá cao đến thấp"),
        new("area_desc", "Diện tích lớn nhất")
    ];

    public ObservableCollection<ActiveFilterChipModel> ActiveFilterChips { get; } = [];
    public ObservableCollection<RoomTypeOptionModel> RoomTypeOptions { get; } = [];
    public ObservableCollection<FilteredRoomCardModel> FilteredRooms { get; } = [];

    public IAsyncRelayCommand ClearFiltersCommand { get; }
    public IAsyncRelayCommand ApplyFiltersCommand { get; }
    public IAsyncRelayCommand ApplyDrawerAndCloseCommand { get; }
    public IRelayCommand<RoomTypeOptionModel> SelectRoomTypeCommand { get; }
    public IRelayCommand<ActiveFilterChipModel> RemoveFilterChipCommand { get; }
    public IRelayCommand<string> ApplyPricePresetCommand { get; }
    public IRelayCommand<string> ApplyAreaPresetCommand { get; }
    public IAsyncRelayCommand<FilteredRoomCardModel> OpenRoomDetailCommand { get; }
    public IRelayCommand ClearSearchCommand { get; }
    public IRelayCommand ToggleFilterDrawerCommand { get; }
    public IRelayCommand CloseFilterDrawerCommand { get; }
    public IRelayCommand SetDesktopModeCommand { get; }
    public IRelayCommand SetMobileModeCommand { get; }
    public IRelayCommand ToggleOnlySavedCommand { get; }
    public IRelayCommand<FilteredRoomCardModel> ToggleSaveRoomCommand { get; }
    public IRelayCommand UndoSaveCommand { get; }
    public IRelayCommand<FilteredRoomCardModel> OpenQuickViewCommand { get; }
    public IRelayCommand CloseQuickViewCommand { get; }

    public string SearchText { get => _searchText; set { if (SetProperty(ref _searchText, value)) { OnPropertyChanged(nameof(HasSearchText)); TriggerApplyFilters(); } } }
    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);
    public string MinRentText { get => _minRentText; set { if (SetProperty(ref _minRentText, value)) TriggerApplyFilters(); } }
    public string MaxRentText { get => _maxRentText; set { if (SetProperty(ref _maxRentText, value)) TriggerApplyFilters(); } }
    public bool OnlyVerified { get => _onlyVerified; set { if (SetProperty(ref _onlyVerified, value)) TriggerApplyFilters(); } }
    public bool IsSearching { get => _isSearching; private set => SetProperty(ref _isSearching, value); }
    public bool IsFromLiveApi { get => _isFromLiveApi; private set { if (SetProperty(ref _isFromLiveApi, value)) OnPropertyChanged(nameof(DataSourceBadgeText)); } }
    public string DataSourceBadgeText => IsFromLiveApi ? "API T04.1 trực tuyến" : "Bộ lọc Offline";
    public string ResultCountText => $"Tìm thấy {TotalResultCount} phòng phù hợp";
    public string TotalSummaryText => $"Hiển thị {FilteredRooms.Count} / {Math.Max(_totalCatalogCount, FilteredRooms.Count)} kết quả";
    public int ActiveFilterCount => ActiveFilterChips.Count;
    public bool HasActiveFilters => ActiveFilterChips.Count > 0;
    public bool HasNoResults => !IsSearching && FilteredRooms.Count == 0;
    public int SavedCount => _savedRoomIds.Count;
    public bool OnlySaved { get => _onlySaved; set { if (SetProperty(ref _onlySaved, value)) { OnPropertyChanged(nameof(OnlySavedBgHex)); OnPropertyChanged(nameof(OnlySavedTextHex)); TriggerApplyFilters(); } } }
    public string OnlySavedBgHex => OnlySaved ? "#0F172A" : "#FFFFFF";
    public string OnlySavedTextHex => OnlySaved ? "#FFFFFF" : "#334155";
    public bool IsFilterDrawerOpen { get => _isFilterDrawerOpen; set => SetProperty(ref _isFilterDrawerOpen, value); }
    public bool IsQuickViewOpen { get => _isQuickViewOpen; set => SetProperty(ref _isQuickViewOpen, value); }
    public FilteredRoomCardModel? SelectedQuickViewRoom { get => _selectedQuickViewRoom; private set => SetProperty(ref _selectedQuickViewRoom, value); }
    public bool IsToastVisible { get => _isToastVisible; private set => SetProperty(ref _isToastVisible, value); }
    public string ToastMessage { get => _toastMessage; private set => SetProperty(ref _toastMessage, value); }

    public int TotalResultCount
    {
        get => _totalResultCount;
        private set { if (SetProperty(ref _totalResultCount, value)) { OnPropertyChanged(nameof(ResultCountText)); OnPropertyChanged(nameof(TotalSummaryText)); } }
    }

    public bool IsMobilePreviewMode
    {
        get => _isMobilePreviewMode;
        set
        {
            if (!SetProperty(ref _isMobilePreviewMode, value)) return;
            OnPropertyChanged(nameof(ViewportMaxWidth));
            OnPropertyChanged(nameof(GridSpan));
            OnPropertyChanged(nameof(DesktopModeBgHex));
            OnPropertyChanged(nameof(DesktopModeTextHex));
            OnPropertyChanged(nameof(MobileModeBgHex));
            OnPropertyChanged(nameof(MobileModeTextHex));
        }
    }

    public double ViewportMaxWidth => IsMobilePreviewMode ? 430 : 1280;
    public int GridSpan => IsMobilePreviewMode ? 1 : 3;
    public string DesktopModeBgHex => IsMobilePreviewMode ? "#F1F5F9" : "#0F172A";
    public string DesktopModeTextHex => IsMobilePreviewMode ? "#475569" : "#FFFFFF";
    public string MobileModeBgHex => IsMobilePreviewMode ? "#0F172A" : "#F1F5F9";
    public string MobileModeTextHex => IsMobilePreviewMode ? "#FFFFFF" : "#475569";

    public double MinArea { get => _minArea; set { if (SetProperty(ref _minArea, value)) { OnPropertyChanged(nameof(FormattedAreaRange)); TriggerApplyFilters(); } } }
    public double MaxArea { get => _maxArea; set { if (SetProperty(ref _maxArea, value)) { OnPropertyChanged(nameof(FormattedAreaRange)); TriggerApplyFilters(); } } }
    public double MaxDistanceMeters { get => _maxDistanceMeters; set { if (SetProperty(ref _maxDistanceMeters, value)) { OnPropertyChanged(nameof(FormattedMaxDistance)); TriggerApplyFilters(); } } }

    public string SelectedRoomType
    {
        get => _selectedRoomType;
        set
        {
            if (!SetProperty(ref _selectedRoomType, value)) return;
            foreach (var opt in RoomTypeOptions) opt.IsSelected = string.Equals(opt.Value, value, StringComparison.OrdinalIgnoreCase);
            TriggerApplyFilters();
        }
    }

    public SearchSortOptionModel SelectedSortOption { get => _selectedSortOption; set { if (value is not null && SetProperty(ref _selectedSortOption, value)) TriggerApplyFilters(); } }
    public string FormattedMaxDistance => MaxDistanceMeters < 1000 ? $"≤ {MaxDistanceMeters:0} m" : $"≤ {MaxDistanceMeters / 1000.0:0.1} km";
    public string FormattedAreaRange => $"{MinArea:0.#} m² – {MaxArea:0.#} m²";

    public async Task ClearFiltersAsync()
    {
        _searchText = _minRentText = _maxRentText = string.Empty;
        _minArea = DefaultMinArea;
        _maxArea = DefaultMaxArea;
        _maxDistanceMeters = DefaultMaxDistanceMeters;
        _selectedRoomType = AllRoomTypesValue;
        _onlyVerified = true;
        _onlySaved = false;
        _selectedSortOption = SortOptions[0];

        foreach (var opt in RoomTypeOptions) opt.IsSelected = string.Equals(opt.Value, AllRoomTypesValue, StringComparison.OrdinalIgnoreCase);

        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(HasSearchText));
        OnPropertyChanged(nameof(MinRentText));
        OnPropertyChanged(nameof(MaxRentText));
        OnPropertyChanged(nameof(MinArea));
        OnPropertyChanged(nameof(MaxArea));
        OnPropertyChanged(nameof(FormattedAreaRange));
        OnPropertyChanged(nameof(MaxDistanceMeters));
        OnPropertyChanged(nameof(FormattedMaxDistance));
        OnPropertyChanged(nameof(SelectedRoomType));
        OnPropertyChanged(nameof(OnlyVerified));
        OnPropertyChanged(nameof(OnlySaved));
        OnPropertyChanged(nameof(OnlySavedBgHex));
        OnPropertyChanged(nameof(OnlySavedTextHex));
        OnPropertyChanged(nameof(SelectedSortOption));

        IsFilterDrawerOpen = false;
        await ApplyFiltersAsync();
    }

    public async Task ApplyFiltersAsync(CancellationToken cancellationToken = default)
    {
        var minRent = SearchFilterLinqHelper.ParseOptionalDecimal(MinRentText);
        var maxRent = SearchFilterLinqHelper.ParseOptionalDecimal(MaxRentText);

        ActiveFilterChips.Clear();
        foreach (var chip in SearchFilterLinqHelper.BuildActiveFilterChips(
            minRent, maxRent, MinArea, MaxArea, DefaultMinArea, DefaultMaxArea,
            SelectedRoomType, AllRoomTypesValue, MaxDistanceMeters, DefaultMaxDistanceMeters))
        {
            ActiveFilterChips.Add(chip);
        }
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(ActiveFilterCount));

        _searchCts?.Cancel();
        _searchCts = cancellationToken == default ? new CancellationTokenSource() : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _searchCts.Token;

        try
        {
            IsSearching = true;
            OnPropertyChanged(nameof(HasNoResults));

            var query = new SearchListingsQueryContract
            {
                CampusId = "ictu-main",
                MinRent = minRent,
                MaxRent = maxRent,
                MinArea = MinArea > DefaultMinArea ? MinArea : null,
                MaxArea = MaxArea < DefaultMaxArea ? MaxArea : null,
                RoomType = string.Equals(SelectedRoomType, AllRoomTypesValue, StringComparison.OrdinalIgnoreCase) ? null : SelectedRoomType,
                MaxDistanceMeters = MaxDistanceMeters,
                SortBy = SelectedSortOption.Key,
                PageIndex = 1,
                PageSize = 20
            };

            var fetchResult = await _searchFilterService.SearchAsync(query, token);
            if (token.IsCancellationRequested) return;

            var response = fetchResult.Response;
            IsFromLiveApi = fetchResult.IsFromLiveApi;
            _totalCatalogCount = Math.Max(response.TotalCount, _totalCatalogCount);

            FilteredRooms.Clear();
            foreach (var card in SearchFilterLinqHelper.MapFilteredRooms(response.Items, OnlyVerified, SearchText, OnlySaved, _savedRoomIds))
            {
                FilteredRooms.Add(card);
            }

            TotalResultCount = (!string.IsNullOrWhiteSpace(SearchText) || OnlySaved || OnlyVerified)
                ? (FilteredRooms.Count == response.Items.Count ? response.TotalCount : FilteredRooms.Count)
                : response.TotalCount;
        }
        catch (OperationCanceledException) { }
        finally
        {
            IsSearching = false;
            OnPropertyChanged(nameof(HasActiveFilters));
            OnPropertyChanged(nameof(ActiveFilterCount));
            OnPropertyChanged(nameof(HasNoResults));
            OnPropertyChanged(nameof(ResultCountText));
            OnPropertyChanged(nameof(TotalSummaryText));
        }
    }

    private async Task ApplyDrawerAndCloseAsync()
    {
        IsFilterDrawerOpen = false;
        await ApplyFiltersAsync();
    }

    private void ToggleSaveRoom(FilteredRoomCardModel? room)
    {
        if (room is null) return;
        _lastToggledWasSaved = _savedRoomIds.Contains(room.Id);
        _lastToggledSavedId = room.Id;

        if (_lastToggledWasSaved) _savedRoomIds.Remove(room.Id);
        else _savedRoomIds.Add(room.Id);

        room.IsSaved = !_lastToggledWasSaved;
        OnPropertyChanged(nameof(SavedCount));
        ShowToastWithTimeout(_lastToggledWasSaved ? "Đã bỏ lưu phòng trọ." : "Đã lưu vào danh sách yêu thích.");
        if (OnlySaved) TriggerApplyFilters();
    }

    private void UndoSave()
    {
        if (string.IsNullOrEmpty(_lastToggledSavedId)) return;
        if (_lastToggledWasSaved) _savedRoomIds.Add(_lastToggledSavedId);
        else _savedRoomIds.Remove(_lastToggledSavedId);

        foreach (var card in FilteredRooms) card.IsSaved = _savedRoomIds.Contains(card.Id);
        _lastToggledSavedId = null;
        IsToastVisible = false;
        OnPropertyChanged(nameof(SavedCount));
        if (OnlySaved) TriggerApplyFilters();
    }

    private void ShowToastWithTimeout(string message)
    {
        ToastMessage = message;
        IsToastVisible = true;
        _toastCts?.Cancel();
        _toastCts = new CancellationTokenSource();
        var token = _toastCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(5000, token);
                IsToastVisible = false;
            }
            catch (OperationCanceledException) { }
        }, token);
    }

    private void OpenQuickView(FilteredRoomCardModel? room)
    {
        if (room is null) return;
        SelectedQuickViewRoom = room;
        IsQuickViewOpen = true;
    }

    private void SelectRoomType(RoomTypeOptionModel? option) { if (option is not null) SelectedRoomType = option.Value; }

    private void ApplyPricePreset(string? presetKey)
    {
        (_minRentText, _maxRentText) = presetKey switch
        {
            "under15" => ("500000", "1500000"),
            "15to20" => ("1500000", "2000000"),
            "20to30" => ("2000000", "3000000"),
            _ => (string.Empty, string.Empty)
        };
        OnPropertyChanged(nameof(MinRentText));
        OnPropertyChanged(nameof(MaxRentText));
        TriggerApplyFilters();
    }

    private void ApplyAreaPreset(string? presetKey)
    {
        (_minArea, _maxArea) = presetKey switch
        {
            "compact" => (15.0, 20.0),
            "standard" => (20.0, 28.0),
            "spacious" => (25.0, 50.0),
            _ => (DefaultMinArea, DefaultMaxArea)
        };
        OnPropertyChanged(nameof(MinArea));
        OnPropertyChanged(nameof(MaxArea));
        OnPropertyChanged(nameof(FormattedAreaRange));
        TriggerApplyFilters();
    }

    private void RemoveFilterChip(ActiveFilterChipModel? chip)
    {
        if (chip is null) return;
        switch (chip.Key)
        {
            case "minRent": MinRentText = string.Empty; break;
            case "maxRent": MaxRentText = string.Empty; break;
            case "area": ApplyAreaPreset(null); break;
            case "roomType": SelectedRoomType = AllRoomTypesValue; break;
            case "distance": MaxDistanceMeters = DefaultMaxDistanceMeters; break;
        }
    }

    private void TriggerApplyFilters() => _ = ApplyFiltersAsync();

    private async Task OpenRoomDetailAsync(FilteredRoomCardModel? room)
    {
        var target = room ?? SelectedQuickViewRoom;
        IsQuickViewOpen = false;
        if (target is not null && _navigationService is not null)
        {
            await _navigationService.NavigateToRoomDetailAsync(target.Id);
        }
    }
}
