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
        public string OwnerSince { get; set; } = string.Empty;
        public string OwnerTransparencyNote { get; set; } = string.Empty;
        public string ReviewHighlight { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string PriceText { get; set; } = string.Empty;
        public double MonthlyPriceVnd { get; set; }
        public double AreaSquareMeters { get; set; }
        public double DistanceToIctuKm { get; set; }
        public int PageViews { get; set; }
        public string RoomType { get; set; } = "Phòng trọ";
        public List<string> Amenities { get; set; } = new();
        public List<string> PhotoSources { get; set; } = new();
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
        private string _ictuApprovalFilter = "ALL";
        private string _searchQuery = string.Empty;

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
                StrokeShape = new RoundRectangle { CornerRadius = 18 },
                Padding = new Thickness(18),
                Background = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1),
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop { Color = Color.FromArgb("#1D4ED8"), Offset = 0.0f },
                        new GradientStop { Color = Color.FromArgb("#2563EB"), Offset = 0.55f },
                        new GradientStop { Color = Color.FromArgb("#0284C7"), Offset = 1.0f }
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
                            TextColor = Color.FromArgb("#DBEAFE")
                        },
                        new Label
                        {
                            Text = "Phòng trọ & Chung cư mini quanh ICTU",
                            FontSize = 20,
                            FontAttributes = FontAttributes.Bold,
                            TextColor = Colors.White
                        },
                        new Label
                        {
                            Text = "Hình ảnh phòng thực tế • Cam 360° review • Thông tin chủ đăng minh bạch",
                            FontSize = 12,
                            TextColor = Color.FromArgb("#EFF6FF")
                        }
                    }
                }
            };

            _searchEntry = new Entry
            {
                Placeholder = "Tìm tên khu trọ, chung cư mini, khu vực hoặc tiện ích...",
                ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
                TextColor = Color.FromArgb("#0F172A"),
                PlaceholderColor = Color.FromArgb("#94A3B8")
            };
            _searchEntry.TextChanged += OnSearchTextChanged;

            var searchBox = new Border
            {
                BackgroundColor = Colors.White,
                Stroke = Color.FromArgb("#E2E8F0"),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 14 },
                Padding = new Thickness(12, 2),
                Content = _searchEntry
            };

            var openFilterSheetBtn = new Button
            {
                Text = "Bộ lọc nâng cao",
                BackgroundColor = Color.FromArgb("#2563EB"),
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
                Children = { openFilterSheetBtn, resetAllBtn }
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

            var ictuFilterScroll = new ScrollView
            {
                Orientation = ScrollOrientation.Horizontal,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
                Content = new HorizontalStackLayout
                {
                    Spacing = 8,
                    Children = { _ictuAllBtn, _ictuApprovedBtn, _ictuPendingBtn }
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
                BackgroundColor = Color.FromArgb("#F8FAFC"),
                Content = pageContent
            };

            _priceValueLabel = new Label { FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F172A") };
            _priceSlider = new Slider { Minimum = 1_000_000, Maximum = 8_000_000, Value = _maxPriceVnd };
            _priceSlider.ValueChanged += (_, e) =>
            {
                _maxPriceVnd = Math.Round(e.NewValue / 100_000) * 100_000;
                UpdateSheetLabels();
            };

            _areaValueLabel = new Label { FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F172A") };
            _areaSlider = new Slider { Minimum = 0, Maximum = 60, Value = _minAreaSqm };
            _areaSlider.ValueChanged += (_, e) =>
            {
                _minAreaSqm = Math.Round(e.NewValue);
                UpdateSheetLabels();
            };

            _distanceValueLabel = new Label { FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F172A") };
            _distanceSlider = new Slider { Minimum = 0.5, Maximum = 10, Value = _maxDistanceIctuKm };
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
                    Text = $"{GetAmenityIcon(amenity)} {amenity}",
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
                        chip.BackgroundColor = Color.FromArgb("#2563EB");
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
                TextColor = Color.FromArgb("#2563EB")
            };

            var applySheetBtn = new Button
            {
                Text = "Áp dụng bộ lọc",
                BackgroundColor = Color.FromArgb("#2563EB"),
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
            sheetHeader.Add(new Label
            {
                Text = "Bộ lọc phòng trọ nâng cao",
                FontSize = 17,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#0F172A"),
                VerticalOptions = LayoutOptions.Center
            }, 0, 0);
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

        private static string GetAmenityIcon(string amenity)
        {
            return amenity.Trim().ToLowerInvariant() switch
            {
                var s when s.Contains("điều hòa") => "❄️",
                var s when s.Contains("nóng lạnh") => "🚿",
                var s when s.Contains("máy giặt") => "🧺",
                var s when s.Contains("wifi") => "📶",
                var s when s.Contains("để xe") => "🛵",
                var s when s.Contains("gác") => "🪜",
                var s when s.Contains("giường") => "🛏️",
                var s when s.Contains("an ninh") => "🛡️",
                _ => "✨"
            };
        }

        private void SeedSampleRooms()
        {
            if (_allRooms.Count > 0)
            {
                return;
            }

            // Giữ nguyên số code / mã Id ban đầu (1, 2, 3, 4, 9, 10, 11, 12, 13)
            _allRooms.Add(new FilterableRoomItem
            {
                Id = "1",
                Title = "Khu trọ Quyết Thắng - Phòng ban công thoáng",
                Area = "Quyết Thắng, TP. Thái Nguyên",
                AddressDetail = "Số 18, Ngõ 142 đường Quyết Thắng, TP. Thái Nguyên",
                OwnerName = "Cô Lan",
                OwnerPhone = "0912345678",
                OwnerSince = "Hoạt động từ năm 2019",
                OwnerTransparencyNote = "Chủ nhà trực tiếp quản lý tại Quyết Thắng; niêm yết rõ giá phòng, công tơ điện 3.500đ/kWh, nước 70.000đ/người/tháng, cọc 1 tháng.",
                ReviewHighlight = "Khách thuê review: Phòng có ban công thoáng mát, chủ nhà hỗ trợ nhanh khi có sự cố.",
                Description = "Khu trọ yên tĩnh, có camera an ninh, giờ giấc tự do, gần chợ Quyết Thắng và khuôn viên ICTU.",
                PriceText = "2.400.000 đ/tháng",
                MonthlyPriceVnd = 2_400_000,
                AreaSquareMeters = 24,
                DistanceToIctuKm = 0.8,
                PageViews = 342,
                RoomType = "Phòng trọ",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Wifi", "Chỗ để xe" },
                PhotoSources = new List<string> { "real_qt_1.jpg", "real_qt_2.jpg", "detail_qt_room.jpg", "rev_qt_1.jpg", "room_real_1.jpg" },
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
                OwnerSince = "Hoạt động từ năm 2018",
                OwnerTransparencyNote = "Chủ nhà trực tiếp đứng tên cho thuê tại Tích Lương; chốt chỉ số điện/nước hàng tháng công khai, hợp đồng rõ ràng.",
                ReviewHighlight = "Khách thuê review: Căn hộ mini khép kín, khu để xe có mái che, môi trường sống ổn định.",
                Description = "Căn hộ mini khép kín, có thang bộ rộng, khu vực để xe riêng có mái che.",
                PriceText = "4.200.000 đ/tháng",
                MonthlyPriceVnd = 4_200_000,
                AreaSquareMeters = 35,
                DistanceToIctuKm = 1.2,
                PageViews = 218,
                RoomType = "Căn hộ mini",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Máy giặt", "Wifi" },
                PhotoSources = new List<string> { "real_tl_1.jpg", "real_tl_2.jpg", "detail_tl_living.jpg", "rev_tl_1.jpg", "room_real_2.jpg" },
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
                OwnerSince = "Hoạt động từ năm 2021",
                OwnerTransparencyNote = "Chủ đăng tại Gia Sàng; thông báo cụ thể tình trạng chưa duyệt ICTU để người thuê đối chiếu khi đến xem phòng thực tế.",
                ReviewHighlight = "Khách thuê review: Gác xép rộng rãi, hợp ở nhóm 2 sinh viên, giá thuê vừa phải.",
                Description = "Phòng sáng, gác xép gỗ chắc chắn, phù hợp nhóm 2 sinh viên muốn không gian học tập riêng.",
                PriceText = "2.800.000 đ/tháng",
                MonthlyPriceVnd = 2_800_000,
                AreaSquareMeters = 28,
                DistanceToIctuKm = 2.4,
                PageViews = 165,
                RoomType = "Phòng trọ",
                Amenities = new List<string> { "Nóng lạnh", "Wifi", "Chỗ để xe", "Gác xép" },
                PhotoSources = new List<string> { "real_gs_1.jpg", "detail_gs_loft.jpg", "rev_gs_1.jpg", "room_real_3.jpg", "real_qt_2.jpg" },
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
                OwnerSince = "Hoạt động từ năm 2020",
                OwnerTransparencyNote = "Chủ quản lý trực tiếp khu Studio Tân Thịnh; liệt kê rõ danh mục thiết bị bàn giao và mức phí sinh hoạt hàng tháng.",
                ReviewHighlight = "Khách thuê review: Phòng sạch sẽ, đầy đủ thiết bị cơ bản, thuận tiện đi lại quanh Tân Thịnh.",
                Description = "Không gian studio hiện đại, cửa sổ lớn đón gió, máy giặt riêng từng tầng.",
                PriceText = "3.600.000 đ/tháng",
                MonthlyPriceVnd = 3_600_000,
                AreaSquareMeters = 32,
                DistanceToIctuKm = 3.5,
                PageViews = 289,
                RoomType = "Studio",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Máy giặt", "Wifi", "Chỗ để xe" },
                PhotoSources = new List<string> { "real_tt_1.jpg", "detail_tt_studio.jpg", "rev_tt_1.jpg", "room_real_4.jpg", "real_sl_1.jpg" },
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
                OwnerSince = "Hoạt động từ năm 2017",
                OwnerTransparencyNote = "Chủ nhà tại Phú Xá; công khai mức giá theo đầu người, quy định sinh hoạt chung và tình trạng hiện hết phòng.",
                ReviewHighlight = "Khách thuê review: Gần tuyến xe buýt, sân phơi thoáng, phù hợp sinh viên cần tiết kiệm.",
                Description = "Phòng rộng rãi cho sinh viên, sân phơi thoáng mát, gần tuyến xe buýt đi học.",
                PriceText = "1.500.000 đ/tháng",
                MonthlyPriceVnd = 1_500_000,
                AreaSquareMeters = 40,
                DistanceToIctuKm = 1.9,
                PageViews = 134,
                RoomType = "Ở ghép",
                Amenities = new List<string> { "Wifi", "Chỗ để xe", "Máy giặt" },
                PhotoSources = new List<string> { "real_px_1.jpg", "detail_px_shared.jpg", "rev_px_1.jpg", "room_real_5.jpg", "real_tlap_1.jpg" },
                IsAvailable = false,
                IsIctuApproved = false,
                IctuApprovalNote = "Chưa duyệt ICTU — Cần đối chiếu thông tin chủ trọ"
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "10",
                Title = "Khu trọ Sinh Viên ICTU Gate - Phòng đôi có gác",
                Area = "Quyết Thắng, TP. Thái Nguyên",
                AddressDetail = "Số 07, đường vào cổng phụ ICTU, Quyết Thắng",
                OwnerName = "Cô Mai",
                OwnerPhone = "0916889900",
                OwnerSince = "Hoạt động từ năm 2019",
                OwnerTransparencyNote = "Chủ khu trọ sát cổng phụ ICTU; ghi nhận công tơ riêng từng phòng, niêm yết giá rõ ràng và hỗ trợ đăng ký tạm trú.",
                ReviewHighlight = "Khách thuê review: Rất gần ICTU, đi lại thuận tiện, cổng khóa an toàn.",
                Description = "Đi bộ vài phút tới giảng đường ICTU, cổng vân tay, bảo vệ 24/7, điện nước theo công tơ minh bạch.",
                PriceText = "2.900.000 đ/tháng",
                MonthlyPriceVnd = 2_900_000,
                AreaSquareMeters = 30,
                DistanceToIctuKm = 0.4,
                PageViews = 412,
                RoomType = "Phòng trọ",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Wifi", "Chỗ để xe", "Gác xép" },
                PhotoSources = new List<string> { "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg" },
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
                OwnerSince = "Hoạt động từ năm 2021",
                OwnerTransparencyNote = "Chủ quản lý khu Hoàng Gia Mini tại Tích Lương; cung cấp đầy đủ thông tin diện tích, giá thuê và phí dịch vụ chung trước khi ký hợp đồng.",
                ReviewHighlight = "Khách thuê review: Phòng sáng, khu bếp tách biệt, chỗ để xe máy thoải mái.",
                Description = "Thiết kế trẻ trung, khu bếp tách biệt, có máy giặt chung sân thượng và chỗ để xe rộng.",
                PriceText = "3.800.000 đ/tháng",
                MonthlyPriceVnd = 3_800_000,
                AreaSquareMeters = 34,
                DistanceToIctuKm = 1.5,
                PageViews = 256,
                RoomType = "Căn hộ mini",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Máy giặt", "Wifi", "Chỗ để xe" },
                PhotoSources = new List<string> { "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg" },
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
                OwnerSince = "Hoạt động từ năm 2018",
                OwnerTransparencyNote = "Chủ nhà ngõ 52 Tân Lập; trao đổi thẳng thắn về mức giá, thời hạn thuê và tình trạng chưa duyệt ICTU của tin đăng.",
                ReviewHighlight = "Khách thuê review: Phòng khép kín gọn gàng, mức giá tiết kiệm cho sinh viên.",
                Description = "Giá thuê tiết kiệm cho sinh viên, đường ô tô vào được, có sân để xe máy và mạng wifi ổn định.",
                PriceText = "1.900.000 đ/tháng",
                MonthlyPriceVnd = 1_900_000,
                AreaSquareMeters = 20,
                DistanceToIctuKm = 2.1,
                PageViews = 148,
                RoomType = "Phòng trọ",
                Amenities = new List<string> { "Nóng lạnh", "Wifi", "Chỗ để xe" },
                PhotoSources = new List<string> { "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg" },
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
                OwnerSince = "Hoạt động từ năm 2022",
                OwnerTransparencyNote = "Chủ quản lý tại Đồng Quang; cung cấp rõ thông tin đặt cọc, hóa đơn điện nước hàng tháng và lưu ý xác minh trực tiếp khi xem phòng.",
                ReviewHighlight = "Khách thuê review: Ban công đón nắng sáng, không gian gọn gàng, dễ bố trí đồ đạc.",
                Description = "Phòng studio sáng đẹp, có điều hòa, nóng lạnh, phù hợp ở 1-2 người, gần trung tâm mua sắm.",
                PriceText = "3.400.000 đ/tháng",
                MonthlyPriceVnd = 3_400_000,
                AreaSquareMeters = 29,
                DistanceToIctuKm = 2.8,
                PageViews = 197,
                RoomType = "Studio",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Wifi", "Chỗ để xe" },
                PhotoSources = new List<string> { "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg" },
                IsAvailable = true,
                IsIctuApproved = false,
                IctuApprovalNote = "Chưa duyệt ICTU — Vui lòng xác minh trực tiếp khi tới xem phòng"
            });

            // Khu trọ mới & phòng chung cư mini bổ sung (Id 14 - 17)
            _allRooms.Add(new FilterableRoomItem
            {
                Id = "14",
                Title = "Chung cư mini SkyView Quyết Thắng - 1 ngủ ban công",
                Area = "Quyết Thắng, TP. Thái Nguyên",
                AddressDetail = "Số 210 đường Quyết Thắng, gần cổng chính ICTU",
                OwnerName = "Anh Tuấn",
                OwnerPhone = "0919334455",
                OwnerSince = "Hoạt động từ năm 2022",
                OwnerTransparencyNote = "Chủ đầu tư và quản lý chung cư mini SkyView tại Quyết Thắng; niêm yết công khai giá thuê, phí sinh hoạt và quy trình bàn giao phòng.",
                ReviewHighlight = "Khách thuê review: Phòng mới, ban công thoáng, gần cổng chính ICTU.",
                Description = "Chung cư mini xây mới, khóa vân tay, cửa sổ rộng đón sáng, khu bếp nấu ăn riêng biệt.",
                PriceText = "3.900.000 đ/tháng",
                MonthlyPriceVnd = 3_900_000,
                AreaSquareMeters = 36,
                DistanceToIctuKm = 0.6,
                PageViews = 315,
                RoomType = "Căn hộ mini",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Máy giặt", "Wifi", "Chỗ để xe" },
                PhotoSources = new List<string> { "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg" },
                IsAvailable = true,
                IsIctuApproved = true,
                IctuApprovalNote = "Đã duyệt ICTU — Chung cư mini đạt chuẩn an toàn sinh viên"
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "15",
                Title = "Chung cư mini GreenHome Tích Lương - Full nội thất",
                Area = "Tích Lương, TP. Thái Nguyên",
                AddressDetail = "Số 78 ngõ Tích Lương, TP. Thái Nguyên",
                OwnerName = "Chị Hà",
                OwnerPhone = "0977665544",
                OwnerSince = "Hoạt động từ năm 2020",
                OwnerTransparencyNote = "Chủ quản lý chung cư mini GreenHome tại Tích Lương; kiểm kê rõ trang thiết bị phòng khi nhận và trả phòng, không phát sinh phụ phí ẩn.",
                ReviewHighlight = "Khách thuê review: Đầy đủ nội thất cơ bản, sạch sẽ, vào ở ngay.",
                Description = "Phòng chung cư mini đầy đủ giường đệm, tủ quần áo, điều hòa, bình nóng lạnh, dọn vào ở ngay.",
                PriceText = "4.100.000 đ/tháng",
                MonthlyPriceVnd = 4_100_000,
                AreaSquareMeters = 38,
                DistanceToIctuKm = 1.1,
                PageViews = 274,
                RoomType = "Căn hộ mini",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Máy giặt", "Wifi", "Chỗ để xe" },
                PhotoSources = new List<string> { "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg" },
                IsAvailable = true,
                IsIctuApproved = true,
                IctuApprovalNote = "Đã duyệt ICTU — Xác thực thông tin minh bạch"
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "16",
                Title = "Khu trọ mới Hưng Thịnh Gia Sàng - Phòng có gác",
                Area = "Gia Sàng, TP. Thái Nguyên",
                AddressDetail = "Số 19 ngõ Hưng Thịnh, Gia Sàng, TP. Thái Nguyên",
                OwnerName = "Bác Sơn",
                OwnerPhone = "0908443322",
                OwnerSince = "Hoạt động từ năm 2024",
                OwnerTransparencyNote = "Chủ khu trọ mới Hưng Thịnh tại Gia Sàng; thông tin rõ ràng về khu trọ mới hoàn thiện và trạng thái hồ sơ đang chờ duyệt ICTU.",
                ReviewHighlight = "Khách thuê review: Khu trọ mới sạch sẽ, sân để xe rộng, gần chợ.",
                Description = "Khu trọ mới hoàn thiện, gác xép thoáng mát, sân để xe rộng rãi, gần chợ và trạm xe buýt.",
                PriceText = "2.200.000 đ/tháng",
                MonthlyPriceVnd = 2_200_000,
                AreaSquareMeters = 26,
                DistanceToIctuKm = 2.2,
                PageViews = 152,
                RoomType = "Phòng trọ",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Wifi", "Chỗ để xe", "Gác xép" },
                PhotoSources = new List<string> { "real_gs_1.jpg", "detail_gs_loft.jpg", "rev_gs_1.jpg", "room_real_3.jpg", "real_qt_2.jpg" },
                IsAvailable = true,
                IsIctuApproved = false,
                IctuApprovalNote = "Chưa duyệt ICTU — Đang chờ kiểm duyệt hồ sơ khu trọ mới"
            });

            _allRooms.Add(new FilterableRoomItem
            {
                Id = "17",
                Title = "Chung cư mini SunLight Tân Thịnh - Ban công rộng",
                Area = "Tân Thịnh, TP. Thái Nguyên",
                AddressDetail = "Số 54 đường Tân Thịnh, TP. Thái Nguyên",
                OwnerName = "Anh Phong",
                OwnerPhone = "0936998811",
                OwnerSince = "Hoạt động từ năm 2023",
                OwnerTransparencyNote = "Chủ quản lý chung cư mini SunLight tại Tân Thịnh; công khai giá thuê, điện nước theo công tơ và khuyến khích khách thuê xem phòng trực tiếp.",
                ReviewHighlight = "Khách thuê review: Cửa sổ đón nắng, không gian thoáng, khu vực dân cư ổn định.",
                Description = "Phòng chung cư mini sáng thoáng, ban công phơi đồ riêng, camera giám sát 24/7.",
                PriceText = "3.500.000 đ/tháng",
                MonthlyPriceVnd = 3_500_000,
                AreaSquareMeters = 33,
                DistanceToIctuKm = 2.6,
                PageViews = 183,
                RoomType = "Căn hộ mini",
                Amenities = new List<string> { "Điều hòa", "Nóng lạnh", "Wifi", "Chỗ để xe" },
                PhotoSources = new List<string> { "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg", "real_qt_1.jpg" },
                IsAvailable = true,
                IsIctuApproved = false,
                IctuApprovalNote = "Chưa duyệt ICTU — Vui lòng kiểm tra thông tin khi đặt cọc"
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
                    BackgroundColor = Color.FromArgb("#EFF6FF"),
                    Stroke = Color.FromArgb("#BFDBFE"),
                    StrokeShape = new RoundRectangle { CornerRadius = 14 },
                    Padding = new Thickness(10, 4)
                };

                var row = new HorizontalStackLayout { Spacing = 6 };
                row.Add(new Label
                {
                    Text = item.Label,
                    FontSize = 12,
                    TextColor = Color.FromArgb("#1D4ED8"),
                    VerticalOptions = LayoutOptions.Center
                });

                var removeBtn = new Label
                {
                    Text = "✕",
                    FontSize = 12,
                    FontAttributes = FontAttributes.Bold,
                    TextColor = Color.FromArgb("#2563EB"),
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
                    StrokeShape = new RoundRectangle { CornerRadius = 16 },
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
            string mainPhoto = room.PhotoSources.FirstOrDefault() ?? "real_qt_1.jpg";

            var coverImage = new Image
            {
                Source = mainPhoto,
                Aspect = Aspect.AspectFill,
                HeightRequest = 175
            };

            var ictuBadge = new Border
            {
                BackgroundColor = room.IsIctuApproved ? Color.FromArgb("#ECFDF5") : Color.FromArgb("#FFFBEB"),
                Stroke = room.IsIctuApproved ? Color.FromArgb("#6EE7B7") : Color.FromArgb("#FCD34D"),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 10 },
                Padding = new Thickness(10, 4)
            };
            ictuBadge.Content = new Label
            {
                Text = room.IsIctuApproved ? "Đã duyệt ICTU" : "Chưa duyệt ICTU",
                FontSize = 11,
                FontAttributes = FontAttributes.Bold,
                TextColor = room.IsIctuApproved ? Color.FromArgb("#047857") : Color.FromArgb("#B45309")
            };

            var vacancyBadge = new Border
            {
                BackgroundColor = HasVacancy(room) ? Color.FromArgb("#F0FDF4") : Color.FromArgb("#FEF2F2"),
                StrokeThickness = 0,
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

            var viewsBadge = new Border
            {
                BackgroundColor = Color.FromArgb("#F1F5F9"),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 10 },
                Padding = new Thickness(10, 4)
            };
            viewsBadge.Content = new Label
            {
                Text = $"👁 {room.PageViews} lượt xem",
                FontSize = 11,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#475569")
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
                FontSize = 16,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#2563EB")
            };

            var metaLabel = new Label
            {
                Text = $"Cách ICTU {room.DistanceToIctuKm:0.0} km • {room.AreaSquareMeters:0} m² • Chủ đăng: {room.OwnerName}",
                FontSize = 13,
                TextColor = Color.FromArgb("#475569")
            };

            var reviewLabel = new Label
            {
                Text = room.ReviewHighlight,
                FontSize = 12,
                TextColor = Color.FromArgb("#334155")
            };

            var amenityText = room.Amenities.Count > 0
                ? string.Join("  •  ", room.Amenities.Select(a => $"{GetAmenityIcon(a)} {a}"))
                : "✨ Cơ bản";
            var detailLabel = new Label
            {
                Text = amenityText,
                FontSize = 12,
                TextColor = Color.FromArgb("#64748B")
            };

            var viewDetailBtn = new Button
            {
                Text = "Xem chi tiết & 360°",
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                BackgroundColor = Color.FromArgb("#2563EB"),
                TextColor = Colors.White,
                CornerRadius = 10,
                Padding = new Thickness(14, 6)
            };
            viewDetailBtn.Clicked += async (_, _) => await OpenRoomDetailAsync(room);

            var saveBtn = new Button
            {
                Text = room.IsSaved ? "♥ Đã lưu" : "♡ Lưu",
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                BackgroundColor = room.IsSaved ? Color.FromArgb("#EFF6FF") : Color.FromArgb("#F1F5F9"),
                TextColor = room.IsSaved ? Color.FromArgb("#2563EB") : Color.FromArgb("#334155"),
                CornerRadius = 10,
                Padding = new Thickness(12, 6)
            };
            saveBtn.Clicked += (_, _) =>
            {
                room.IsSaved = !room.IsSaved;
                RefreshRoomList();
            };

            var cardBorder = new Border
            {
                StrokeShape = new RoundRectangle { CornerRadius = 18 },
                Stroke = Color.FromArgb("#E2E8F0"),
                StrokeThickness = 1,
                BackgroundColor = Colors.White,
                Padding = new Thickness(0),
                Content = new VerticalStackLayout
                {
                    Spacing = 0,
                    Children =
                    {
                        coverImage,
                        new VerticalStackLayout
                        {
                            Padding = new Thickness(14),
                            Spacing = 6,
                            Children =
                            {
                                new HorizontalStackLayout
                                {
                                    Spacing = 8,
                                    Children = { ictuBadge, vacancyBadge, viewsBadge }
                                },
                                titleLabel,
                                priceLabel,
                                metaLabel,
                                reviewLabel,
                                detailLabel,
                                new HorizontalStackLayout
                                {
                                    Spacing = 8,
                                    Margin = new Thickness(0, 4, 0, 0),
                                    Children = { viewDetailBtn, saveBtn }
                                }
                            }
                        }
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
            room.PageViews += 1;
            try
            {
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
                // Fallback bên dưới
            }

            await DisplayAlertAsync(room.Title, $"{room.PriceText} • {room.AddressDetail}", "Đóng");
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