using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Pages;

namespace RoomToRentRadar.PageModels
{
    public class RoomReviewItem
    {
        public string ReviewerName { get; set; } = string.Empty;
        public string StayDuration { get; set; } = string.Empty;
        public double Rating { get; set; } = 5.0;
        public string Comment { get; set; } = string.Empty;
    }

    public partial class RoomFilterPageModel : ObservableObject
    {
        private readonly IReadOnlyList<FilterableRoomItem> _sourceRooms;
        private readonly Action<IReadOnlyList<FilterableRoomItem>>? _onResultsChanged;

        public ObservableCollection<ActiveFilterTag> ActiveTags { get; } = new();

        [ObservableProperty]
        private string searchQuery = string.Empty;

        [ObservableProperty]
        private double maxPriceVnd = 6_000_000;

        [ObservableProperty]
        private double minAreaSqm = 0;

        [ObservableProperty]
        private double maxDistanceIctuKm = 10.0;

        [ObservableProperty]
        private string selectedRoomType = "Tất cả";

        [ObservableProperty]
        private string ictuApprovalFilter = "ALL";

        [ObservableProperty]
        private string vacancyFilter = "ALL";

        [ObservableProperty]
        private int matchingCount;

        [ObservableProperty]
        private bool isFilterSheetOpen;

        private readonly HashSet<string> _selectedAmenities = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyCollection<string> SelectedAmenities => _selectedAmenities;

        public bool HasActiveFilters => ActiveTags.Count > 0;
        private decimal? _selectedMaxPrice;
        public decimal? SelectedMaxPrice
        {
            get => _selectedMaxPrice ?? (decimal)MaxPriceVnd;
            set
            {
                _selectedMaxPrice = value;
                if (value.HasValue)
                {
                    double nextDouble = (double)value.Value;
                    if (Math.Abs(MaxPriceVnd - nextDouble) > 0.01)
                    {
                        MaxPriceVnd = nextDouble;
                    }
                }
                OnPropertyChanged(nameof(SelectedMaxPrice));
                RecalculateMatches();
            }
        }

        private double? _selectedMaxDistanceKm;
        public double? SelectedMaxDistanceKm
        {
            get => _selectedMaxDistanceKm;
            set
            {
                _selectedMaxDistanceKm = value;
                if (value.HasValue && Math.Abs(MaxDistanceIctuKm - value.Value) > 0.001)
                {
                    MaxDistanceIctuKm = value.Value;
                }
                OnPropertyChanged(nameof(SelectedMaxDistanceKm));
                RecalculateMatches();
            }
        }

        private double? _selectedMinRating;
        public double? SelectedMinRating
        {
            get => _selectedMinRating;
            set
            {
                _selectedMinRating = value;
                OnPropertyChanged(nameof(SelectedMinRating));
                RecalculateMatches();
            }
        }

        public bool VerifiedOnly
        {
            get => string.Equals(IctuApprovalFilter, "APPROVED", StringComparison.OrdinalIgnoreCase);
            set
            {
                string next = value ? "APPROVED" : (UnverifiedOnly ? "PENDING" : "ALL");
                if (!string.Equals(IctuApprovalFilter, next, StringComparison.OrdinalIgnoreCase))
                {
                    IctuApprovalFilter = next;
                    OnPropertyChanged(nameof(VerifiedOnly));
                    OnPropertyChanged(nameof(UnverifiedOnly));
                }
            }
        }

        public bool UnverifiedOnly
        {
            get => string.Equals(IctuApprovalFilter, "PENDING", StringComparison.OrdinalIgnoreCase);
            set
            {
                string next = value ? "PENDING" : (VerifiedOnly ? "APPROVED" : "ALL");
                if (!string.Equals(IctuApprovalFilter, next, StringComparison.OrdinalIgnoreCase))
                {
                    IctuApprovalFilter = next;
                    OnPropertyChanged(nameof(UnverifiedOnly));
                    OnPropertyChanged(nameof(VerifiedOnly));
                }
            }
        }

        public IRelayCommand ResetFiltersCommand => ResetAllFiltersCommand;

        public string MaxPriceFormatted =>
            $"{MaxPriceVnd.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))}đ/tháng";

        public string MinAreaFormatted => $"{MinAreaSqm:0} m²";

