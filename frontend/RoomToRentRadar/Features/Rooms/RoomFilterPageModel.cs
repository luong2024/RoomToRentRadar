using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Features.Rooms
{
    /// <summary>
    /// US05 / T05.2: search screen with filters, active-filter chips and a result counter (route "room-filter").
    /// Results come from GET /api/rooms/search (T05.1) through IRoomListingRepository.SearchAsync.
    /// AC1: price range (million VND), area range (m²), room type and maximum distance to ICTU (+ keyword).
    /// AC2: every change re-runs the search after <see cref="DebounceDelay"/>; older requests are ignored, so the
    ///      list follows the latest filters well within 1.5 s (the API answers in a few ms).
    /// AC3: <see cref="ResultCountText"/> and <see cref="ActiveFilters"/> sit in a bar that never scrolls away.
    /// AC4: <see cref="ClearFiltersCommand"/> resets every filter and shows the full Available + Verified list.
    /// </summary>
    public partial class RoomFilterPageModel : ObservableObject
    {
        public static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(400);

        public const string AllRoomTypes = "Tất cả";
        public const double MaxDistanceSliderKm = 5.0;

        private const decimal OneMillion = 1_000_000m;
        private const string LoadErrorMessage = "Không tải được kết quả. Hãy kiểm tra kết nối mạng rồi thử lại.";

        private readonly IRoomListingRepository _rooms;
        private readonly ILogger<RoomFilterPageModel> _logger;

        private CancellationTokenSource? _debounce;
        private int _searchVersion;
        private bool _suppressAutoSearch;
        private bool _loadedOnce;

        public RoomFilterPageModel(IRoomListingRepository rooms, ILogger<RoomFilterPageModel> logger)
        {
            _rooms = rooms;
            _logger = logger;
            SelectedSort = SortOptions[0];
            PropertyChanged += OnFilterChanged;
        }

        // ------------------------------------------------------------------ filter inputs (AC1)

        /// <summary>Room types of the seed data; "Tất cả" means no room-type filter.</summary>
        public IReadOnlyList<string> RoomTypes { get; } = [AllRoomTypes, "Phòng khép kín", "Chung cư mini", "Ở ghép"];

        public IReadOnlyList<SortOption> SortOptions { get; } =
        [
            new("DistanceAsc", "Gần ICTU nhất"),
            new("PriceAsc", "Giá thấp nhất"),
            new("PriceDesc", "Giá cao nhất"),
        ];

        [ObservableProperty]
        public partial string Keyword { get; set; } = string.Empty;

        /// <summary>Price in million VND, e.g. "1.5" or "1,5" = 1,500,000 đ.</summary>
        [ObservableProperty]
        public partial string MinPriceText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string MaxPriceText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string MinAreaText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string MaxAreaText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string SelectedRoomType { get; set; } = AllRoomTypes;

        /// <summary>0 = no distance limit; otherwise the maximum distance in km (slider, 0.1 km steps).</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(MaxDistanceText))]
        public partial double MaxDistanceKm { get; set; }

        public string MaxDistanceText => MaxDistanceKm <= 0
            ? "Khoảng cách tới ICTU: không giới hạn"
            : string.Create(CultureInfo.CurrentCulture, $"Khoảng cách tới ICTU: tối đa {RoundKm(MaxDistanceKm):0.0} km");

        [ObservableProperty]
        public partial SortOption? SelectedSort { get; set; }

        [ObservableProperty]
        public partial bool AreFiltersExpanded { get; set; } = true;

        // ------------------------------------------------------------------ results (AC2, AC3)

        public ObservableCollection<RoomListing> Results { get; } = [];

        /// <summary>Chips of the filters currently applied; tapping one removes that filter (AC3).</summary>
        public ObservableCollection<ActiveFilterChip> ActiveFilters { get; } = [];

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
        public partial int ActiveFilterCount { get; set; }

        public bool HasActiveFilters => ActiveFilterCount > 0;

        [ObservableProperty]
        public partial string ResultCountText { get; set; } = "Đang tìm...";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
        public partial bool IsBusy { get; set; }

        /// <summary>Input problem found on the device (e.g. "Giá từ" is not a number); no request is sent.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasValidationError))]
        public partial string ValidationMessage { get; set; } = string.Empty;

        public bool HasValidationError => !string.IsNullOrEmpty(ValidationMessage);

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError), nameof(ShowEmptyState))]
        public partial string ErrorMessage { get; set; } = string.Empty;

        public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
        public partial bool HasSearched { get; set; }

        /// <summary>The API answered and nothing matches (not shown while loading or on errors).</summary>
        public bool ShowEmptyState => HasSearched && !IsBusy && !HasError && Results.Count == 0;

        // ------------------------------------------------------------------ commands

        /// <summary>Called by the page when it appears: first search with the current (empty) filters.</summary>
        [RelayCommand]
        public Task LoadAsync()
        {
            if (_loadedOnce)
            {
                return Task.CompletedTask;
            }

            _loadedOnce = true;
            return SearchNowAsync();
        }

        /// <summary>Retry after an error, or search at once without waiting for the debounce.</summary>
        [RelayCommand]
        public Task SearchNowAsync()
        {
            CancelPendingSearch();
            return RunSearchAsync();
        }

        /// <summary>AC4: removes every filter (sort is kept) and shows the full list again.</summary>
        [RelayCommand]
        public Task ClearFiltersAsync()
        {
            _suppressAutoSearch = true;
            try
            {
                Keyword = string.Empty;
                MinPriceText = string.Empty;
                MaxPriceText = string.Empty;
                MinAreaText = string.Empty;
                MaxAreaText = string.Empty;
                SelectedRoomType = AllRoomTypes;
                MaxDistanceKm = 0;
            }
            finally
            {
                _suppressAutoSearch = false;
            }

            return SearchNowAsync();
        }

        /// <summary>AC3: tapping a chip removes only that filter.</summary>
        [RelayCommand]
        public void RemoveFilter(ActiveFilterChip? chip)
        {
            switch (chip?.Kind)
            {
                case FilterKind.Keyword:
                    Keyword = string.Empty;
                    break;
                case FilterKind.Price:
                    _suppressAutoSearch = true;
                    MinPriceText = string.Empty;
                    _suppressAutoSearch = false;
                    MaxPriceText = string.Empty;
                    break;
                case FilterKind.Area:
                    _suppressAutoSearch = true;
                    MinAreaText = string.Empty;
                    _suppressAutoSearch = false;
                    MaxAreaText = string.Empty;
                    break;
                case FilterKind.RoomType:
                    SelectedRoomType = AllRoomTypes;
                    break;
                case FilterKind.Distance:
                    MaxDistanceKm = 0;
                    break;
            }
        }

        [RelayCommand]
        public void ToggleFilters() => AreFiltersExpanded = !AreFiltersExpanded;

        [RelayCommand]
        public async Task OpenRoomAsync(RoomListing? room)
        {
            if (room is null)
            {
                return;
            }

            try
            {
                await Shell.Current.GoToAsync(string.Create(CultureInfo.InvariantCulture,
                    $"{Constants.Routes.RoomDetail}?roomId={room.Id}"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not open room {RoomId} from search.", room.Id);
            }
        }

        // ------------------------------------------------------------------ search pipeline

        private static readonly HashSet<string> FilterProperties =
        [
            nameof(Keyword), nameof(MinPriceText), nameof(MaxPriceText), nameof(MinAreaText), nameof(MaxAreaText),
            nameof(SelectedRoomType), nameof(MaxDistanceKm), nameof(SelectedSort),
        ];

        private void OnFilterChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_suppressAutoSearch || !_loadedOnce || e.PropertyName is null || !FilterProperties.Contains(e.PropertyName))
            {
                return;
            }

            // AC2: wait until the user stops typing/dragging, then search once.
            CancelPendingSearch();
            var debounce = _debounce = new CancellationTokenSource();
            _ = DebouncedSearchAsync(debounce.Token);
        }

        private async Task DebouncedSearchAsync(CancellationToken token)
        {
            try
            {
                await Task.Delay(DebounceDelay, token);
                await RunSearchAsync();
            }
            catch (TaskCanceledException)
            {
                // A newer change arrived; that one will search.
            }
        }

        private void CancelPendingSearch()
        {
            _debounce?.Cancel();
            _debounce?.Dispose();
            _debounce = null;
        }

        private async Task RunSearchAsync()
        {
            if (!TryBuildCriteria(out var criteria, out var problem))
            {
                ValidationMessage = problem;
                return;
            }

            ValidationMessage = string.Empty;
            UpdateActiveFilters(criteria);

            int version = Interlocked.Increment(ref _searchVersion);
            var stopwatch = Stopwatch.StartNew();
            try
            {
                IsBusy = true;
                ErrorMessage = string.Empty;

                var rooms = await _rooms.SearchAsync(criteria);
                if (version != _searchVersion)
                {
                    return; // a newer search started meanwhile; its result wins
                }

                Results.Clear();
                foreach (var room in rooms)
                {
                    Results.Add(room);
                }

                ResultCountText = rooms.Count == 0 ? "Không có phòng phù hợp" : $"{rooms.Count} phòng phù hợp";
                HasSearched = true;
                _logger.LogDebug("Search with {Filters} filter(s) returned {Count} rooms in {Ms} ms.",
                    criteria.ActiveFilterCount, rooms.Count, stopwatch.ElapsedMilliseconds);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                if (version != _searchVersion)
                {
                    return;
                }

                _logger.LogWarning(ex, "Search failed.");
                ErrorMessage = ex is HttpRequestException { StatusCode: not null } http && !string.IsNullOrWhiteSpace(http.Message)
                    ? http.Message
                    : LoadErrorMessage;
                ResultCountText = "Chưa có kết quả";
            }
            finally
            {
                if (version == _searchVersion)
                {
                    IsBusy = false;
                    OnPropertyChanged(nameof(ShowEmptyState));
                }
            }
        }

        /// <summary>Reads the inputs; returns false with a Vietnamese message when one cannot be used.</summary>
        internal bool TryBuildCriteria(out RoomFilterCriteria criteria, out string problem)
        {
            criteria = new RoomFilterCriteria
            {
                Keyword = string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim(),
                RoomType = SelectedRoomType is null or AllRoomTypes ? null : SelectedRoomType,
                MaxDistanceKm = MaxDistanceKm > 0 ? RoundKm(MaxDistanceKm) : null,
                SortBy = SelectedSort?.Key ?? SortOptions[0].Key,
            };
            problem = string.Empty;

            if (!TryParseNumber(MinPriceText, out var minPrice) || !TryParseNumber(MaxPriceText, out var maxPrice))
            {
                problem = "Giá phải là số (triệu đồng), ví dụ 1.5";
                return false;
            }

            if (!TryParseNumber(MinAreaText, out var minArea) || !TryParseNumber(MaxAreaText, out var maxArea))
            {
                problem = "Diện tích phải là số (m²), ví dụ 20";
                return false;
            }

            if (minPrice > maxPrice)
            {
                problem = "Giá tối thiểu không được lớn hơn giá tối đa.";
                return false;
            }

            if (minArea > maxArea)
            {
                problem = "Diện tích tối thiểu không được lớn hơn diện tích tối đa.";
                return false;
            }

            criteria.MinPrice = minPrice * OneMillion;
            criteria.MaxPrice = maxPrice * OneMillion;
            criteria.MinArea = (double?)minArea;
            criteria.MaxArea = (double?)maxArea;
            return true;
        }

        /// <summary>Empty → null (no filter). Accepts "1.5" and "1,5"; negative numbers are rejected.</summary>
        private static bool TryParseNumber(string? text, out decimal? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            var normalized = text.Trim().Replace(',', '.');
            if (decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            {
                value = number;
                return true;
            }

            return false;
        }

        private static double RoundKm(double km) => Math.Round(km, 1, MidpointRounding.AwayFromZero);

        private void UpdateActiveFilters(RoomFilterCriteria criteria)
        {
            ActiveFilters.Clear();
            if (criteria.Keyword is { } keyword)
            {
                ActiveFilters.Add(new(FilterKind.Keyword, $"“{keyword}”"));
            }

            if (criteria.MinPrice.HasValue || criteria.MaxPrice.HasValue)
            {
                ActiveFilters.Add(new(FilterKind.Price, "Giá " + Range(criteria.MinPrice / OneMillion, criteria.MaxPrice / OneMillion, "tr")));
            }

            if (criteria.MinArea.HasValue || criteria.MaxArea.HasValue)
            {
                ActiveFilters.Add(new(FilterKind.Area, "Diện tích " + Range((decimal?)criteria.MinArea, (decimal?)criteria.MaxArea, "m²")));
            }

            if (criteria.RoomType is { } roomType)
            {
                ActiveFilters.Add(new(FilterKind.RoomType, roomType));
            }

            if (criteria.MaxDistanceKm is { } km)
            {
                ActiveFilters.Add(new(FilterKind.Distance, string.Create(CultureInfo.CurrentCulture, $"≤ {km:0.0} km")));
            }

            ActiveFilterCount = criteria.ActiveFilterCount;
        }

        private static string Range(decimal? min, decimal? max, string unit)
        {
            static string N(decimal value) => value.ToString("0.##", CultureInfo.CurrentCulture);
            return (min, max) switch
            {
                ({ } a, { } b) => $"{N(a)}–{N(b)} {unit}",
                ({ } a, null) => $"từ {N(a)} {unit}",
                (null, { } b) => $"đến {N(b)} {unit}",
                _ => string.Empty,
            };
        }
    }

    public enum FilterKind
    {
        Keyword,
        Price,
        Area,
        RoomType,
        Distance,
    }

    /// <summary>One applied filter shown as a removable chip.</summary>
    public sealed record ActiveFilterChip(FilterKind Kind, string Label);

    /// <summary>Sort choice for the picker; <see cref="Key"/> is the API value.</summary>
    public sealed record SortOption(string Key, string Label)
    {
        public override string ToString() => Label;
    }
}
