using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Services;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Storage;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.ViewModels;

public partial class HomeViewModel : ObservableObject
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    private readonly IErrorHandler _errorHandler;
    private readonly INavigationService _navigationService;
    private readonly HomeListingFeed _feed;
    private readonly HomeComparisonState _comparison;
    private readonly HomeAuthSession _authSession;
    private ActiveListingFiltersDto? _appliedFilters;
    private readonly HomeFilterDraft _filterDraft = new();
    private bool _hasLoaded;

    [ObservableProperty]
    public partial bool IsSearchOpen { get; set; }

    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }

    [ObservableProperty]
    public partial HomeListingItem? SelectedListing { get; set; }

    [ObservableProperty]
    public partial bool IsFilterPanelOpen { get; set; }

    [ObservableProperty]
    public partial string PriceMinText { get; set; }

    [ObservableProperty]
    public partial string PriceMaxText { get; set; }

    [ObservableProperty]
    public partial string AreaMinText { get; set; }

    [ObservableProperty]
    public partial string AreaMaxText { get; set; }

    [ObservableProperty]
    public partial string FilterError { get; set; }

    public HomeViewModel(
        IListingsApiClient apiClient,
        IErrorHandler errorHandler,
        INavigationService navigationService,
        IRoomComparisonStore comparisonStore,
        AuthService? authService = null)
    {
        _errorHandler = errorHandler;
        _navigationService = navigationService;
        _feed = new HomeListingFeed(apiClient, errorHandler, comparisonStore);
        _feed.PropertyChanged += OnFeedPropertyChanged;
        _comparison = new HomeComparisonState(comparisonStore);
        _comparison.PropertyChanged += OnComparisonPropertyChanged;
        _authSession = new HomeAuthSession(authService);
        _authSession.PropertyChanged += OnAuthPropertyChanged;
        FilterError = string.Empty;
        PriceMinText = string.Empty;
        PriceMaxText = string.Empty;
        AreaMinText = string.Empty;
        AreaMaxText = string.Empty;

        foreach (var (label, roomType) in HomeFilterOptions.RoomTypes)
        {
            RoomTypeChips.Add(new FilterChip(
                label,
                roomType,
                chip => SelectRoomTypeChip(chip.Value as RoomType?)));
        }

        CampusChips.Add(new FilterChip("Tất cả", null, _ => SelectCampusChip(null)));
        foreach (var campus in HomeFilterOptions.Campuses)
        {
            CampusChips.Add(new FilterChip(
                campus.Name,
                campus,
                chip => SelectCampusChip(chip.Value as CampusOption)));
        }

        foreach (var kilometres in HomeFilterOptions.DistanceKilometres)
        {
            DistanceChips.Add(new FilterChip(
                $"{kilometres} km",
                kilometres,
                chip => SelectDistanceChip((int)chip.Value!)));
        }

        SelectRoomTypeChip(null);
        SelectCampusChip(null);
        SelectDistanceChip(HomeFilterOptions.DefaultDistanceKm);
        UpdateCampusSuggestions();

        PriceChips.Add(new FilterChip("Đến 2 triệu", ("", "2"), SelectPriceChip));
        PriceChips.Add(new FilterChip("2–3 triệu", ("2", "3"), SelectPriceChip));
        PriceChips.Add(new FilterChip("3–5 triệu", ("3", "5"), SelectPriceChip));
        PriceChips.Add(new FilterChip("Từ 5 triệu", ("5", ""), SelectPriceChip));
    }

    public ObservableCollection<HomeListingItem> Listings => _feed.Listings;

    public bool IsBusy => _feed.IsBusy;

    public bool IsLoadingMore => _feed.IsLoadingMore;

    public bool HasMore => _feed.HasMore;

    public string ResultsText => _feed.ResultsText;

    public string EmptyMessage => _feed.EmptyMessage;

    public string ErrorMessage => _feed.ErrorMessage;

    public int TotalCount => _feed.TotalCount;

    public bool IsTotalCountCapped => _feed.IsTotalCountCapped;

    public string CompareHint => _comparison.CompareHint;

    public bool IsSignedIn => _authSession.IsSignedIn;

    public string SignedInBadgeText => _authSession.SignedInBadgeText;

    public ObservableCollection<FilterSummaryChip> ActiveFilterChips { get; } = new();

    public ObservableCollection<FilterChip> RoomTypeChips { get; } = new();

    public ObservableCollection<FilterChip> CampusChips { get; } = new();

    public ObservableCollection<FilterChip> DistanceChips { get; } = new();

    public ObservableCollection<FilterChip> PriceChips { get; } = new();

    public ObservableCollection<CampusOption> CampusSuggestions { get; } = new();

    public bool HasLoaded => _hasLoaded;

    public int ActiveFilterCount => ActiveFilterChips.Count;

    public string FilterButtonText => ActiveFilterCount > 0 ? $"Bộ lọc ({ActiveFilterCount})" : "Bộ lọc";

    public string SearchDisplayText => _appliedFilters?.CampusLat is { } lat && _appliedFilters.CampusLng is { } lng
        ? HomeFilterOptions.Campuses.FirstOrDefault(campus => campus.Lat == lat && campus.Lng == lng)?.Name ?? "Tìm phòng gần trường"
        : "Bạn muốn ở gần trường nào?";

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);

    public bool HasNoSuggestions => CampusSuggestions.Count == 0;

    public bool HasListings => _feed.HasListings;

    public bool ShowLoadingState => _feed.ShowLoadingState;

    public bool ShowEmptyState => _feed.ShowEmptyState;

    public bool CanApplyFilters => !IsBusy;

    public bool HasActiveFilters => ActiveFilterChips.Count > 0;

    public bool IsDistanceEnabled => _filterDraft.Campus is not null;

    public bool HasFilterError => !string.IsNullOrEmpty(FilterError);

    public bool HasError => _feed.HasError;

    public int ComparisonCount => _comparison.ComparisonCount;

    public bool HasComparison => _comparison.HasComparison;

    public bool ShowComparisonBar => HasComparison && !IsSearchOpen;

    public string ComparisonBarText => $"So sánh ({ComparisonCount})";

    public bool HasCompareHint => _comparison.HasCompareHint;

    public bool CanLoadMore => _feed.CanLoadMore;

    partial void OnIsSearchOpenChanged(bool value) => OnPropertyChanged(nameof(ShowComparisonBar));

    partial void OnFilterErrorChanged(string value) => OnPropertyChanged(nameof(HasFilterError));

    private void OnFeedPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(HomeListingFeed.IsBusy):
                OnPropertyChanged(nameof(IsBusy));
                OnPropertyChanged(nameof(ShowLoadingState));
                OnPropertyChanged(nameof(ShowEmptyState));
                OnPropertyChanged(nameof(CanApplyFilters));
                ApplyFiltersCommand.NotifyCanExecuteChanged();
                ClearFiltersCommand.NotifyCanExecuteChanged();
                foreach (var chip in ActiveFilterChips)
                    (chip.RemoveCommand as IAsyncRelayCommand)?.NotifyCanExecuteChanged();
                break;
            case nameof(HomeListingFeed.IsLoadingMore):
            case nameof(HomeListingFeed.HasMore):
                OnPropertyChanged(nameof(IsLoadingMore));
                OnPropertyChanged(nameof(HasMore));
                OnPropertyChanged(nameof(CanLoadMore));
                break;
            case nameof(HomeListingFeed.HasError):
                OnPropertyChanged(nameof(ErrorMessage));
                OnPropertyChanged(nameof(HasError));
                OnPropertyChanged(nameof(ShowEmptyState));
                OnPropertyChanged(nameof(CanLoadMore));
                break;
            case nameof(HomeListingFeed.HasListings):
            case nameof(HomeListingFeed.ShowEmptyState):
            case nameof(HomeListingFeed.ShowLoadingState):
            case nameof(HomeListingFeed.CanLoadMore):
                OnPropertyChanged(e.PropertyName);
                break;
            default:
                OnPropertyChanged(e.PropertyName);
                break;
        }
    }

    private void OnComparisonPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(HomeComparisonState.ComparisonCount):
            case nameof(HomeComparisonState.HasComparison):
                OnPropertyChanged(nameof(ComparisonCount));
                OnPropertyChanged(nameof(HasComparison));
                OnPropertyChanged(nameof(ShowComparisonBar));
                OnPropertyChanged(nameof(ComparisonBarText));
                break;
            case nameof(HomeComparisonState.HasCompareHint):
                OnPropertyChanged(nameof(CompareHint));
                OnPropertyChanged(nameof(HasCompareHint));
                break;
            default:
                OnPropertyChanged(e.PropertyName);
                break;
        }
    }

    private void OnAuthPropertyChanged(object? sender, PropertyChangedEventArgs e)
        => OnPropertyChanged(e.PropertyName);

    partial void OnSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchQuery));
        UpdateCampusSuggestions();
    }

    partial void OnPriceMinTextChanged(string value) => UpdatePriceChipSelection();

    partial void OnPriceMaxTextChanged(string value) => UpdatePriceChipSelection();

    [RelayCommand]
    private void OpenSearch()
    {
        SearchQuery = string.Empty;
        IsSearchOpen = true;
    }

    [RelayCommand]
    private void CloseSearch() => IsSearchOpen = false;

    [RelayCommand]
    private void ClearSearchQuery() => SearchQuery = string.Empty;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SelectSearchCampusAsync(CampusOption? campus, CancellationToken cancellationToken)
    {
        if (campus is null || IsBusy)
            return;

        SyncDraftWithAppliedFilters();
        SelectCampusChip(campus);
        IsSearchOpen = false;
        await ApplyFiltersAsync(cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SubmitSearchAsync(CancellationToken cancellationToken)
    {
        // Submit only an unambiguous known campus; no fabricated backend suggestions.
        if (CampusSuggestions.Count == 1)
            await SelectSearchCampusAsync(CampusSuggestions[0], cancellationToken);
    }

    private void UpdateCampusSuggestions()
    {
        var query = SearchQuery.Trim();
        CampusSuggestions.Clear();
        foreach (var campus in HomeFilterOptions.Campuses)
        {
            if (query.Length == 0 || Vietnamese.CompareInfo.IndexOf(campus.Name, query,
                    CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
                CampusSuggestions.Add(campus);
        }
        OnPropertyChanged(nameof(HasNoSuggestions));
    }

    private void SelectPriceChip(FilterChip chip)
    {
        if (chip.Value is not ValueTuple<string, string> range)
            return;
        PriceMinText = range.Item1;
        PriceMaxText = range.Item2;
    }

    private void UpdatePriceChipSelection()
    {
        foreach (var chip in PriceChips)
            chip.IsSelected = chip.Value is ValueTuple<string, string> range
                && PriceMinText == range.Item1 && PriceMaxText == range.Item2;
    }

    [RelayCommand]
    private void ResetDraft()
    {
        ResetFilterDraft();
        FilterError = string.Empty;
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;

        await LoadFirstPageAsync(cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        // SfPullToRefresh raises its own spinning state on pull without touching
        // the bound property, so toggle it here to always emit a change that ends it.
        IsRefreshing = true;
        try
        {
            if (IsBusy)
                return;

            await LoadFirstPageAsync(cancellationToken);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RetryAsync(CancellationToken cancellationToken)
    {
        if (IsBusy || IsLoadingMore)
            return;

        await LoadFirstPageAsync(cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task LoadMoreAsync(CancellationToken cancellationToken)
    {
        if (IsBusy || IsLoadingMore || !CanLoadMore)
            return;

        await _feed.LoadMoreAsync(_appliedFilters, cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenListingAsync(HomeListingItem? listing)
    {
        if (listing is null)
            return;

        try
        {
            await _navigationService.GoToRoomDetailAsync(listing.Id);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenSelectedListingAsync()
    {
        if (SelectedListing is not { } listing)
            return;

        try
        {
            await _navigationService.GoToRoomDetailAsync(listing.Id);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
        finally
        {
            // Clearing the selection lets the same room be tapped again.
            SelectedListing = null;
        }
    }

    [RelayCommand]
    private void ToggleCompare(HomeListingItem? listing)
    {
        if (listing is null)
        {
            return;
        }

        _comparison.Toggle(listing);
    }

    [RelayCommand]
    private async Task OpenComparisonAsync()
    {
        try
        {
            await _navigationService.GoToComparisonAsync();
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenAuthAsync()
    {
        try
        {
            if (!_authSession.IsSignedIn)
            {
                await _navigationService.GoToLoginAsync();
                return;
            }

            await _navigationService.GoToProfileAsync();
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    public void AttachAuthSession() => _authSession.Attach();

    public void DetachAuthSession() => _authSession.Detach();

    public void SyncAuthState() => _authSession.Sync();

    public void RefreshComparisonState() => _comparison.Refresh(Listings);

    [RelayCommand]
    private void ToggleFilterPanel()
    {
        IsFilterPanelOpen = !IsFilterPanelOpen;
        FilterError = string.Empty;

        if (IsFilterPanelOpen)
        {
            SyncDraftWithAppliedFilters();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(CanApplyFilters))]
    private async Task ApplyFiltersAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;
        if (!TryBuildFilters(out var filters, out var error))
        {
            FilterError = error;
            return;
        }

        FilterError = string.Empty;
        IsFilterPanelOpen = false;

        if (filters == _appliedFilters)
            return;

        _appliedFilters = filters;
        RebuildActiveFilterChips();
        await LoadFirstPageAsync(cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(CanApplyFilters))]
    private async Task ClearFiltersAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;
        ResetFilterDraft();
        FilterError = string.Empty;
        IsFilterPanelOpen = false;

        if (_appliedFilters is null && ActiveFilterChips.Count == 0)
            return;

        _appliedFilters = null;
        RebuildActiveFilterChips();
        await LoadFirstPageAsync(cancellationToken);
    }

    private async Task LoadFirstPageAsync(CancellationToken cancellationToken)
    {
        _hasLoaded = true;
        await _feed.LoadFirstPageAsync(_appliedFilters, cancellationToken);
    }

    private bool TryBuildFilters(out ActiveListingFiltersDto? filters, out string error)
        => _filterDraft.TryBuild(
            PriceMinText,
            PriceMaxText,
            AreaMinText,
            AreaMaxText,
            out filters,
            out error);

    private void SyncDraftWithAppliedFilters()
    {
        if (_appliedFilters is not { } filters)
        {
            ResetFilterDraft();
            return;
        }

        PriceMinText = filters.MinPrice is { } minPrice
            ? HomeFilterDraft.FormatMillions(minPrice)
            : string.Empty;
        PriceMaxText = filters.MaxPrice is { } maxPrice
            ? HomeFilterDraft.FormatMillions(maxPrice)
            : string.Empty;
        AreaMinText = filters.MinAreaM2 is { } minArea
            ? HomeFilterDraft.FormatNumber(minArea)
            : string.Empty;
        AreaMaxText = filters.MaxAreaM2 is { } maxArea
            ? HomeFilterDraft.FormatNumber(maxArea)
            : string.Empty;

        _filterDraft.SyncFrom(filters);
        ApplyDraftSelectionsToChips();
    }

    private void ResetFilterDraft()
    {
        PriceMinText = string.Empty;
        PriceMaxText = string.Empty;
        AreaMinText = string.Empty;
        AreaMaxText = string.Empty;
        _filterDraft.Reset();
        ApplyDraftSelectionsToChips();
    }

    private void ApplyDraftSelectionsToChips()
    {
        SelectRoomTypeChip(_filterDraft.RoomType);
        SelectCampusChip(_filterDraft.Campus);
        SelectDistanceChip(_filterDraft.DistanceKm);
    }

    private void RebuildActiveFilterChips()
    {
        ActiveFilterChips.Clear();

        if (_appliedFilters is { } filters)
        {
            if (HomeFilterDraft.DescribePrice(filters.MinPrice, filters.MaxPrice) is { } price)
                ActiveFilterChips.Add(CreateSummaryChip(price, "price"));

            if (HomeFilterDraft.DescribeArea(filters.MinAreaM2, filters.MaxAreaM2) is { } area)
                ActiveFilterChips.Add(CreateSummaryChip(area, "area"));

            if (filters.RoomType is { } roomType)
            {
                var label = HomeFilterOptions.RoomTypes
                    .Where(option => option.Value == roomType)
                    .Select(option => option.Label)
                    .FirstOrDefault() ?? RoomTypeWire.ToWireValue(roomType);
                ActiveFilterChips.Add(CreateSummaryChip(label, "type"));
            }

            if (filters.CampusLat is { } lat
                && filters.CampusLng is { } lng
                && filters.MaxDistanceKm is { } maxDistanceKm)
            {
                var campus = HomeFilterOptions.Campuses
                    .FirstOrDefault(option => option.Lat == lat && option.Lng == lng);
                var name = campus?.Name ?? "Trường";
                ActiveFilterChips.Add(CreateSummaryChip($"{name} · {HomeFilterDraft.FormatNumber(maxDistanceKm)} km", "campus"));
            }
        }

        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(ActiveFilterCount));
        OnPropertyChanged(nameof(FilterButtonText));
        OnPropertyChanged(nameof(SearchDisplayText));
    }

    private FilterSummaryChip CreateSummaryChip(string label, string group)
        => new(label)
        {
            RemoveCommand = new AsyncRelayCommand(() => RemoveFilterGroupAsync(group), () => !IsBusy)
        };

    private async Task RemoveFilterGroupAsync(string group)
    {
        if (_appliedFilters is not { } filters || IsBusy)
            return;

        _appliedFilters = group switch
        {
            "price" => filters with { MinPrice = null, MaxPrice = null },
            "area" => filters with { MinAreaM2 = null, MaxAreaM2 = null },
            "type" => filters with { RoomType = null },
            "campus" => filters with { CampusLat = null, CampusLng = null, MaxDistanceKm = null },
            _ => filters
        };
        if (_appliedFilters == new ActiveListingFiltersDto(null, null, null, null, null, null, null, null, null))
            _appliedFilters = null;
        SyncDraftWithAppliedFilters();
        RebuildActiveFilterChips();
        await LoadFirstPageAsync(CancellationToken.None);
    }

    private void SelectRoomTypeChip(RoomType? roomType)
    {
        _filterDraft.SelectRoomType(roomType);
        foreach (var chip in RoomTypeChips)
            chip.IsSelected = Equals(chip.Value, roomType);
    }

    private void SelectCampusChip(CampusOption? campus)
    {
        _filterDraft.SelectCampus(campus);
        foreach (var chip in CampusChips)
            chip.IsSelected = Equals(chip.Value, campus);

        OnPropertyChanged(nameof(IsDistanceEnabled));
    }

    private void SelectDistanceChip(int kilometres)
    {
        _filterDraft.SelectDistance(kilometres);
        foreach (var chip in DistanceChips)
            chip.IsSelected = Equals(chip.Value, kilometres);
    }

}
