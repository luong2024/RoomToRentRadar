using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Services;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.ViewModels;

internal sealed partial class HomeListingFeed : ObservableObject
{
    private const int PageSize = 12;

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    private readonly IListingsApiClient _apiClient;
    private readonly IErrorHandler _errorHandler;
    private readonly IRoomComparisonStore _comparisonStore;
    private readonly HashSet<Guid> _listingIds = [];
    private CancellationTokenSource? _searchCancellation;
    private string? _nextCursor;
    private int _generation;

    public HomeListingFeed(
        IListingsApiClient apiClient,
        IErrorHandler errorHandler,
        IRoomComparisonStore comparisonStore)
    {
        _apiClient = apiClient;
        _errorHandler = errorHandler;
        _comparisonStore = comparisonStore;
        ResultsText = "Đang tải phòng trọ…";
        EmptyMessage = "Đang tải phòng trọ…";
        ErrorMessage = string.Empty;
    }

    public ObservableCollection<HomeListingItem> Listings { get; } = [];

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingMore { get; set; }

    [ObservableProperty]
    public partial bool HasMore { get; set; }

    [ObservableProperty]
    public partial string ResultsText { get; set; }

    [ObservableProperty]
    public partial string EmptyMessage { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; }

    [ObservableProperty]
    public partial int TotalCount { get; set; }

    [ObservableProperty]
    public partial bool IsTotalCountCapped { get; set; }

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasListings => Listings.Count > 0;

    public bool ShowLoadingState => IsBusy && Listings.Count == 0;

    public bool ShowEmptyState => !IsBusy && !HasError && Listings.Count == 0;

    public bool CanLoadMore => HasMore
        && _nextCursor is not null
        && !IsBusy
        && !IsLoadingMore
        && !HasError
        && Listings.Count > 0;

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowLoadingState));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(CanLoadMore));
    }

    partial void OnIsLoadingMoreChanged(bool value) => OnPropertyChanged(nameof(CanLoadMore));

    partial void OnHasMoreChanged(bool value) => OnPropertyChanged(nameof(CanLoadMore));

    partial void OnErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(CanLoadMore));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    public async Task LoadFirstPageAsync(
        ActiveListingFiltersDto? filters,
        CancellationToken cancellationToken)
    {
        var generation = ++_generation;
        _searchCancellation?.Cancel();
        _searchCancellation?.Dispose();
        var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _searchCancellation = requestCancellation;
        var requestToken = requestCancellation.Token;
        IsBusy = true;
        IsLoadingMore = false;
        _nextCursor = null;
        HasMore = false;
        TotalCount = 0;
        IsTotalCountCapped = false;
        Reset([]);
        ResultsText = "Đang cập nhật số phòng…";
        ErrorMessage = string.Empty;
        EmptyMessage = "Đang tải phòng trọ…";
        try
        {
            var page = await _apiClient.GetListingsAsync(
                PageSize,
                cursor: null,
                filters,
                requestToken);
            if (generation != _generation)
                return;

            Reset(page.Data);
            _nextCursor = page.Pagination.NextCursor;
            HasMore = page.Pagination.HasMore;
            TotalCount = page.TotalCount;
            IsTotalCountCapped = page.TotalCountCapped;
            UpdateResultsText(filters);
            EmptyMessage = HasActiveFilters(filters)
                ? "Không tìm thấy phòng phù hợp. Hãy thử nới lỏng bộ lọc."
                : "Hiện chưa có phòng nào được đăng.";
        }
        catch (OperationCanceledException) when (requestToken.IsCancellationRequested)
        {
            if (generation == _generation)
            {
                ResultsText = "Đã dừng tải phòng.";
                EmptyMessage = "Đã dừng tải phòng. Hãy tải lại để tiếp tục.";
            }
        }
        catch (Exception ex)
        {
            if (generation != _generation)
                return;

            Reset([]);
            _nextCursor = null;
            HasMore = false;
            TotalCount = 0;
            IsTotalCountCapped = false;
            ResultsText = "Chưa tải được phòng trọ.";
            EmptyMessage = "Chưa tải được phòng trọ.";
            ErrorMessage = "Không thể tải danh sách phòng. Vui lòng thử lại.";
            _errorHandler.HandleError(ex);
        }
        finally
        {
            if (generation == _generation)
            {
                _searchCancellation = null;
                IsBusy = false;
            }

            requestCancellation.Dispose();
        }
    }

    public async Task LoadMoreAsync(
        ActiveListingFiltersDto? filters,
        CancellationToken cancellationToken)
    {
        if (!CanLoadMore)
            return;

        var generation = _generation;
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, _searchCancellation?.Token ?? CancellationToken.None);
        var requestToken = linkedCancellation.Token;
        IsLoadingMore = true;
        try
        {
            var page = await _apiClient.GetListingsAsync(
                PageSize,
                _nextCursor,
                filters,
                requestToken);
            if (generation != _generation)
                return;

            Append(page.Data);
            _nextCursor = page.Pagination.NextCursor;
            HasMore = page.Pagination.HasMore;
            TotalCount = page.TotalCount;
            IsTotalCountCapped = page.TotalCountCapped;
            UpdateResultsText(filters);
        }
        catch (OperationCanceledException) when (requestToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (generation != _generation)
                return;

            ErrorMessage = "Không thể tải thêm phòng. Vui lòng thử lại.";
            _errorHandler.HandleError(ex);
        }
        finally
        {
            if (generation == _generation)
                IsLoadingMore = false;
        }
    }

    private void UpdateResultsText(ActiveListingFiltersDto? filters)
    {
        if (TotalCount == 0)
        {
            ResultsText = HasActiveFilters(filters) ? "0 phòng phù hợp." : "Chưa có phòng nào.";
            return;
        }

        ResultsText = IsTotalCountCapped
            ? $"{SearchLimits.TotalCountLimit.ToString("N0", Vietnamese)}+ phòng phù hợp"
            : $"{TotalCount.ToString("N0", Vietnamese)} phòng phù hợp";
    }

    private void Reset(IReadOnlyList<ListingSummaryDto> listings)
    {
        _listingIds.Clear();
        Listings.Clear();
        Append(listings);
    }

    private void Append(IEnumerable<ListingSummaryDto> listings)
    {
        foreach (var listing in listings)
        {
            if (_listingIds.Add(listing.Id))
            {
                var item = HomeListingItem.FromDto(listing);
                item.IsCompared = _comparisonStore.Contains(item.Id);
                Listings.Add(item);
            }
        }

        OnPropertyChanged(nameof(HasListings));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowLoadingState));
        OnPropertyChanged(nameof(CanLoadMore));
    }

    private static bool HasActiveFilters(ActiveListingFiltersDto? filters)
        => filters is not null
            && (filters.MinPrice is not null
                || filters.MaxPrice is not null
                || filters.MinAreaM2 is not null
                || filters.MaxAreaM2 is not null
                || filters.RoomType is not null
                || filters.CampusLat is not null
                || filters.CampusLng is not null
                || filters.MaxDistanceKm is not null);
}