        public string MaxDistanceFormatted => $"{MaxDistanceIctuKm:0.0} km";

        public RoomFilterPageModel()
            : this(Array.Empty<FilterableRoomItem>(), null)
        {
        }

        public RoomFilterPageModel(
            IEnumerable<FilterableRoomItem> sourceRooms,
            Action<IReadOnlyList<FilterableRoomItem>>? onResultsChanged = null)
        {
            _sourceRooms = sourceRooms?.ToList() ?? new List<FilterableRoomItem>();
            _onResultsChanged = onResultsChanged;
            MatchingCount = _sourceRooms.Count;
            RebuildActiveTags();
        }

        partial void OnSearchQueryChanged(string value) => RecalculateMatches();
        partial void OnMaxPriceVndChanged(double value)
        {
            OnPropertyChanged(nameof(MaxPriceFormatted));
            RecalculateMatches();
        }
        partial void OnMinAreaSqmChanged(double value)
        {
            OnPropertyChanged(nameof(MinAreaFormatted));
            RecalculateMatches();
        }
        partial void OnMaxDistanceIctuKmChanged(double value)
        {
            OnPropertyChanged(nameof(MaxDistanceFormatted));
            RecalculateMatches();
        }
        partial void OnSelectedRoomTypeChanged(string value) => RecalculateMatches();
        partial void OnIctuApprovalFilterChanged(string value) => RecalculateMatches();
        partial void OnVacancyFilterChanged(string value) => RecalculateMatches();

        public RoomFilterCriteria BuildCriteria()
        {
            return new RoomFilterCriteria
            {
                SearchQuery = SearchQuery?.Trim() ?? string.Empty,
                MaxPriceVnd = MaxPriceVnd,
                MinAreaSqm = MinAreaSqm,
                MaxDistanceIctuKm = MaxDistanceIctuKm,
                RoomType = SelectedRoomType,
                IctuApprovalFilter = IctuApprovalFilter,
                VacancyFilter = VacancyFilter,
                Amenities = new HashSet<string>(_selectedAmenities, StringComparer.OrdinalIgnoreCase)
            };
        }

        public bool ToggleAmenity(string amenity)
        {
            if (string.IsNullOrWhiteSpace(amenity)) return false;
            bool added;
            if (_selectedAmenities.Contains(amenity))
            {
                _selectedAmenities.Remove(amenity);
                added = false;
            }
            else
            {
                _selectedAmenities.Add(amenity);
                added = true;
            }
            RecalculateMatches();
            return added;
        }

        [RelayCommand]
        public void RemoveTag(ActiveFilterTag? tag)
        {
            if (tag == null) return;
            ClearSingleCriterion(tag.Key, tag.Payload);
        }

        public void ClearSingleCriterion(string criterionKey, string? payload = null)
        {
            switch (criterionKey)
            {
                case "SEARCH":
                    SearchQuery = string.Empty;
                    break;
                case "PRICE":
                    MaxPriceVnd = 8_000_000;
                    break;
                case "AREA":
                    MinAreaSqm = 0;
                    break;
                case "DISTANCE":
                    MaxDistanceIctuKm = 10.0;
                    break;
                case "ROOM_TYPE":
                    SelectedRoomType = "Tất cả";
                    break;
                case "ICTU":
                    IctuApprovalFilter = "ALL";
                    break;
                case "VACANCY":
                    VacancyFilter = "ALL";
                    break;
                case "AMENITY" when !string.IsNullOrWhiteSpace(payload):
                    _selectedAmenities.Remove(payload);
                    RecalculateMatches();
                    break;
            }
            ApplyFilters();
        }

        [RelayCommand]
        public void OpenFilterSheet()
        {
            RecalculateMatches();
            IsFilterSheetOpen = true;
        }

        [RelayCommand]
        public void CloseFilterSheet()
        {
            IsFilterSheetOpen = false;
        }

        [RelayCommand]
        public void ApplyFilters()
        {
            var matches = QueryRooms(BuildCriteria()).ToList();
            MatchingCount = matches.Count;
            IsFilterSheetOpen = false;
            RebuildActiveTags();
            _onResultsChanged?.Invoke(matches);
        }

