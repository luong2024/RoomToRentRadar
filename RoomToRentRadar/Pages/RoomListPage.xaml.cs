using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using RoomToRentRadar.Models;
using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class RoomListPage : ContentPage
{
    private readonly RoomFilterPageModel _filterVm;
    private string _searchKeyword = string.Empty;

    public RoomListPage()
    {
        InitializeComponent();

        var sampleRooms = new List<FilterableRoomItem>
        {
            new("1",
                "Phòng khép kín ban công thoáng sát cổng chính ICTU",
                "Ngõ 12 Đường Z115, Quyết Thắng, Thái Nguyên",
                "https://images.unsplash.com/photo-1522708323590-d24dbb6b0267?auto=format&fit=crop&w=900&q=80",
                21.586120, 105.805410,
                1_500_000m, 0.3, 22, "Phòng khép kín", true,
                "✓ ICTU ĐÃ DUYỆT",
                "⚡ Điện: 3.500đ/kWh · 💧 Nước: 70.000đ/người/tháng · 🌐 Wi-Fi miễn phí",
                4.8, 38,
                "Phòng thoáng nắng • Nóng lạnh & Wi-Fi mạnh • Gần cổng ICTU",
                new() { "Wi-Fi", "Nóng lạnh", "Ban công" },
                new()
                {
                    new("Nguyễn Minh Tuấn", "SV K20 CNTT", 5.0, true, "🌟⚡ Tiền điện tính đúng công tơ riêng từng phòng, mùa hè bật quạt + tủ lạnh chỉ hết ~140k/tháng.", "2 ngày trước"),
                    new("Lê Thu Hà", "SV K21 Kinh tế", 3.5, false, "⚠️🔊 Giờ tan học buổi chiều ngõ hơi đông xe, cần dắt xe gọn khi ra cổng.", "1 tuần trước")
                }),

            new("2",
                "Chung cư mini Green Home đầy đủ điều hòa, máy giặt",
                "Số 45 Đường Z115, Tân Thịnh, Thái Nguyên",
                "https://images.unsplash.com/photo-1502672260266-1c1ef2d93688?auto=format&fit=crop&w=900&q=80",
                21.588450, 105.808120,
                2_600_000m, 0.8, 30, "Chung cư mini", true,
                "✓ ICTU ĐÃ DUYỆT",
                "⚡ Điện: 3.800đ/kWh · 💧 Nước máy: 22.000đ/m³ · 🧹 Phí vệ sinh & thang máy: 50.000đ/phòng",
                4.7, 52,
                "Thang máy & khóa vân tay • Vệ sinh hành lang định kỳ • Hầm để xe",
                new() { "Wi-Fi", "Điều hòa", "Nóng lạnh", "Máy giặt" },
                new()
                {
                    new("Trần Hoàng Nam", "SV K19 Kỹ thuật phần mềm", 5.0, true, "🌟💧 Nước máy sạch khỏe 24/24, chốt chỉ số điện nước qua app cuối tháng rất minh bạch.", "3 ngày trước"),
                    new("Phạm Ngọc Ánh", "SV K20 Truyền thông", 3.2, false, "⚠️💸 Giá điện 3.800đ/số nên tháng nào bật điều hòa liên tục hóa đơn hơi cao.", "2 tuần trước")
                }),

            new("3",
                "Phòng trọ sinh viên giá rẻ khu Quyết Thắng an ninh tốt",
                "Xóm Gò Móc, Quyết Thắng, Thái Nguyên",
                "https://images.unsplash.com/photo-1598928506311-c55ded91a20c?auto=format&fit=crop&w=900&q=80",
                21.583910, 105.802760,
                1_250_000m, 0.5, 20, "Phòng trọ", true,
                "✓ ICTU ĐÃ DUYỆT",
                "⚡ Điện: 3.300đ/kWh · 💧 Nước: 60.000đ/người/tháng · 🛵 Gửi xe miễn phí",
                4.4, 27,
                "Không chung chủ • Giờ giấc tự do • Giá tiết kiệm cho sinh viên",
                new() { "Wi-Fi", "Chỗ để xe" },
                new()
                {
                    new("Đỗ Văn Hùng", "SV K21 Tự động hóa", 4.7, true, "🌟💰 Giá điện 3.300đ/kWh rẻ nhất quanh cổng trường, tổng chi phí cả tháng chưa tới 1.5tr.", "5 ngày trước"),
                    new("Vũ Thị Mai", "SV K20 Kế toán", 3.0, false, "⚠️🌧️ Mưa lớn đoạn đầu ngõ hơi đọng nước nhẹ, nên đi chậm qua khúc cua.", "3 tuần trước")
                }),

            new("4",
                "Phòng khép kín gác xép cao rộng rãi gần chợ Z115",
                "Ngõ 88 Đường Z115, Quyết Thắng, Thái Nguyên",
                "https://images.unsplash.com/photo-1560448204-e02f11c3d0e2?auto=format&fit=crop&w=900&q=80",
                21.587290, 105.806890,
                1_750_000m, 0.4, 26, "Phòng khép kín", true,
                "✓ ICTU ĐÃ DUYỆT",
                "⚡ Điện: 3.500đ/kWh · 💧 Nước: 20.000đ/m³ · 🌐 Internet tốc độ cao: 50.000đ/phòng",
                4.6, 41,
                "Gác xép đứng thẳng • Gần chợ sinh viên • Không gian nấu ăn riêng",
                new() { "Wi-Fi", "Nóng lạnh", "Gác xép" },
                new()
                {
                    new("Hoàng Gia Bảo", "SV K19 An toàn thông tin", 4.9, true, "🌟🏠 Gác xép cao thoáng, ở ghép 2 người chia tiền phòng + điện nước rất nhẹ.", "4 ngày trước"),
                    new("Ngô Quỳnh Trang", "SV K21 Quản trị", 3.4, false, "⚠️📶 Wi-Fi buổi tối giờ cao điểm tầng 3 đôi lúc hơi chập chờn.", "1 tháng trước")
                }),

            new("5",
                "Chung cư mini Sunrise Studio nội thất mới 100%",
                "Ngõ 102 Đường Z115, Tân Thịnh, Thái Nguyên",
                "https://images.unsplash.com/photo-1505693416388-ac5ce068fe85?auto=format&fit=crop&w=900&q=80",
                21.590110, 105.809540,
                2_900_000m, 1.1, 32, "Chung cư mini", true,
                "✓ ICTU ĐÃ DUYỆT",
                "⚡ Điện: 3.800đ/kWh · 💧 Nước: 25.000đ/m³ · 🧺 Máy giặt chung miễn phí",
                4.5, 33,
                "Full nội thất giường tủ • PCCC đầy đủ • Không gian hiện đại",
                new() { "Wi-Fi", "Điều hòa", "Nóng lạnh", "Nội thất" },
                new()
                {
                    new("Bùi Quang Huy", "SV K18 CNTT", 4.8, true, "🌟🛋️ Nội thất mới tinh, máy giặt sấy dùng chung không thu thêm phí nên tiết kiệm nhiều.", "6 ngày trước"),
                    new("Đinh Thảo Vy", "SV K20 Thương mại điện tử", 3.3, false, "⚠️🛵 Khu để xe tầng 1 hơi hẹp nếu cuối tuần có bạn bè đến chơi.", "2 tuần trước")
                }),

            new("6",
                "Chung cư mini Hoàng Gia đường Quang Trung (Ngoài khu ICTU)",
                "Số 214 Đường Quang Trung, P. Quang Trung, TP. Thái Nguyên",
                "https://images.unsplash.com/photo-1493809842364-78817add7ffb?auto=format&fit=crop&w=900&q=80",
                21.594820, 105.826410,
                2_750_000m, 3.2, 34, "Chung cư mini", false,
                "⏳ CHƯA DUYỆT · KHÔNG THUỘC ICTU",
                "⚡ Điện: 4.000đ/kWh · 💧 Nước: 85.000đ/người · 🅿️ Phí dịch vụ & gửi xe: 100.000đ/tháng",
                4.3, 18,
                "Khu dân cư trung tâm • Gần siêu thị & bến xe • Tự thỏa thuận hợp đồng với chủ nhà",
                new() { "Wi-Fi", "Điều hòa", "Nóng lạnh", "Nội thất" },
                new()
                {
                    new("Nguyễn Hải Đăng", "Người đi làm & SV năm cuối", 4.6, true, "🌟🏙️ Phòng rộng như căn hộ mini, gần trung tâm thương mại nên sinh hoạt rất tiện.", "3 ngày trước"),
                    new("Trịnh Lan Phương", "SV K20 CNTT", 3.1, false, "⚠️📋 Chưa thuộc danh sách ICTU kiểm duyệt nên cần đọc kỹ hợp đồng cọc và giá điện 4.000đ/số trước khi ký.", "1 tuần trước")
                }),

            new("7",
                "Phòng khép kín độc lập khu vực Phan Đình Phùng (Cách ICTU 4.1 km)",
                "Ngõ 56 Đường Phan Đình Phùng, P. Phan Đình Phùng, TP. Thái Nguyên",
                "https://images.unsplash.com/photo-1513694203232-719a280e022f?auto=format&fit=crop&w=900&q=80",
                21.592150, 105.834220,
                1_850_000m, 4.1, 25, "Phòng khép kín", false,
                "⏳ CHƯA DUYỆT · NGOÀI BỘ PHẬN ICTU",
                "⚡ Điện giá dân tự chia công tơ (~3.200đ/kWh) · 💧 Nước máy: 20.000đ/m³",
                4.2, 14,
                "Khu phố sầm uất • Phù hợp sinh viên đi làm thêm buổi tối • Không chung chủ",
                new() { "Wi-Fi", "Nóng lạnh", "Ban công" },
                new()
                {
                    new("Vũ Hoàng Long", "SV K19 Điện tử", 4.5, true, "🌟⚡ Tiền điện chia theo bậc thang nhà nước nên cuối tháng rẻ hơn nhiều dãy trọ kinh doanh.", "5 ngày trước"),
                    new("Lê Bảo Ngọc", "SV K21 Kế toán", 3.0, false, "⚠️🛵 Cách trường hơn 4km, sáng 7h học tiết 1 phải đi sớm tránh tắc đường trục chính.", "2 tuần trước")
                }),

            new("8",
                "Dãy trọ giá mềm khu Tích Lương – Gang Thép (Ngoài khu vực ICTU)",
                "Tổ 14, Phường Tích Lương, TP. Thái Nguyên",
                "https://images.unsplash.com/photo-1536376072261-38c75010e6c9?auto=format&fit=crop&w=900&q=80",
                21.556400, 105.821900,
                1_150_000m, 4.8, 22, "Phòng trọ", false,
                "⏳ CHƯA DUYỆT · KHÔNG THUỘC ICTU",
                "⚡ Điện: 3.500đ/kWh · 💧 Nước giếng khoan lọc + nước máy: 50.000đ/người",
                4.0, 11,
                "Giá thuê cực rẻ • Sân phơi rộng thoáng • Khu dân cư lâu năm",
                new() { "Wi-Fi", "Chỗ để xe" },
                new()
                {
                    new("Đặng Quốc Việt", "SV K20 Cơ khí", 4.4, true, "🌟💵 Giá phòng chỉ 1.150.000đ/tháng, phù hợp bạn nào muốn tiết kiệm tối đa chi phí.", "1 tuần trước"),
                    new("Hoàng Thị Yến", "SV K21 Kinh tế", 2.9, false, "⚠️📍 Chưa được nhà trường xác thực và ở khá xa ICTU, phù hợp với bạn có xe máy riêng.", "3 tuần trước")
                }),

            new("9",
                "Phòng khép kín mới xây ngõ Đồng Quang (Chưa qua kiểm duyệt ICTU)",
                "Ngõ 19 Đường Đồng Quang, P. Đồng Quang, TP. Thái Nguyên",
                "https://images.unsplash.com/photo-1554995207-c18c203602cb?auto=format&fit=crop&w=900&q=80",
                21.584200, 105.825600,
                1_650_000m, 2.7, 24, "Phòng khép kín", false,
                "⏳ CHƯA DUYỆT · NGOÀI BỘ PHẬN ICTU",
                "⚡ Điện: 3.700đ/kWh · 💧 Nước máy: 22.000đ/m³ · 🌐 Wi-Fi: 60.000đ/phòng",
                4.4, 16,
                "Gạch ốp sạch sẽ • Cửa sổ thoáng • Gần khu ẩm thực Đồng Quang",
                new() { "Wi-Fi", "Nóng lạnh", "Điều hòa" },
                new()
                {
                    new("Phạm Minh Đức", "SV K20 CNTT", 4.7, true, "🌟✨ Phòng mới xây sạch sẽ, nhà vệ sinh thiết bị mới dùng rất thích.", "4 ngày trước"),
                    new("Nguyễn Thu Uyên", "SV K21 Truyền thông", 3.3, false, "⚠️💧 Tháng đầu mới bàn giao nên cần kiểm tra kỹ đồng hồ nước trước khi nhận phòng.", "2 tuần trước")
                }),

            new("10",
                "Chung cư mini GreenView khu vực Thịnh Đán mở rộng",
                "Tổ 11, Phường Thịnh Đán, TP. Thái Nguyên",
                "https://images.unsplash.com/photo-1484154218962-a197022b5858?auto=format&fit=crop&w=900&q=80",
                21.577850, 105.818900,
                2_350_000m, 2.4, 29, "Chung cư mini", false,
                "⏳ CHƯA DUYỆT · KHÔNG THUỘC ICTU",
                "⚡ Điện: 3.800đ/kWh · 💧 Nước: 75.000đ/người · 🧹 Vệ sinh & rác: 30.000đ/tháng",
                4.5, 21,
                "Ban công hướng công viên • Có bếp từ âm • An ninh khóa vân tay",
                new() { "Wi-Fi", "Điều hòa", "Nóng lạnh", "Ban công" },
                new()
                {
                    new("Trần Gia Hân", "SV K19 Thương mại", 4.8, true, "🌟🌿 View thoáng mát, buổi chiều mở cửa ban công gió lùa không cần bật điều hòa.", "6 ngày trước"),
                    new("Lý Văn Thành", "SV K20 Hệ thống thông tin", 3.4, false, "⚠️🔌 Tin đăng tự do chưa thuộc bộ phận quản lý sinh viên ICTU, nên hẹn xem trực tiếp ban ngày.", "3 tuần trước")
                }),

            new("11",
                "Phòng trọ sinh viên ngõ Việt Bắc – Quang Trung (Xa ICTU 3.6 km)",
                "Ngõ 32 Đường Việt Bắc, P. Quang Trung, TP. Thái Nguyên",
                "https://images.unsplash.com/photo-1540518614846-7eded433c457?auto=format&fit=crop&w=900&q=80",
                21.596300, 105.829750,
                1_350_000m, 3.6, 21, "Phòng trọ", false,
                "⏳ CHƯA DUYỆT · NGOÀI KHU VỰC ICTU",
                "⚡ Điện: 3.500đ/kWh · 💧 Nước: 65.000đ/người · 🌐 Miễn phí Wi-Fi & rác",
                4.1, 12,
                "Gần tuyến xe buýt • Chợ dân sinh ngay đầu ngõ • Chủ nhà ở riêng",
                new() { "Wi-Fi", "Chỗ để xe" },
                new()
                {
                    new("Mai Anh Tuấn", "SV K21 Tự động hóa", 4.3, true, "🌟🚌 Có tuyến xe buýt chạy qua gần đầu ngõ nên hôm nào mưa không phải đi xe máy.", "1 tuần trước"),
                    new("Đào Ngọc Linh", "SV K20 Kế toán", 3.0, false, "⚠️⚡ Mùa hè dùng nhiều thiết bị cùng lúc aptomat tổng đôi khi nhảy nếu bật bếp từ công suất lớn.", "1 tháng trước")
                })
        };

        _filterVm = new RoomFilterPageModel(sampleRooms);
        BindingContext = _filterVm;
        FilterSheet.BindingContext = _filterVm;

        _filterVm.FiltersApplied += _ => RenderRooms(_filterVm.FilteredRooms);
        _filterVm.ApplyFiltersCommand.Execute(null);
    }

    private void OnOpenFilterClicked(object? sender, EventArgs e) => FilterSheet.Open();

    private async void OnBackClicked(object? sender, EventArgs e)
    {
        if (FilterSheet.IsVisible)
        {
            FilterSheet.Close();
            return;
        }

        if (!string.IsNullOrWhiteSpace(KeywordSearchBar.Text))
        {
            KeywordSearchBar.Text = string.Empty;
            _searchKeyword = string.Empty;
            RenderRooms(_filterVm.FilteredRooms);
            return;
        }

        if (_filterVm.HasActiveFilters)
        {
            _filterVm.ResetFiltersCommand.Execute(null);
            return;
        }

        if (Shell.Current?.Navigation?.NavigationStack?.Count > 1)
            await Shell.Current.GoToAsync("..");
        else
            await MainScrollView.ScrollToAsync(0, 0, true);
    }

    private async void OnScrollToTopClicked(object? sender, EventArgs e)
    {
        await MainScrollView.ScrollToAsync(0, 0, true);
    }

    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    {
        _searchKeyword = e.NewTextValue?.Trim() ?? string.Empty;
        RenderRooms(_filterVm.FilteredRooms);
    }

    private async Task OpenMapDirectionsAsync(FilterableRoomItem room)
    {
        try
        {
            await Launcher.Default.OpenAsync(room.DirectionsUrl);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Không mở được bản đồ", $"Liên kết chỉ đường: {room.DirectionsUrl}\nChi tiết: {ex.Message}", "OK");
        }
    }

    private void RenderRooms(IEnumerable<FilterableRoomItem> rooms)
    {
        RoomsContainer.Children.Clear();

        var query = _searchKeyword;
        var visibleRooms = string.IsNullOrWhiteSpace(query)
            ? rooms.ToList()
            : rooms.Where(r =>
                r.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                r.Address.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                r.RoomType.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                r.UtilityPricingNote.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                r.ApprovalBadgeText.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        int count = 0;

        foreach (var item in visibleRooms)
        {
            count++;
            var card = new Border
            {
                BackgroundColor = Colors.White,
                Stroke = item.IsVerified ? Color.FromArgb("#C7D2FE") : Color.FromArgb("#FDE68A"),
                StrokeThickness = 1.5,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 20 },
                Padding = 16
            };

            var stack = new VerticalStackLayout { Spacing = 11 };

            var imageFrame = new Border
            {
                HeightRequest = 185,
                BackgroundColor = Color.FromArgb("#E2E8F0"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 }
            };

            var imageOverlayGrid = new Grid();
            imageOverlayGrid.Children.Add(new Image
            {
                Source = item.ImageUrl,
                Aspect = Aspect.AspectFill,
                HeightRequest = 185
            });

            var topPhotoBar = new Grid
            {
                Padding = 10,
                VerticalOptions = LayoutOptions.Start,
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
            };

            var approvalPill = new Border
            {
                BackgroundColor = item.IsVerified ? Color.FromArgb("#1D4ED8") : Color.FromArgb("#D97706"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 9 },
                Padding = new Thickness(10, 5),
                HorizontalOptions = LayoutOptions.Start
            };
            approvalPill.Content = new Label
            {
                Text = item.ApprovalBadgeText,
                TextColor = Colors.White,
                FontSize = 11,
                FontAttributes = FontAttributes.Bold
            };

            var distancePill = new Border
            {
                BackgroundColor = Color.FromArgb("#CC0F172A"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 9 },
                Padding = new Thickness(10, 5)
            };
            distancePill.Content = new Label
            {
                Text = $"📍 {item.DistanceKm:0.#} km tới ICTU",
                TextColor = Colors.White,
                FontSize = 11,
                FontAttributes = FontAttributes.Bold
            };

            topPhotoBar.Add(approvalPill, 0, 0);
            topPhotoBar.Add(distancePill, 1, 0);
            imageOverlayGrid.Children.Add(topPhotoBar);
            imageFrame.Content = imageOverlayGrid;
            stack.Children.Add(imageFrame);

            var titleGrid = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                ColumnSpacing = 10
            };

            titleGrid.Add(new Label
            {
                Text = item.Title,
                FontSize = 17,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#0F172A")
            }, 0, 0);

            var ratingBadge = new Border
            {
                BackgroundColor = Color.FromArgb("#FEF3C7"),
                Stroke = Color.FromArgb("#FCD34D"),
                StrokeThickness = 1,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
                Padding = new Thickness(10, 4),
                VerticalOptions = LayoutOptions.Start
            };
            ratingBadge.Content = new Label
            {
                Text = $"⭐ {item.Rating:0.0} ({item.ReviewCount})",
                TextColor = Color.FromArgb("#B45309"),
                FontSize = 12,
                FontAttributes = FontAttributes.Bold
            };
            titleGrid.Add(ratingBadge, 1, 0);
            stack.Children.Add(titleGrid);

            stack.Children.Add(new Label
            {
                Text = $"📌 {item.Address}",
                FontSize = 12,
                TextColor = Color.FromArgb("#475569")
            });

            var utilityBanner = new Border
            {
                BackgroundColor = Color.FromArgb("#EFF6FF"),
                Stroke = Color.FromArgb("#BFDBFE"),
                StrokeThickness = 1,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 11 },
                Padding = new Thickness(11, 7)
            };
            utilityBanner.Content = new Label
            {
                Text = item.UtilityPricingNote,
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#1E40AF")
            };
            stack.Children.Add(utilityBanner);

            var geoGrid = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                ColumnSpacing = 10
            };

            var coordBox = new Border
            {
                BackgroundColor = Color.FromArgb("#F8FAFC"),
                Stroke = Color.FromArgb("#E2E8F0"),
                StrokeThickness = 1,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
                Padding = new Thickness(10, 6)
            };
            coordBox.Content = new Label
            {
                Text = $"🌐 Vĩ độ: {item.Latitude:0.000000} · Kinh độ: {item.Longitude:0.000000}",
                FontSize = 11,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#334155"),
                VerticalOptions = LayoutOptions.Center
            };

            var directionsBtn = new Button
            {
                Text = "🧭 Chỉ đường Map",
                BackgroundColor = Color.FromArgb("#4F46E5"),
                TextColor = Colors.White,
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                CornerRadius = 10,
                Padding = new Thickness(12, 6),
                HeightRequest = 34
            };
            var targetRoom = item;
            directionsBtn.Clicked += async (_, _) => await OpenMapDirectionsAsync(targetRoom);

            geoGrid.Add(coordBox, 0, 0);
            geoGrid.Add(directionsBtn, 1, 0);
            stack.Children.Add(geoGrid);

            var serviceBanner = new Border
            {
                BackgroundColor = Color.FromArgb("#F5F3FF"),
                Stroke = Color.FromArgb("#DDD6FE"),
                StrokeThickness = 1,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
                Padding = new Thickness(10, 6)
            };
            serviceBanner.Content = new Label
            {
                Text = $"✨ Chất lượng & dịch vụ: {item.ServiceHighlight}",
                FontSize = 12,
                TextColor = Color.FromArgb("#5B21B6"),
                FontAttributes = FontAttributes.Bold
            };
            stack.Children.Add(serviceBanner);

            if (item.Reviews.Count > 0)
            {
                var reviewSection = new VerticalStackLayout { Spacing = 8 };
                foreach (var rev in item.Reviews)
                {
                    reviewSection.Children.Add(BuildSingleReviewView(rev));
                }
                stack.Children.Add(reviewSection);
            }

            var footer = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) },
                ColumnSpacing = 8
            };
            footer.Add(new Label
            {
                Text = $"{item.Price:N0} đ /tháng",
                FontSize = 16,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#4F46E5"),
                VerticalOptions = LayoutOptions.Center
            }, 0, 0);

            var areaTag = new Border
            {
                BackgroundColor = Color.FromArgb("#F1F5F9"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
                Padding = new Thickness(10, 5)
            };
            areaTag.Content = new Label { Text = $"{item.AreaM2:0} m²", FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F172A") };
            footer.Add(areaTag, 1, 0);

            var typeTag = new Border
            {
                BackgroundColor = Color.FromArgb("#EEF2FF"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
                Padding = new Thickness(10, 5)
            };
            typeTag.Content = new Label { Text = item.RoomType, FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#4338CA") };
            footer.Add(typeTag, 2, 0);

            stack.Children.Add(footer);
            card.Content = stack;
            RoomsContainer.Children.Add(card);
        }

        ResultSummaryLabel.Text = $"Hiển thị {count} phòng trọ & chung cư mini (gồm cả khu ICTU & khu vực mở rộng)";
    }

    private static View BuildSingleReviewView(RoomReviewItem review)
    {
        var bgColor = review.IsPositive ? Color.FromArgb("#F0FDF4") : Color.FromArgb("#FFF7ED");
        var borderColor = review.IsPositive ? Color.FromArgb("#BBF7D0") : Color.FromArgb("#FED7AA");
        var tagText = review.IsPositive ? "Tích cực" : "Cần lưu ý";
        var tagColor = review.IsPositive ? Color.FromArgb("#15803D") : Color.FromArgb("#C2410C");

        var box = new Border
        {
            BackgroundColor = bgColor,
            Stroke = borderColor,
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            Padding = 11
        };

        var container = new VerticalStackLayout { Spacing = 4 };

        var header = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        header.Add(new Label
        {
            Text = $"{review.Icon} {review.AuthorName} • {review.AuthorRole}",
            FontSize = 12,
            FontAttributes = FontAttributes.Bold,
            TextColor = Color.FromArgb("#0F172A")
        }, 0, 0);

        header.Add(new Label
        {
            Text = $"[{tagText}] ⭐ {review.Rating:0.0} · {review.CreatedAt}",
            FontSize = 11,
            FontAttributes = FontAttributes.Bold,
            TextColor = tagColor
        }, 1, 0);

        container.Add(header);
        container.Add(new Label
        {
            Text = review.Comment,
            FontSize = 12,
            TextColor = Color.FromArgb("#334155")
        });

        box.Content = container;
        return box;
    }
}
