using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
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
        public string AddressDetail { get; set; } = string.Empty;
        public string OwnerName { get; set; } = string.Empty;
        public string OwnerPhone { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string PriceText { get; set; } = string.Empty;
        public double MonthlyPriceVnd { get; set; }
        public double AreaSquareMeters { get; set; }
        public double DistanceToIctuKm { get; set; }
        public string RoomType { get; set; } = "Phòng trọ";
        public List<string> Amenities { get; set; } = new();
        public bool IsAvailable { get; set; } = true;
        public bool IsIctuApproved { get; set; }
        public string IctuApprovalNote { get; set; } = string.Empty;
        public bool IsSaved { get; set; }
        public bool IsViewed { get; set; }
    }

    public partial class RoomListPage : ContentPage
    {
        private readonly ObservableCollection<FilterableRoomItem> _allRooms = new();

        private string _quickTabMode = "ALL";
        private string _bottomStatusFilter = "ALL";
        private string _ictuApprovalFilter = "ALL"; // ALL | APPROVED | PENDING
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

        private readonly Button _ictuAllBtn;
        private readonly Button _ictuApprovedBtn;
        private readonly Button _ictuPendingBtn;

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
            Title = "Danh sách phòng & khu trọ";

            var headerBanner = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 16 },
                Padding = new Thickness(16),
                Background = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1),
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop { Color = Color.FromArgb("#312E81"), Offset = 0.0f },
                        new GradientStop { Color = Color.FromArgb("#4F46E5"), Offset = 0.55f },
                        new GradientStop { Color = Color.FromArgb("#0EA5E9"), Offset = 1.0f }
                    }
                },
                Content = new VerticalStackLayout
                {
                    Spacing = 4,
                    Children =
                    {
                        new Label
                        {
                            Text = "RoomToRentRadar • Khu vực ICTU",
                            FontSize = 12,
                            FontAttributes = FontAttributes.Bold,
                            TextColor = Color.FromArgb("#BAE6FD")
                        },
                        new Label
                        {
                            Text = "Khám phá phòng & khu trọ quanh ICTU",
                            FontSize = 19,
                            FontAttributes = FontAttributes.Bold,
                            TextColor = Colors.White
                        },
                        new Label
                        {
                            Text = "Phân biệt rõ khu trọ đã duyệt ICTU và chưa duyệt • Chạm để xem chi tiết",
                            FontSize = 12,
                            TextColor = Color.FromArgb("#E0E7FF")
                        }
                    }
                }
            };

            _searchEntry = new Entry
            {
                Placeholder = "Tìm tên khu trọ, phường/xã, tiện ích hoặc trạng thái duyệt...",
                ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
                TextColor = Color.FromArgb("#0F172A"),
                PlaceholderColor = Color.FromArgb("#94A3B8")
            };
            _searchEntry.TextChanged += OnSearchTextChanged;

            var searchBox = new Border
            {
                BackgroundColor = Colors.White,
                Stroke = Color.FromArgb("#CBD5E1"),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 12 },
                Padding = new Thickness(10, 2),
                Content = _searchEntry
            };

            var openFilterSheetBtn = new Button
            {
                Text = "Bộ lọc nâng cao",
                BackgroundColor = Color.FromArgb("#4F46E5"),
                TextColor = Colors.White,
                FontAttributes = FontAttributes.Bold,
                CornerRadius = 12,
                Padding = new Thickness(14, 10)
            };
            openFilterSheetBtn.Clicked += OnOpenFilterClicked;

            var resetAllBtn = new Button
            {
                Text = "Đặt lại",
                BackgroundColor = Color.FromArgb("#E2E8F0"),
                TextColor = Color.FromArgb("#1E293B"),
                FontAttributes = FontAttributes.Bold,
                CornerRadius = 12,
                Padding = new Thickness(14, 10)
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

            _ictuAllBtn = new Button
            {
                Text = "Tất cả khu trọ",
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                CornerRadius = 16,
                Padding = new Thickness(12, 6)
            };
            _ictuAllBtn.Clicked += (_, _) => SetIctuFilter("ALL");

            _ictuApprovedBtn = new Button
            {
                Text = "Đã duyệt ICTU",
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                CornerRadius = 16,
                Padding = new Thickness(12, 6)
            };
            _ictuApprovedBtn.Clicked += (_, _) => SetIctuFilter("APPROVED");

            _ictuPendingBtn = new Button
            {
                Text = "Chưa duyệt ICTU",
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                CornerRadius = 16,
                Padding = new Thickness(12, 6)
            };
            _ictuPendingBtn.Clicked += (_, _) => SetIctuFilter("PENDING");

            var ictuFilterBar = new HorizontalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    _ictuAllBtn,
                    _ictuApprovedBtn,
                    _ictuPendingBtn
                }
            };

            var ictuFilterScroll = new ScrollView
            {
                Orientation = ScrollOrientation.Horizontal,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
                Content = ictuFilterBar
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
                TextColor = Color.FromArgb("#0F172A")
            };

            _roomsContainer = new VerticalStackLayout
            {
                Spacing = 14,
                Padding = new Thickness(0, 4, 0, 28)
            };

            var pageContent = new VerticalStackLayout
            {
                Padding = new Thickness(14),
                Spacing = 12,
                Children =
                {
                    headerBanner,
                    searchBox,
                    topBar,
                    ictuFilterScroll,
                    activeFiltersScroll,
                    _summaryLabel,
                    _roomsContainer
                }
            };

            _mainScrollView = new ScrollView
            {
                BackgroundColor = Color.FromArgb("#F1F5F9"),
                Content = pageContent
            };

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
            UpdateIctuFilterButtons();
            UpdateSheetLabels();
            RefreshRoomList();
        }

        private void SeedSampleRooms()
        {
            if (_allRooms.Count > 0)
            {
                return;
            }

            // Các phòng / khu trọ sẵn có
            _allRooms.Add(new FilterableRoomItem
            {
                Id = "1",
                Title = "Khu trọ Quyết Thắng - Phòng ban công thoáng",
                Area = "Quyết Thắng, TP. Thái Nguyên",
                AddressDetail = "Số 18, Ngõ 142 đường Quyết Thắng, TP. Thái Nguyên",
                OwnerName = "Cô Lan",
                OwnerPhone = "0912345678",
                Description = "Khu trọ yên tĩnh, có camera an ninh, giờ giấc tự do, gần chợ Quyết Thắng và khuôn viên ICTU.",
                PriceText = "2.400.000đ/tháng",
                MonthlyPriceVnd = 2_400_000,
                AreaSquareMeters = 24,
                DistanceToIctuKm = 0.8,
                RoomType = "Phòng trọ",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Wifi", "Chỗ để xe" },
                IsAvailable = true,
                IsIctuApproved = true,
                IctuApprovalNote = "Đã kiểm duyệt hồ sơ & PCCC thông qua ICTU",
                IsSaved = true
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "2",
                Title = "Khu căn hộ mini Tích Lương gần cổng ICTU",
                Area = "Tích Lương, TP. Thái Nguyên",
                AddressDetail = "Số 45 đường Tích Lương, TP. Thái Nguyên",
                OwnerName = "Chú Hùng",
                OwnerPhone = "0987654321",
                Description = "Căn hộ mini khép kín, có thang bộ rộng, khu vực để xe riêng có mái che.",
                PriceText = "4.200.000đ/tháng",
                MonthlyPriceVnd = 4_200_000,
                AreaSquareMeters = 35,
                DistanceToIctuKm = 1.2,
                RoomType = "Căn hộ mini",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Máy giặt", "Wifi" },
                IsAvailable = false,
                IsIctuApproved = true,
                IctuApprovalNote = "Đã xác thực danh sách nhà trọ sinh viên ICTU",
                IsViewed = true
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "3",
                Title = "Khu trọ Gia Sàng phòng có gác xép sáng",
                Area = "Gia Sàng, TP. Thái Nguyên",
                AddressDetail = "Ngõ 88 đường Cách Mạng Tháng 8, Gia Sàng",
                OwnerName = "Anh Minh",
                OwnerPhone = "0934567890",
                Description = "Phòng sáng, gác xép gỗ chắc chắn, phù hợp nhóm 2 sinh viên muốn không gian học tập riêng.",
                PriceText = "2.800.000đ/tháng",
                MonthlyPriceVnd = 2_800_000,
                AreaSquareMeters = 28,
                DistanceToIctuKm = 2.4,
                RoomType = "Phòng trọ",
                Amenities = new List<string> { "Nóng lạnh", "Wifi", "Chỗ để xe", "Gác xép" },
                IsAvailable = true,
                IsIctuApproved = false,
                IctuApprovalNote = "Chưa duyệt ICTU — Đang chờ cập nhật hồ sơ xác nhận"
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "4",
                Title = "Khu Studio Tân Thịnh full nội thất",
                Area = "Tân Thịnh, TP. Thái Nguyên",
                AddressDetail = "Số 12, đường Z115, Tân Thịnh, TP. Thái Nguyên",
                OwnerName = "Chị Thảo",
                OwnerPhone = "0978112233",
                Description = "Không gian studio hiện đại, cửa sổ lớn đón gió, máy giặt riêng từng tầng.",
                PriceText = "3.600.000đ/tháng",
                MonthlyPriceVnd = 3_600_000,
                AreaSquareMeters = 32,
                DistanceToIctuKm = 3.5,
                RoomType = "Studio",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Máy giặt", "Wifi", "Chỗ để xe" },
                IsAvailable = true,
                IsIctuApproved = true,
                IctuApprovalNote = "Đã duyệt ICTU — Khu trọ đạt chuẩn an toàn sinh viên",
                IsSaved = true
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "9",
                Title = "Khu trọ Phú Xá phòng ở ghép sinh viên",
                Area = "Phú Xá, TP. Thái Nguyên",
                AddressDetail = "Số 64, đường Phú Xá, TP. Thái Nguyên",
                OwnerName = "Bác Hòa",
                OwnerPhone = "0905123987",
                Description = "Phòng rộng rãi cho sinh viên, sân phơi thoáng mát, gần tuyến xe buýt đi học.",
                PriceText = "1.500.000đ/tháng",
                MonthlyPriceVnd = 1_500_000,
                AreaSquareMeters = 40,
                DistanceToIctuKm = 1.9,
                RoomType = "Ở ghép",
                Amenities = new List<string> { "Wifi", "Chỗ để xe", "Máy giặt" },
                IsAvailable = false,
                IsIctuApproved = false,
                IctuApprovalNote = "Chưa duyệt ICTU — Cần đối chiếu thông tin chủ trọ"
            });

            // Thêm 4 phòng / khu trọ mới (đã duyệt ICTU & chưa duyệt ICTU)
            _allRooms.Add(new FilterableRoomItem
            {
                Id = "10",
                Title = "Khu trọ Sinh Viên ICTU Gate - Phòng đôi có gác",
                Area = "Quyết Thắng, TP. Thái Nguyên",
                AddressDetail = "Số 07, đường vào cổng phụ ICTU, Quyết Thắng",
                OwnerName = "Cô Mai",
                OwnerPhone = "0916889900",
                Description = "Đi bộ vài phút tới giảng đường ICTU, cổng vân tay, bảo vệ 24/7, điện nước theo công tơ minh bạch.",
                PriceText = "2.900.000đ/tháng",
                MonthlyPriceVnd = 2_900_000,
                AreaSquareMeters = 30,
                DistanceToIctuKm = 0.4,
                RoomType = "Phòng trọ",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Wifi", "Chỗ để xe", "Gác xép" },
                IsAvailable = true,
                IsIctuApproved = true,
                IctuApprovalNote = "Đã duyệt ICTU — Khu trọ đối tác ưu tiên cho sinh viên ICTU"
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "11",
                Title = "Khu trọ Hoàng Gia Mini - Căn hộ 1 ngủ thoáng",
                Area = "Tích Lương, TP. Thái Nguyên",
                AddressDetail = "Số 105, đường Quang Trung / Tích Lương, TP. Thái Nguyên",
                OwnerName = "Anh Đức",
                OwnerPhone = "0944223344",
                Description = "Thiết kế trẻ trung, khu bếp tách biệt, có máy giặt chung sân thượng và chỗ để xe rộng.",
                PriceText = "3.800.000đ/tháng",
                MonthlyPriceVnd = 3_800_000,
                AreaSquareMeters = 34,
                DistanceToIctuKm = 1.5,
                RoomType = "Căn hộ mini",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Máy giặt", "Wifi", "Chỗ để xe" },
                IsAvailable = true,
                IsIctuApproved = true,
                IctuApprovalNote = "Đã duyệt ICTU — Đầy đủ thông tin niêm yết giá rõ ràng"
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "12",
                Title = "Khu trọ Ngõ 52 Tân Lập - Phòng khép kín giá tốt",
                Area = "Tân Lập, TP. Thái Nguyên",
                AddressDetail = "Ngõ 52, đường Tân Lập, TP. Thái Nguyên",
                OwnerName = "Chú Thành",
                OwnerPhone = "0962778899",
                Description = "Giá thuê tiết kiệm cho sinh viên, đường ô tô vào được, có sân để xe máy và mạng wifi ổn định.",
                PriceText = "1.900.000đ/tháng",
                MonthlyPriceVnd = 1_900_000,
                AreaSquareMeters = 20,
                DistanceToIctuKm = 2.1,
                RoomType = "Phòng trọ",
                Amenities = new List<string> { "Nóng lạnh", "Wifi", "Chỗ để xe" },
                IsAvailable = true,
                IsIctuApproved = false,
                IctuApprovalNote = "Chưa duyệt ICTU — Mới đăng, chưa hoàn tất xác thực ICTU"
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "13",
                Title = "Khu Studio Xanh Đồng Quang - Ban công chill",
                Area = "Đồng Quang, TP. Thái Nguyên",
                AddressDetail = "Số 29, đường Lương Ngọc Quyến, Đồng Quang",
                OwnerName = "Chị Linh",
                OwnerPhone = "0983556677",
                Description = "Phòng studio sáng đẹp, có điều hòa, nóng lạnh, phù hợp ở 1-2 người, gần trung tâm mua sắm.",
                PriceText = "3.400.000đ/tháng",
                MonthlyPriceVnd = 3_400_000,
                AreaSquareMeters = 29,
                DistanceToIctuKm = 2.8,
                RoomType = "Studio",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Wifi", "Chỗ để xe" },
                IsAvailable = true,
                IsIctuApproved = false,
                IctuApprovalNote = "Chưa duyệt ICTU — Vui lòng xác minh trực tiếp khi tới xem phòng"
            });
        }

        private void SetIctuFilter(string mode)
        {
            _ictuApprovalFilter = mode;
            UpdateIctuFilterButtons();
            RefreshRoomList();
        }

        private void UpdateIctuFilterButtons()
        {
            void StyleBtn(Button btn, bool active, Color activeBg)
            {
                btn.BackgroundColor = active ? activeBg : Colors.White;
                btn.TextColor = active ? Colors.White : Color.FromArgb("#334155");
            }

            StyleBtn(_ictuAllBtn, _ictuApprovalFilter == "ALL", Color.FromArgb("#0F172A"));
            StyleBtn(_ictuApprovedBtn, _ictuApprovalFilter == "APPROVED", Color.FromArgb("#0D9488"));
            StyleBtn(_ictuPendingBtn, _ictuApprovalFilter == "PENDING", Color.FromArgb("#D97706"));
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
                    r.AddressDetail.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
                    r.RoomType.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
                    r.Amenities.Any(a => a.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase)));
            }

            if (_ictuApprovalFilter == "APPROVED")
            {
                query = query.Where(r => r.IsIctuApproved);
            }
            else if (_ictuApprovalFilter == "PENDING")
            {
                query = query.Where(r => !r.IsIctuApproved);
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

            if (_ictuApprovalFilter == "APPROVED")
            {
                chips.Add(("Đã duyệt ICTU", () => SetIctuFilter("ALL")));
            }
            else if (_ictuApprovalFilter == "PENDING")
            {
                chips.Add(("Chưa duyệt ICTU", () => SetIctuFilter("ALL")));
            }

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
            int approvedCount = list.Count(r => r.IsIctuApproved);
            int pendingCount = list.Count - approvedCount;

            _summaryLabel.Text = $"Hiển thị {list.Count} phòng/khu trọ • Đã duyệt ICTU: {approvedCount} • Chưa duyệt ICTU: {pendingCount}";
            _roomsContainer.Children.Clear();

            if (list.Count == 0)
            {
                _roomsContainer.Children.Add(new Border
                {
                    BackgroundColor = Colors.White,
                    StrokeShape = new RoundRectangle { CornerRadius = 14 },
                    Padding = new Thickness(18),
                    Content = new Label
                    {
                        Text = "Không có phòng hoặc khu trọ nào khớp với tiêu chí lọc hiện tại.",
                        TextColor = Color.FromArgb("#64748B"),
                        HorizontalTextAlignment = TextAlignment.Center
                    }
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

            var ictuBadge = new Border
            {
                BackgroundColor = room.IsIctuApproved ? Color.FromArgb("#CCFBF1") : Color.FromArgb("#FEF3C7"),
                Stroke = room.IsIctuApproved ? Color.FromArgb("#14B8A6") : Color.FromArgb("#F59E0B"),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 10 },
                Padding = new Thickness(10, 4)
            };
            ictuBadge.Content = new Label
            {
                Text = room.IsIctuApproved ? "Đã duyệt ICTU" : "Chưa duyệt ICTU",
                FontSize = 11,
                FontAttributes = FontAttributes.Bold,
                TextColor = room.IsIctuApproved ? Color.FromArgb("#0F766E") : Color.FromArgb("#B45309")
            };

            var vacancyBadge = new Border
            {
                BackgroundColor = HasVacancy(room) ? Color.FromArgb("#DCFCE7") : Color.FromArgb("#FEE2E2"),
                StrokeShape = new RoundRectangle { CornerRadius = 10 },
                Padding = new Thickness(10, 4)
            };
            vacancyBadge.Content = new Label
            {
                Text = $"{dotIcon} {statusText}",
                FontSize = 11,
                FontAttributes = FontAttributes.Bold,
                TextColor = HasVacancy(room) ? Color.FromArgb("#15803D") : Color.FromArgb("#B91C1C")
            };

            var badgeRow = new HorizontalStackLayout
            {
                Spacing = 8,
                Children = { ictuBadge, vacancyBadge }
            };

            var titleLabel = new Label
            {
                Text = room.Title,
                FontSize = 16,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#0F172A")
            };

            var priceLabel = new Label
            {
                Text = room.PriceText,
                FontSize = 15,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#4F46E5")
            };

            var metaLabel = new Label
            {
                Text = $"{room.Area} • {room.AreaSquareMeters:0}m² • Cách ICTU {room.DistanceToIctuKm:0.0}km • {room.RoomType}",
                FontSize = 13,
                TextColor = Color.FromArgb("#475569")
            };

            var amenityText = room.Amenities.Count > 0 ? string.Join(" • ", room.Amenities) : "Cơ bản";
            var detailLabel = new Label
            {
                Text = $"Tiện ích: {amenityText}",
                FontSize = 12,
                TextColor = Color.FromArgb("#64748B")
            };

            var approvalNoteLabel = new Label
            {
                Text = room.IctuApprovalNote,
                FontSize = 11,
                FontAttributes = FontAttributes.Italic,
                TextColor = room.IsIctuApproved ? Color.FromArgb("#0F766E") : Color.FromArgb("#B45309")
            };

            var viewDetailBtn = new Button
            {
                Text = "Xem chi tiết",
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                BackgroundColor = Color.FromArgb("#4F46E5"),
                TextColor = Colors.White,
                CornerRadius = 10,
                Padding = new Thickness(14, 6)
            };
            viewDetailBtn.Clicked += async (_, _) => await OpenRoomDetailAsync(room);

            var saveBtn = new Button
            {
                Text = room.IsSaved ? "Đã lưu" : "Lưu phòng",
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                BackgroundColor = room.IsSaved ? Color.FromArgb("#EEF2FF") : Color.FromArgb("#F1F5F9"),
                TextColor = room.IsSaved ? Color.FromArgb("#4338CA") : Color.FromArgb("#334155"),
                CornerRadius = 10,
                Padding = new Thickness(12, 6)
            };
            saveBtn.Clicked += (_, _) =>
            {
                room.IsSaved = !room.IsSaved;
                RefreshRoomList();
            };

            var actionRow = new HorizontalStackLayout
            {
                Spacing = 8,
                Margin = new Thickness(0, 4, 0, 0),
                Children = { viewDetailBtn, saveBtn }
            };

            var cardBorder = new Border
            {
                StrokeShape = new RoundRectangle { CornerRadius = 16 },
                Stroke = room.IsIctuApproved ? Color.FromArgb("#5EEAD4") : Color.FromArgb("#FCD34D"),
                StrokeThickness = 1.5,
                BackgroundColor = Colors.White,
                Padding = new Thickness(14),
                Content = new VerticalStackLayout
                {
                    Spacing = 6,
                    Children =
                    {
                        badgeRow,
                        titleLabel,
                        priceLabel,
                        metaLabel,
                        detailLabel,
                        approvalNoteLabel,
                        actionRow
                    }
                }
            };

            var cardTap = new TapGestureRecognizer();
            cardTap.Tapped += async (_, _) => await OpenRoomDetailAsync(room);
            cardBorder.GestureRecognizers.Add(cardTap);

            return cardBorder;
        }

        private async Task OpenRoomDetailAsync(FilterableRoomItem room)
        {
            try
            {
                // Thử mở trang RoomDetailPage hiện có nếu có constructor nhận tham số phù hợp hoặc không tham số
                var detailType = typeof(RoomDetailPage);
                RoomDetailPage? targetPage = null;

                foreach (var ctor in detailType.GetConstructors())
                {
                    var parms = ctor.GetParameters();
                    if (parms.Length == 1 && parms[0].ParameterType.IsAssignableFrom(room.GetType()))
                    {
                        targetPage = ctor.Invoke(new object[] { room }) as RoomDetailPage;
                        break;
                    }
                }

                if (targetPage == null)
                {
                    var defaultCtor = detailType.GetConstructor(Type.EmptyTypes);
                    if (defaultCtor != null)
                    {
                        targetPage = defaultCtor.Invoke(null) as RoomDetailPage;
                        if (targetPage != null)
                        {
                            targetPage.BindingContext = room;
                        }
                    }
                }

                if (targetPage != null && Navigation != null)
                {
                    await Navigation.PushAsync(targetPage);
                    return;
                }
            }
            catch
            {
                // Fallback sang hộp thông tin chi tiết ngay trên trang nếu điều hướng gặp vấn đề
            }

            string ictuStatus = room.IsIctuApproved
                ? $"Đã duyệt ICTU ({room.IctuApprovalNote})"
                : $"Chưa duyệt ICTU ({room.IctuApprovalNote})";

            await DisplayAlertAsync(
                room.Title,
                $"Trạng thái duyệt: {ictuStatus}\n" +
                $"Giá thuê: {room.PriceText}\n" +
                $"Diện tích: {room.AreaSquareMeters:0} m² • Cách ICTU: {room.DistanceToIctuKm:0.0} km\n" +
                $"Loại phòng: {room.RoomType}\n" +
                $"Địa chỉ: {room.AddressDetail}\n" +
                $"Tiện ích: {string.Join(", ", room.Amenities)}\n" +
                $"Chủ trọ: {room.OwnerName} • SĐT: {room.OwnerPhone}\n" +
                $"Mô tả: {room.Description}",
                "Đóng");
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
            _ictuApprovalFilter = "ALL";
            _searchQuery = string.Empty;
            _searchEntry.Text = string.Empty;
            UpdateIctuFilterButtons();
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