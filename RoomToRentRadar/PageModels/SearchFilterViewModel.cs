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
/// ViewModel bộ lọc tìm kiếm nhiều tiêu chí &amp; chip active filter (US04 / T04.2).
/// </summary>
public class SearchFilterViewModel : ObservableObject
{
    private const double DefaultMinArea = 10.0;
    private const double DefaultMaxArea = 50.0;
    private const int DefaultMaxDistanceMeters = 3000;
    private const string AllRoomTypesValue = "Tất cả";

    private readonly ISearchFilterService _searchFilterService;
    private readonly IAppNavigationService? _navigationService;
    private CancellationTokenSource? _searchCts;

    private string _minRentText = string.Empty, _maxRentText = string.Empty, _selectedRoomType = AllRoomTypesValue;
    private double _minArea = DefaultMinArea, _maxArea = DefaultMaxArea, _maxDistanceMeters = DefaultMaxDistanceMeters;
    private bool _onlyVerified = true, _isSearching, _isFromLiveApi;
    private int _totalResultCount;
    private SearchSortOptionModel _selectedSortOption;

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
        SelectRoomTypeCommand = new RelayCommand<RoomTypeOptionModel>(SelectRoomType);
        RemoveFilterChipCommand = new RelayCommand<ActiveFilterChipModel>(RemoveFilterChip);
        ApplyPricePresetCommand = new RelayCommand<string>(ApplyPricePreset);
        ApplyAreaPresetCommand = new RelayCommand<string>(ApplyAreaPreset);
        OpenRoomDetailCommand = new AsyncRelayCommand<FilteredRoomCardModel>(OpenRoomDetailAsync);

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
    public IRelayCommand<RoomTypeOptionModel> SelectRoomTypeCommand { get; }
    public IRelayCommand<ActiveFilterChipModel> RemoveFilterChipCommand { get; }
    public IRelayCommand<string> ApplyPricePresetCommand { get; }
    public IRelayCommand<string> ApplyAreaPresetCommand { get; }
    public IAsyncRelayCommand<FilteredRoomCardModel> OpenRoomDetailCommand { get; }

    public string MinRentText { get => _minRentText; set { if (SetProperty(ref _minRentText, value)) TriggerApplyFilters(); } }
    public string MaxRentText { get => _maxRentText; set { if (SetProperty(ref _maxRentText, value)) TriggerApplyFilters(); } }
    public bool OnlyVerified { get => _onlyVerified; set { if (SetProperty(ref _onlyVerified, value)) TriggerApplyFilters(); } }
    public bool IsSearching { get => _isSearching; private set => SetProperty(ref _isSearching, value); }
    public bool IsFromLiveApi { get => _isFromLiveApi; private set { if (SetProperty(ref _isFromLiveApi, value)) OnPropertyChanged(nameof(DataSourceBadgeText)); } }
    public string DataSourceBadgeText => IsFromLiveApi ? "🟢 API T04.1 trực tuyến" : "⚡ Bộ lọc Offline";
    public string ResultCountText => $"Tìm thấy {TotalResultCount} phòng phù hợp";
    public bool HasActiveFilters => ActiveFilterChips.Count > 0;
    public bool HasNoResults => !IsSearching && FilteredRooms.Count == 0;
    public int TotalResultCount { get => _totalResultCount; private set { if (SetProperty(ref _totalResultCount, value)) OnPropertyChanged(nameof(ResultCountText)); } }

    public double MinArea
    {
        get => _minArea;
        set { if (SetProperty(ref _minArea, value)) { OnPropertyChanged(nameof(FormattedAreaRange)); TriggerApplyFilters(); } }
    }

    public double MaxArea
    {
        get => _maxArea;
        set { if (SetProperty(ref _maxArea, value)) { OnPropertyChanged(nameof(FormattedAreaRange)); TriggerApplyFilters(); } }
    }

    public double MaxDistanceMeters
    {
        get => _maxDistanceMeters;
        set { if (SetProperty(ref _maxDistanceMeters, value)) { OnPropertyChanged(nameof(FormattedMaxDistance)); TriggerApplyFilters(); } }
    }

    public string SelectedRoomType
    {
        get => _selectedRoomType;
        set
        {
            if (!SetProperty(ref _selectedRoomType, value)) return;
            foreach (var opt in RoomTypeOptions)
            {
                opt.IsSelected = string.Equals(opt.Value, value, StringComparison.OrdinalIgnoreCase);
            }
            TriggerApplyFilters();
        }
    }

    public SearchSortOptionModel SelectedSortOption
    {
        get => _selectedSortOption;
        set { if (value is not null && SetProperty(ref _selectedSortOption, value)) TriggerApplyFilters(); }
    }

    public string FormattedMaxDistance => MaxDistanceMeters < 1000
        ? $"≤ {MaxDistanceMeters:0} m từ cổng ICTU"
        : $"≤ {MaxDistanceMeters / 1000.0:0.1} km từ cổng ICTU";

    public string FormattedAreaRange => $"{MinArea:0.#} m² – {MaxArea:0.#} m²";

    public async Task ClearFiltersAsync()
    {
        _minRentText = _maxRentText = string.Empty;
        _minArea = DefaultMinArea;
        _maxArea = DefaultMaxArea;
        _maxDistanceMeters = DefaultMaxDistanceMeters;
        _selectedRoomType = AllRoomTypesValue;
        _onlyVerified = true;
        _selectedSortOption = SortOptions[0];

        foreach (var opt in RoomTypeOptions)
        {
            opt.IsSelected = string.Equals(opt.Value, AllRoomTypesValue, StringComparison.OrdinalIgnoreCase);
        }

        OnPropertyChanged(nameof(MinRentText));
        OnPropertyChanged(nameof(MaxRentText));
        OnPropertyChanged(nameof(MinArea));
        OnPropertyChanged(nameof(MaxArea));
        OnPropertyChanged(nameof(FormattedAreaRange));
        OnPropertyChanged(nameof(MaxDistanceMeters));
        OnPropertyChanged(nameof(FormattedMaxDistance));
        OnPropertyChanged(nameof(SelectedRoomType));
        OnPropertyChanged(nameof(OnlyVerified));
        OnPropertyChanged(nameof(SelectedSortOption));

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

        _searchCts?.Cancel();
        _searchCts = cancellationToken == default
            ? new CancellationTokenSource()
            : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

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

            FilteredRooms.Clear();
            foreach (var card in SearchFilterLinqHelper.MapFilteredRooms(response.Items, OnlyVerified))
            {
                FilteredRooms.Add(card);
            }

            TotalResultCount = OnlyVerified
                ? Math.Min(response.TotalCount, FilteredRooms.Count == response.Items.Count ? response.TotalCount : FilteredRooms.Count)
                : response.TotalCount;
        }
        catch (OperationCanceledException)
        {
            // Expected when rapid filter edits supersede an earlier request
        }
        finally
        {
            IsSearching = false;
            OnPropertyChanged(nameof(HasActiveFilters));
            OnPropertyChanged(nameof(HasNoResults));
            OnPropertyChanged(nameof(ResultCountText));
        }
    }

    private void SelectRoomType(RoomTypeOptionModel? option)
    {
        if (option is not null) SelectedRoomType = option.Value;
    }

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
        if (room is not null && _navigationService is not null)
        {
            await _navigationService.NavigateToRoomDetailAsync(room.Id);
        }
    }
}
