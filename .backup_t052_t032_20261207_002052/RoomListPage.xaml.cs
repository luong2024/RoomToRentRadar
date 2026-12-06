using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;

namespace RoomToRentRadar.Pages
{
    public class FilterableRoomItem
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Area { get; set; } = string.Empty;
        public string PriceText { get; set; } = string.Empty;
        public double MonthlyPriceVnd { get; set; }
        public double AreaSquareMeters { get; set; }
        public double DistanceToIctuKm { get; set; }
        public string RoomType { get; set; } = "Phòng trọ";
        public List<string> Amenities { get; set; } = new();
        public bool IsAvailable { get; set; } = true;
        public bool IsSaved { get; set; }
        public bool IsViewed { get; set; }
    }

    public partial class RoomListPage : ContentPage
    {
        private readonly ObservableCollection<FilterableRoomItem> _allRooms = new();

        private string _quickTabMode = "ALL";
        private string _bottomStatusFilter = "ALL";
        private string _searchQuery = string.Empty;

        // Tiêu chí bộ lọc nâng cao (T05.2)
        private double _maxPriceVnd = 6_000_000;
        private double _minAreaSqm = 0;
        private double _maxDistanceIctuKm = 10;
        private string _selectedRoomType = "Tất cả";
        private readonly HashSet<string> _selectedAmenities = new(StringComparer.OrdinalIgnoreCase);

        private readonly ScrollView _mainScrollView;
        private readonly VerticalStackLayout _roomsContainer;
        private readonly Entry _searchEntry;
        private readonly Label _summaryLabel;
        private readonly HorizontalStackLayout _activeFiltersRow;

        // Thành phần bảng lọc nâng cao trượt từ dưới lên (Filter Bottom Sheet)
        private readonly Grid _filterSheetBackdrop;
        private readonly Border _filterSheetCard;
        private readonly Slider _priceSlider;
        private readonly Label _priceValueLabel;
        private readonly Slider _areaSlider;
        private readonly Label _areaValueLabel;
        private readonly Slider _distanceSlider;
        private readonly Label _distanceValueLabel;
        private readonly Picker _roomTypePicker;
        private readonly FlexLayout _amenitiesWrap;
        private readonly Label _sheetMatchCountLabel;

        public RoomListPage()
        {
            InitializeComponent();
            Title = "Danh sách phòng trọ";

            _searchEntry = new Entry
            {
                Placeholder = "Tìm theo tên phòng, khu vực hoặc tiện ích...",
                ClearButtonVisibility = ClearButtonVisibility.WhileEditing
            };
            _searchEntry.TextChanged += OnSearchTextChanged;

            var openFilterSheetBtn = new Button
            {
                Text = "Bộ lọc nâng cao",
                BackgroundColor = Color.FromArgb("#4F46E5"),
                TextColor = Colors.White,
                CornerRadius = 10,
                Padding = new Thickness(12, 8)
            };
            openFilterSheetBtn.Clicked += OnOpenFilterClicked;

            var resetAllBtn = new Button
            {
                Text = "Đặt lại",
                BackgroundColor = Color.FromArgb("#F1F5F9"),
                TextColor = Color.FromArgb("#334155"),
                CornerRadius = 10,
                Padding = new Thickness(12, 8)
            };
            resetAllBtn.Clicked += OnBottomResetFilterClicked;

            var topBar = new HorizontalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    openFilterSheetBtn,
                    resetAllBtn
                }
            };

            _activeFiltersRow = new HorizontalStackLayout
            {
                Spacing = 6,
                IsVisible = false
            };

            var activeFiltersScroll = new ScrollView
            {
                Orientation = ScrollOrientation.Horizontal,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
                Content = _activeFiltersRow
            };

            _summaryLabel = new Label
            {
                FontSize = 14,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#1E293B")
            };

            _roomsContainer = new VerticalStackLayout
            {
                Spacing = 12,
                Padding = new Thickness(0, 4, 0, 24)
            };

            var pageContent = new VerticalStackLayout
            {
                Padding = new Thickness(14),
                Spacing = 10,
                Children =
                {
                    _searchEntry,
                    topBar,
                    activeFiltersScroll,
                    _summaryLabel,
                    _roomsContainer
                }
            };

            _mainScrollView = new ScrollView { Content = pageContent };

            // Khởi tạo Filter Bottom Sheet trượt từ dưới lên
            _priceValueLabel = new Label { FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F172A") };
            _priceSlider = new Slider
            {
                Minimum = 1_000_000,
                Maximum = 8_000_000,
                Value = _maxPriceVnd
            };
            _priceSlider.ValueChanged += (_, e) =>
            {
                _maxPriceVnd = Math.Round(e.NewValue / 100_000) * 100_000;
                UpdateSheetLabels();
            };

            _areaValueLabel = new Label { FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F172A") };
            _areaSlider = new Slider
            {
                Minimum = 0,
                Maximum = 60,
                Value = _minAreaSqm
            };
            _areaSlider.ValueChanged += (_, e) =>
            {
                _minAreaSqm = Math.Round(e.NewValue);
                UpdateSheetLabels();
            };

            _distanceValueLabel = new Label { FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F172A") };
            _distanceSlider = new Slider
            {
                Minimum = 0.5,
                Maximum = 10,
                Value = _maxDistanceIctuKm
            };
            _distanceSlider.ValueChanged += (_, e) =>
            {
                _maxDistanceIctuKm = Math.Round(e.NewValue * 2) / 2.0;
                UpdateSheetLabels();
            };

            _roomTypePicker = new Picker
            {
                Title = "Chọn loại phòng",
                ItemsSource = new List<string> { "Tất cả", "Phòng trọ", "Căn hộ mini", "Studio", "Ở ghép" },
                SelectedIndex = 0
            };
            _roomTypePicker.SelectedIndexChanged += (_, _) =>
            {
                _selectedRoomType = _roomTypePicker.SelectedItem?.ToString() ?? "Tất cả";
                UpdateSheetLabels();
            };

            _amenitiesWrap = new FlexLayout
            {
                Wrap = FlexWrap.Wrap,
                Direction = FlexDirection.Row,
                JustifyContent = FlexJustify.Start,
                AlignItems = FlexAlignItems.Center
            };

            var amenityOptions = new[] { "Điều hòa", "Nóng lạnh", "Máy giặt", "Wifi", "Chỗ để xe", "Gác xép" };
            foreach (var amenity in amenityOptions)
            {
                var chip = new Button
                {
                    Text = amenity,
                    FontSize = 12,
                    CornerRadius = 16,
                    Padding = new Thickness(12, 6),
                    Margin = new Thickness(0, 0, 6, 6),
                    BackgroundColor = Color.FromArgb("#F1F5F9"),
                    TextColor = Color.FromArgb("#334155")
                };

                chip.Clicked += (_, _) =>
                {
                    if (_selectedAmenities.Contains(amenity))
                    {
                        _selectedAmenities.Remove(amenity);
                        chip.BackgroundColor = Color.FromArgb("#F1F5F9");
                        chip.TextColor = Color.FromArgb("#334155");
                    }
                    else
                    {
                        _selectedAmenities.Add(amenity);
                        chip.BackgroundColor = Color.FromArgb("#4F46E5");
                        chip.TextColor = Colors.White;
                    }
                    UpdateSheetLabels();
                };

                _amenitiesWrap.Children.Add(chip);
            }

            _sheetMatchCountLabel = new Label
            {
                FontSize = 13,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#4F46E5")
            };

            var applySheetBtn = new Button
            {
                Text = "Áp dụng bộ lọc",
                BackgroundColor = Color.FromArgb("#4F46E5"),
                TextColor = Colors.White,
                CornerRadius = 10,
                Padding = new Thickness(14, 10)
            };
            applySheetBtn.Clicked += async (_, e) =>
            {
                OnApplyBottomFilterClicked(applySheetBtn, e);
                await HideFilterBottomSheetAsync();
            };

            var clearSheetBtn = new Button
            {
                Text = "Xóa lọc",
                BackgroundColor = Color.FromArgb("#E2E8F0"),
                TextColor = Color.FromArgb("#1E293B"),
                CornerRadius = 10,
                Padding = new Thickness(14, 10)
            };
            clearSheetBtn.Clicked += (_, _) => ResetAdvancedFilterValues();

            var closeSheetBtn = new Button
            {
                Text = "Đóng",
                BackgroundColor = Colors.Transparent,
                TextColor = Color.FromArgb("#64748B"),
                Padding = new Thickness(8, 4)
            };
            closeSheetBtn.Clicked += async (_, _) => await HideFilterBottomSheetAsync();

            var sheetHeader = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = GridLength.Star },
                    new ColumnDefinition { Width = GridLength.Auto }
                }
            };
            var sheetTitle = new Label
            {
                Text = "Bộ lọc phòng trọ nâng cao",
                FontSize = 17,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#0F172A"),
                VerticalOptions = LayoutOptions.Center
            };
            sheetHeader.Add(sheetTitle, 0, 0);
            sheetHeader.Add(closeSheetBtn, 1, 0);

            var sheetStack = new VerticalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    sheetHeader,
                    _priceValueLabel,
                    _priceSlider,
                    _areaValueLabel,
                    _areaSlider,
                    _distanceValueLabel,
                    _distanceSlider,
                    new Label { Text = "Loại phòng", FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F172A") },
                    _roomTypePicker,
                    new Label { Text = "Tiện ích", FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F172A") },
                    _amenitiesWrap,
                    _sheetMatchCountLabel,
                    new HorizontalStackLayout
                    {
                        Spacing = 10,
                        Children = { clearSheetBtn, applySheetBtn }
                    }
                }
            };

            _filterSheetCard = new Border
            {
                VerticalOptions = LayoutOptions.End,
                BackgroundColor = Colors.White,
                Padding = new Thickness(16),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(20, 20, 0, 0) },
                TranslationY = 650,
                Content = new ScrollView
                {
                    MaximumHeightRequest = 520,
                    Content = sheetStack
                }
            };

            var backdropTap = new TapGestureRecognizer();
            backdropTap.Tapped += async (_, _) => await HideFilterBottomSheetAsync();

            _filterSheetBackdrop = new Grid
            {
                BackgroundColor = Color.FromArgb("#80000000"),
                IsVisible = false,
                Opacity = 0
            };
            _filterSheetBackdrop.GestureRecognizers.Add(backdropTap);
            _filterSheetBackdrop.Children.Add(_filterSheetCard);

            var rootGrid = new Grid();
            rootGrid.Children.Add(_mainScrollView);
            rootGrid.Children.Add(_filterSheetBackdrop);
            Content = rootGrid;

            SeedSampleRooms();
            UpdateSheetLabels();
            RefreshRoomList();
        }

        private void SeedSampleRooms()
        {
            if (_allRooms.Count > 0)
            {
                return;
            }

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "1",
                Title = "Phòng trọ Quyết Thắng ban công thoáng",
                Area = "Quyết Thắng, TP. Thái Nguyên",
                PriceText = "2.400.000đ/tháng",
                MonthlyPriceVnd = 2_400_000,
                AreaSquareMeters = 24,
                DistanceToIctuKm = 0.8,
                RoomType = "Phòng trọ",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Wifi", "Chỗ để xe" },
                IsAvailable = true,
                IsSaved = true
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "2",
                Title = "Căn hộ mini gần cổng ICTU",
                Area = "Tích Lương, TP. Thái Nguyên",
                PriceText = "4.200.000đ/tháng",
                MonthlyPriceVnd = 4_200_000,
                AreaSquareMeters = 35,
                DistanceToIctuKm = 1.2,
                RoomType = "Căn hộ mini",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Máy giặt", "Wifi" },
                IsAvailable = false,
                IsViewed = true
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "3",
                Title = "Phòng khép kín có gác xép sáng",
                Area = "Gia Sàng, TP. Thái Nguyên",
                PriceText = "2.800.000đ/tháng",
                MonthlyPriceVnd = 2_800_000,
                AreaSquareMeters = 28,
                DistanceToIctuKm = 2.4,
                RoomType = "Phòng trọ",
                Amenities = new List<string> { "Nóng lạnh", "Wifi", "Chỗ để xe", "Gác xép" },
                IsAvailable = true
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "4",
                Title = "Phòng studio đầy đủ tiện nghi",
                Area = "Tân Thịnh, TP. Thái Nguyên",
                PriceText = "3.600.000đ/tháng",
                MonthlyPriceVnd = 3_600_000,
                AreaSquareMeters = 32,
                DistanceToIctuKm = 3.5,
                RoomType = "Studio",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Máy giặt", "Wifi", "Chỗ để xe" },
                IsAvailable = true,
                IsSaved = true
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "9",
                Title = "Phòng ở ghép rộng rãi cho sinh viên",
                Area = "Phú Xá, TP. Thái Nguyên",
                PriceText = "1.500.000đ/tháng",
                MonthlyPriceVnd = 1_500_000,
                AreaSquareMeters = 40,
                DistanceToIctuKm = 1.9,
                RoomType = "Ở ghép",
                Amenities = new List<string> { "Wifi", "Chỗ để xe", "Máy giặt" },
                IsAvailable = false
            });
        }

        private void ResetAdvancedFilterValues()
        {
            _maxPriceVnd = 6_000_000;
            _minAreaSqm = 0;
            _maxDistanceIctuKm = 10;
            _selectedRoomType = "Tất cả";
            _selectedAmenities.Clear();

            _priceSlider.Value = _maxPriceVnd;
            _areaSlider.Value = _minAreaSqm;
            _distanceSlider.Value = _maxDistanceIctuKm;
            _roomTypePicker.SelectedIndex = 0;

            foreach (var child in _amenitiesWrap.Children)
            {
                if (child is Button chip)
                {
                    chip.BackgroundColor = Color.FromArgb("#F1F5F9");
                    chip.TextColor = Color.FromArgb("#334155");
                }
            }

            UpdateSheetLabels();
        }

        private void UpdateSheetLabels()
        {
            var vi = CultureInfo.GetCultureInfo("vi-VN");
            _priceValueLabel.Text = $"Giá tối đa: {_maxPriceVnd.ToString("N0", vi)}đ/tháng";
            _areaValueLabel.Text = $"Diện tích tối thiểu: {_minAreaSqm:0} m²";
            _distanceValueLabel.Text = $"Khoảng cách tới ICTU tối đa: {_maxDistanceIctuKm:0.0} km";

            int previewCount = GetFilteredRooms().Count();
            _sheetMatchCountLabel.Text = $"Số phòng phù hợp hiện tại: {previewCount} phòng";
        }

        private async Task ShowFilterBottomSheetAsync()
        {
            UpdateSheetLabels();
            _filterSheetBackdrop.IsVisible = true;
            await Task.WhenAll(
                _filterSheetBackdrop.FadeToAsync(1, 180, Easing.CubicOut),
                _filterSheetCard.TranslateToAsync(0, 0, 240, Easing.CubicOut)
            );
        }

        private async Task HideFilterBottomSheetAsync()
        {
            await Task.WhenAll(
                _filterSheetBackdrop.FadeToAsync(0, 160, Easing.CubicIn),
                _filterSheetCard.TranslateToAsync(0, 650, 200, Easing.CubicIn)
            );
            _filterSheetBackdrop.IsVisible = false;
        }

        private IEnumerable<FilterableRoomItem> GetFilteredRooms()
        {
            IEnumerable<FilterableRoomItem> query = _allRooms;

            if (!string.IsNullOrWhiteSpace(_searchQuery))
            {
                query = query.Where(r =>
                    r.Title.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
                    r.Area.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
                    r.RoomType.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
                    r.Amenities.Any(a => a.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase)));
            }

            if (_quickTabMode == "SAVED")
            {
                query = query.Where(r => r.IsSaved);
            }
            else if (_quickTabMode == "VIEWED")
            {
                query = query.Where(r => r.IsViewed);
            }

            if (_bottomStatusFilter == "AVAILABLE")
            {
                query = query.Where(r => HasVacancy(r));
            }
            else if (_bottomStatusFilter == "FULL")
            {
                query = query.Where(r => !HasVacancy(r));
            }

            query = query.Where(r =>
                r.MonthlyPriceVnd <= _maxPriceVnd &&
                r.AreaSquareMeters >= _minAreaSqm &&
                r.DistanceToIctuKm <= _maxDistanceIctuKm);

            if (!string.Equals(_selectedRoomType, "Tất cả", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(r => string.Equals(r.RoomType, _selectedRoomType, StringComparison.OrdinalIgnoreCase));
            }

            if (_selectedAmenities.Count > 0)
            {
                query = query.Where(r => _selectedAmenities.All(req => r.Amenities.Contains(req, StringComparer.OrdinalIgnoreCase)));
            }

            return query.ToList();
        }

        private void RenderActiveFilterChips()
        {
            _activeFiltersRow.Children.Clear();
            var vi = CultureInfo.GetCultureInfo("vi-VN");

            var chips = new List<(string Label, Action OnRemove)>();

            if (_maxPriceVnd < 8_000_000)
            {
                chips.Add(($"Giá <= {_maxPriceVnd.ToString("N0", vi)}đ", () =>
                {
                    _maxPriceVnd = 8_000_000;
                    _priceSlider.Value = _maxPriceVnd;
                    RefreshRoomList();
                }));
            }

            if (_minAreaSqm > 0)
            {
                chips.Add(($"Diện tích >= {_minAreaSqm:0}m²", () =>
                {
                    _minAreaSqm = 0;
                    _areaSlider.Value = 0;
                    RefreshRoomList();
                }));
            }

            if (_maxDistanceIctuKm < 10)
            {
                chips.Add(($"Cách ICTU <= {_maxDistanceIctuKm:0.0}km", () =>
                {
                    _maxDistanceIctuKm = 10;
                    _distanceSlider.Value = 10;
                    RefreshRoomList();
                }));
            }

            if (!string.Equals(_selectedRoomType, "Tất cả", StringComparison.OrdinalIgnoreCase))
            {
                chips.Add(($"Loại: {_selectedRoomType}", () =>
                {
                    _selectedRoomType = "Tất cả";
                    _roomTypePicker.SelectedIndex = 0;
                    RefreshRoomList();
                }));
            }

            foreach (var amenity in _selectedAmenities.ToList())
            {
                string capturedAmenity = amenity;
                chips.Add(($"Tiện ích: {capturedAmenity}", () =>
                {
                    _selectedAmenities.Remove(capturedAmenity);
                    RefreshRoomList();
                }));
            }

            if (!string.IsNullOrWhiteSpace(_searchQuery))
            {
                chips.Add(($"Từ khóa: {_searchQuery}", () =>
                {
                    _searchQuery = string.Empty;
                    _searchEntry.Text = string.Empty;
                    RefreshRoomList();
                }));
            }

            _activeFiltersRow.IsVisible = chips.Count > 0;

            foreach (var item in chips)
            {
                var badge = new Border
                {
                    BackgroundColor = Color.FromArgb("#EEF2FF"),
                    Stroke = Color.FromArgb("#C7D2FE"),
                    StrokeShape = new RoundRectangle { CornerRadius = 14 },
                    Padding = new Thickness(10, 4)
                };

                var row = new HorizontalStackLayout { Spacing = 6 };
                row.Add(new Label
                {
                    Text = item.Label,
                    FontSize = 12,
                    TextColor = Color.FromArgb("#3730A3"),
                    VerticalOptions = LayoutOptions.Center
                });

                var removeBtn = new Label
                {
                    Text = "✕",
                    FontSize = 12,
                    FontAttributes = FontAttributes.Bold,
                    TextColor = Color.FromArgb("#4338CA"),
                    VerticalOptions = LayoutOptions.Center
                };
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) => item.OnRemove();
                removeBtn.GestureRecognizers.Add(tap);
                row.Add(removeBtn);

                badge.Content = row;
                _activeFiltersRow.Children.Add(badge);
            }
        }

        private void RefreshRoomList()
        {
            RenderActiveFilterChips();
            UpdateSheetLabels();
            var items = GetFilteredRooms().ToList();
            RenderRooms(items);
        }

        private void RenderRooms(IEnumerable<FilterableRoomItem> rooms)
        {
            var list = rooms.ToList();
            _summaryLabel.Text = $"Tìm thấy {list.Count} phòng trọ phù hợp";
            _roomsContainer.Children.Clear();

            if (list.Count == 0)
            {
                _roomsContainer.Children.Add(new Label
                {
                    Text = "Không có phòng trọ nào khớp với tiêu chí lọc hiện tại.",
                    TextColor = Color.FromArgb("#64748B"),
                    Padding = new Thickness(8)
                });
                return;
            }

            foreach (var room in list)
            {
                room.IsViewed = true;
                _roomsContainer.Children.Add(BuildRoomCard(room));
            }
        }

        private Border BuildRoomCard(FilterableRoomItem room)
        {
            string dotIcon = GetAvailabilityDotIcon(room);
            string statusText = HasVacancy(room) ? "Còn phòng" : "Hết phòng";

            var titleLabel = new Label
            {
                Text = $"{dotIcon} {room.Title}",
                FontSize = 16,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#0F172A")
            };

            var metaLabel = new Label
            {
                Text = $"{room.Area} • {room.PriceText} • {room.AreaSquareMeters:0}m² • Cách ICTU {room.DistanceToIctuKm:0.0}km",
                FontSize = 13,
                TextColor = Color.FromArgb("#475569")
            };

            var amenityText = room.Amenities.Count > 0 ? string.Join(", ", room.Amenities) : "Cơ bản";
            var detailLabel = new Label
            {
                Text = $"Loại: {room.RoomType} • Tiện ích: {amenityText} • {dotIcon} {statusText}",
                FontSize = 12,
                TextColor = Color.FromArgb("#64748B")
            };

            var saveBtn = new Button
            {
                Text = room.IsSaved ? "Đã lưu" : "Lưu phòng",
                FontSize = 12,
                CornerRadius = 8,
                Padding = new Thickness(10, 4),
                HorizontalOptions = LayoutOptions.Start
            };
            saveBtn.Clicked += (_, _) =>
            {
                room.IsSaved = !room.IsSaved;
                RefreshRoomList();
            };

            return new Border
            {
                StrokeShape = new RoundRectangle { CornerRadius = 12 },
                Stroke = HasVacancy(room) ? Color.FromArgb("#86EFAC") : Color.FromArgb("#FCA5A5"),
                BackgroundColor = Colors.White,
                Padding = new Thickness(12),
                Content = new VerticalStackLayout
                {
                    Spacing = 6,
                    Children =
                    {
                        titleLabel,
                        metaLabel,
                        detailLabel,
                        saveBtn
                    }
                }
            };
        }

        private static bool HasVacancy(FilterableRoomItem room)
        {
            return room.IsAvailable && room.Id != "2" && room.Id != "9";
        }

        private static string GetAvailabilityDotIcon(FilterableRoomItem room)
        {
            return HasVacancy(room) ? "🟢" : "🔴";
        }

        private async void OnBackClicked(object? sender, EventArgs e)
        {
            if (Navigation?.ModalStack?.Count > 0)
            {
                await Navigation.PopModalAsync();
            }
            else if (Navigation?.NavigationStack?.Count > 1)
            {
                await Navigation.PopAsync();
            }
            else if (Shell.Current != null)
            {
                await Shell.Current.GoToAsync("..");
            }
        }

        private async void OnScrollToTopClicked(object? sender, EventArgs e)
        {
            await _mainScrollView.ScrollToAsync(0, 0, true);
        }

        private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
        {
            _searchQuery = e.NewTextValue?.Trim() ?? string.Empty;
            RefreshRoomList();
        }

        private async void OnOpenFilterClicked(object? sender, EventArgs e)
        {
            await ShowFilterBottomSheetAsync();
        }

        private void OnRemoveTagTapped(object? sender, TappedEventArgs e)
        {
            OnBottomResetFilterClicked(sender, e);
        }

        private void OnApplyBottomFilterClicked(object? sender, EventArgs e)
        {
            RefreshRoomList();
        }

        private void OnBottomResetFilterClicked(object? sender, EventArgs e)
        {
            _bottomStatusFilter = "ALL";
            _quickTabMode = "ALL";
            _searchQuery = string.Empty;
            _searchEntry.Text = string.Empty;
            ResetAdvancedFilterValues();
            RefreshRoomList();
        }

        private void OnSelectActiveZoneClicked(object? sender, EventArgs e)
        {
            _bottomStatusFilter = _bottomStatusFilter == "ACTIVE_ZONE" ? "ALL" : "ACTIVE_ZONE";
            RefreshRoomList();
        }

        private void OnSelectAvailableClicked(object? sender, EventArgs e)
        {
            _bottomStatusFilter = _bottomStatusFilter == "AVAILABLE" ? "ALL" : "AVAILABLE";
            RefreshRoomList();
        }

        private void OnSelectSoldOutClicked(object? sender, EventArgs e)
        {
            _bottomStatusFilter = _bottomStatusFilter == "FULL" ? "ALL" : "FULL";
            RefreshRoomList();
        }
}
}