        [RelayCommand]
        public void ResetAllFilters()
        {
            SearchQuery = string.Empty;
            MaxPriceVnd = 6_000_000;
            MinAreaSqm = 0;
            MaxDistanceIctuKm = 10.0;
            SelectedRoomType = "Tất cả";
            IctuApprovalFilter = "ALL";
            VacancyFilter = "ALL";
            _selectedAmenities.Clear();
            ApplyFilters();
        }

        public void RebuildActiveTags()
        {
            var vi = CultureInfo.GetCultureInfo("vi-VN");
            ActiveTags.Clear();

            if (!string.IsNullOrWhiteSpace(SearchQuery))
                ActiveTags.Add(new ActiveFilterTag("SEARCH", $"Từ khóa: {SearchQuery.Trim()}"));

            if (IctuApprovalFilter == "APPROVED")
                ActiveTags.Add(new ActiveFilterTag("ICTU", "Đã duyệt ICTU"));
            else if (IctuApprovalFilter == "PENDING")
                ActiveTags.Add(new ActiveFilterTag("ICTU", "Chưa duyệt ICTU"));

            if (VacancyFilter == "AVAILABLE")
                ActiveTags.Add(new ActiveFilterTag("VACANCY", "Còn phòng"));
            else if (VacancyFilter == "FULL")
                ActiveTags.Add(new ActiveFilterTag("VACANCY", "Hết phòng"));

            if (MaxPriceVnd < 8_000_000)
                ActiveTags.Add(new ActiveFilterTag("PRICE", $"Giá <= {MaxPriceVnd.ToString("N0", vi)}đ"));

            if (MinAreaSqm > 0)
                ActiveTags.Add(new ActiveFilterTag("AREA", $"Diện tích >= {MinAreaSqm:0}m²"));

            if (MaxDistanceIctuKm < 10.0)
                ActiveTags.Add(new ActiveFilterTag("DISTANCE", $"Cách ICTU <= {MaxDistanceIctuKm:0.0}km"));

            if (!string.Equals(SelectedRoomType, "Tất cả", StringComparison.OrdinalIgnoreCase))
                ActiveTags.Add(new ActiveFilterTag("ROOM_TYPE", $"Loại: {SelectedRoomType}"));

            foreach (var amenity in _selectedAmenities)
                ActiveTags.Add(new ActiveFilterTag("AMENITY", $"Tiện ích: {amenity}", amenity));

            OnPropertyChanged(nameof(HasActiveFilters));
        }

        public void RecalculateMatches()
        {
            MatchingCount = QueryRooms(BuildCriteria()).Count();
        }

        public IEnumerable<FilterableRoomItem> QueryRooms(RoomFilterCriteria criteria)
        {
            IEnumerable<FilterableRoomItem> q = _sourceRooms;

            if (!string.IsNullOrWhiteSpace(criteria.SearchQuery))
            {
                string kw = criteria.SearchQuery;
                q = q.Where(r =>
                    r.Title.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    r.Area.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    r.AddressDetail.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    r.RoomType.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    r.Amenities.Any(a => a.Contains(kw, StringComparison.OrdinalIgnoreCase)));
            }

            if (criteria.IctuApprovalFilter == "APPROVED")
                q = q.Where(r => r.IsIctuApproved);
            else if (criteria.IctuApprovalFilter == "PENDING")
                q = q.Where(r => !r.IsIctuApproved);

            if (criteria.VacancyFilter == "AVAILABLE")
                q = q.Where(r => r.IsAvailable);
            else if (criteria.VacancyFilter == "FULL")
                q = q.Where(r => !r.IsAvailable);

            q = q.Where(r =>
                r.MonthlyPriceVnd <= criteria.MaxPriceVnd &&
                r.AreaSquareMeters >= criteria.MinAreaSqm &&
                r.DistanceToIctuKm <= criteria.MaxDistanceIctuKm);

            if (!string.Equals(criteria.RoomType, "Tất cả", StringComparison.OrdinalIgnoreCase))
            {
                q = q.Where(r => string.Equals(r.RoomType, criteria.RoomType, StringComparison.OrdinalIgnoreCase));
            }

            if (criteria.Amenities.Count > 0)
            {
                q = q.Where(r => criteria.Amenities.All(req => r.Amenities.Contains(req, StringComparer.OrdinalIgnoreCase)));
            }

            return q;
        }
    }
}