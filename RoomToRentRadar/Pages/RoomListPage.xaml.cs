using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using RoomToRentRadar.Models;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;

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

            // --- 4 PHÒNG TƯƠNG TỰ BỔ SUNG ---
            new("7",
                "Phòng khép kín cửa sổ lớn hướng vườn gần ICTU",
                "Ngõ 28 Đường Z115, Quyết Thắng, Thái Nguyên",
                "https://images.unsplash.com/photo-1513694203232-719a280e022f?auto=format&fit=crop&w=900&q=80",
                21.586750, 105.806120,
                1_550_000m, 0.4, 23, "Phòng khép kín", true,
                "✓ ICTU ĐÃ DUYỆT",
                "⚡ Điện: 3.500đ/kWh · 💧 Nước: 65.000đ/người/tháng · 🌐 Wi-Fi miễn phí",
                4.8, 31,
                "Khung cửa kính đón sáng • Sân phơi tách biệt • Yên tĩnh dễ học tập",
                new() { "Wi-Fi", "Nóng lạnh", "Ban công" },
                new()
                {
                    new("Trần Gia Bảo", "SV K20 CNTT", 4.9, true, "🌟☀️ Phòng sáng sủa suốt ngày, ít phải bật đèn ban ngày, gần trường rất tiện.", "4 ngày trước"),
                    new("Đỗ Khánh Vy", "SV K21 Kinh tế", 3.4, false, "⚠️🛵 Chỗ để xe máy buổi trưa hơi sát nhau nếu tất cả cùng về cùng lúc.", "2 tuần trước")
                }),

            new("8",
                "Phòng trọ sinh viên thoáng mát ngõ Gò Móc 2",
                "Ngõ 6 Xóm Gò Móc, Quyết Thắng, Thái Nguyên",
                "https://images.unsplash.com/photo-1536376072261-38c75010e6c9?auto=format&fit=crop&w=900&q=80",
                21.584420, 105.803410,
                1_300_000m, 0.6, 21, "Phòng trọ", true,
                "✓ ICTU ĐÃ DUYỆT",
                "⚡ Điện: 3.300đ/kWh · 💧 Nước: 60.000đ/người/tháng · 🛵 Gửi xe miễn phí",
                4.5, 24,
                "Chi phí tiết kiệm • Không chung chủ • Gần quán ăn sinh viên",
                new() { "Wi-Fi", "Chỗ để xe" },
                new()
                {
                    new("Lê Quang Minh", "SV K21 Tự động hóa", 4.7, true, "🌟💰 Giá thuê và điện nước đều dễ chịu, hợp cho sinh viên ở 1-2 người.", "5 ngày trước"),
                    new("Phạm Thu Trang", "SV K20 Kế toán", 3.2, false, "⚠️🌧️ Khi mưa lớn kéo dài nên che chắn đồ phơi ở sân chung.", "3 tuần trước")
                }),

            new("9",
                "Chung cư mini ICTU Loft có gác lửng & bàn học",
                "Số 78 Đường Z115, Tân Thịnh, Thái Nguyên",
                "https://images.unsplash.com/photo-1554995207-c18c203602cb?auto=format&fit=crop&w=900&q=80",
                21.589180, 105.808870,
                2_700_000m, 0.9, 31, "Chung cư mini", true,
                "✓ ICTU ĐÃ DUYỆT",
                "⚡ Điện: 3.700đ/kWh · 💧 Nước máy: 22.000đ/m³ · 🧹 Vệ sinh chung: 40.000đ/phòng",
                4.9, 46,
                "Gác lửng tách khu ngủ • Có thang máy • Camera an ninh mọi tầng",
                new() { "Wi-Fi", "Điều hòa", "Nóng lạnh", "Máy giặt" },
                new()
                {
                    new("Vũ Nhật Anh", "SV K19 Kỹ thuật phần mềm", 5.0, true, "🌟🏢 Thiết kế gác lửng rất gọn gàng, thang máy chạy êm, ở sướng như căn hộ nhỏ.", "2 ngày trước"),
                    new("Ngô Minh Phương", "SV K20 Truyền thông", 3.5, false, "⚠️💸 Mức giá cao hơn phòng trọ thường nhưng đổi lại không gian và tiện nghi rất tốt.", "1 tuần trước")
                }),

            new("10",
                "Phòng khép kín sân hiên rộng khu Thịnh Đán",
                "Tổ 8, Phường Thịnh Đán, TP. Thái Nguyên",
                "https://images.unsplash.com/photo-1484154218962-a197022b5858?auto=format&fit=crop&w=900&q=80",
                21.579620, 105.812350,
                1_650_000m, 1.5, 25, "Phòng khép kín", false,
                "⏳ CHƯA DUYỆT · NGOÀI BỘ PHẬN ICTU",
                "⚡ Điện: 3.600đ/kWh · 💧 Nước: 70.000đ/người/tháng · 🌐 Wi-Fi miễn phí",
                4.2, 17,
                "Sân hiên thoáng rộng • Dễ di chuyển ra đường lớn • Tự thỏa thuận hợp đồng",
                new() { "Wi-Fi", "Nóng lạnh", "Ban công" },
                new()
                {
                    new("Hoàng Đức Mạnh", "SV K19 CNTT", 4.4, true, "🌟🌿 Có sân hiên ngồi học nhóm hoặc hóng gió buổi tối khá thích.", "1 tuần trước"),
                    new("Đinh Ngọc Hà", "SV K21 Quản trị", 3.1, false, "⚠️📋 Tin ngoài danh sách ICTU duyệt nên cần xác nhận rõ tiền cọc và lịch thu tiền phòng.", "2 tuần trước")
                })
        };

        _filterVm = new RoomFilterPageModel(sampleRooms);
        BindingContext = _filterVm;
        FilterSheet.BindingContext = _filterVm;

        _filterVm.FiltersApplied += _ => RenderRooms(_filterVm.FilteredRooms);
        _filterVm.ApplyFiltersCommand.Execute(null);
    }

    private void OnOpenFilterClicked(object? sender, EventArgs e) => FilterSheet.Open();

    private void OnRemoveTagTapped(object? sender, TappedEventArgs e)
    {
        if (sender is BindableObject bindable && bindable.BindingContext is ActiveFilterTag tag)
        {
            _filterVm.RemoveTagCommand.Execute(tag);
        }
    }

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

    private async void OnScrollToTopClicked(object? sender, EventArgs e) => await MainScrollView.ScrollToAsync(0, 0, true);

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

    private async Task OpenRoomDetailAsync(FilterableRoomItem item)
    {
        var isAvailable = item.Id != "2" && item.Id != "9";
        var availabilityWindow = isAvailable
            ? "Có thể thuê từ 08/12/2026"
            : "Đã có người thuê — Trống lại 01/02/2027";
        var leaseTerm = item.RoomType.Contains("Chung cư", StringComparison.OrdinalIgnoreCase)
            ? "Hạn thuê tối thiểu 6–12 tháng"
            : "Hạn thuê tối thiểu 3–6 tháng";

        var lockType = item.Id switch
        {
            "2" or "5" or "9" => "Khóa thông minh",
            "1" or "4" or "7" => "Khóa tự động",
            _ => "Ổ khóa sắt"
        };

        var viewCount = 90 + (int.TryParse(item.Id, out var parsedId) ? parsedId * 17 : 25);

        var hotlineMap = new Dictionary<string, string>
        {
            ["1"] = "0987654321",
            ["2"] = "0912345678",
            ["3"] = "0978112233",
            ["4"] = "0965443322",
            ["5"] = "0944556677",
            ["6"] = "0933221100",
            ["7"] = "0981223344",
            ["8"] = "0975667788",
            ["9"] = "0919887766",
            ["10"] = "0904556611"
        };
        var hotline = hotlineMap.TryGetValue(item.Id, out var foundPhone) ? foundPhone : "0987654321";

        var attractions = new List<AttractionHighlightItem>
        {
            new("📍", $"Cách ICTU {item.DistanceKm:0.#} km — {item.ServiceHighlight}"),
            new("🔐", $"Hệ thống {lockType} — {(isAvailable ? "Chưa có người thuê" : "Đã có người thuê")}"),
            new("💸", $"Giá {item.Price:N0} đ/tháng cho {item.AreaM2:0.#} m² ({item.RoomType})")
        };

        var realisticRoomPhotos = new List<string>
        {
            "https://images.unsplash.com/photo-1540518614846-7eded433c457?auto=format&fit=crop&w=900&q=80",
            "https://images.unsplash.com/photo-1560185893-a55cbc8c57e8?auto=format&fit=crop&w=900&q=80",
            "https://images.unsplash.com/photo-1584622650111-993a426fbf0a?auto=format&fit=crop&w=900&q=80",
            "https://images.unsplash.com/photo-1522708323590-d24dbb6b0267?auto=format&fit=crop&w=900&q=80",
            "https://images.unsplash.com/photo-1505693416388-ac5ce068fe85?auto=format&fit=crop&w=900&q=80",
            "https://images.unsplash.com/photo-1493809842364-78817add7ffb?auto=format&fit=crop&w=900&q=80"
        };
        if (!realisticRoomPhotos.Contains(item.ImageUrl))
            realisticRoomPhotos[0] = item.ImageUrl;

        var tour360Photo = realisticRoomPhotos[3];
        var tour360Video = $"https://www.youtube.com/results?search_query={Uri.EscapeDataString("360 room tour " + item.RoomType + " Thai Nguyen")}";

        var notes = new List<string>
        {
            "Giữ gìn vệ sinh chung và không tự ý khoan đục tường phòng.",
            item.IsVerified
                ? "Phòng thuộc danh sách được ICTU xác minh thông tin cơ bản."
                : "Khu vực ngoài phê duyệt ICTU: kiểm tra kỹ hợp đồng, cọc và đồng hồ điện nước trước khi thuê."
        };

        var reviews = item.Reviews
            .Select((r, idx) => new RoomDetailReview(
                r.AuthorName,
                r.AuthorRole,
                r.Rating,
                r.IsPositive,
                r.Comment,
                r.CreatedAt,
                realisticRoomPhotos[(idx + 1) % realisticRoomPhotos.Count]))
            .ToList();

        var detailItem = new RoomDetailItem(
            Id: item.Id,
            Title: item.Title,
            RoomType: item.RoomType,
            Address: item.Address,
            Latitude: item.Latitude,
            Longitude: item.Longitude,
            MonthlyPrice: item.Price,
            DepositAmount: item.Price,
            UtilitySummary: item.UtilityPricingNote,
            AreaM2: item.AreaM2,
            IsAvailable: isAvailable,
            AvailabilityWindow: availabilityWindow,
            LeaseTermSummary: leaseTerm,
            LockType: lockType,
            ViewCount: viewCount,
            StarRating: item.Rating,
            TotalReviewCount: item.ReviewCount,
            HotlinePhone: hotline,
            Tour360PhotoUrl: tour360Photo,
            Tour360VideoUrl: tour360Video,
            AttractionHighlights: attractions,
            GalleryImages: realisticRoomPhotos,
            HighlightedAmenities: item.Amenities.ToList(),
            ImportantNotes: notes,
            Reviews: reviews);

        RoomPersistenceService.MarkAsViewed(item.Id);
        await Navigation.PushAsync(new RoomDetailPage(detailItem));
        RenderRooms(_filterVm.FilteredRooms);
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

            var targetRoom = item;
            var tapCard = new TapGestureRecognizer();
            tapCard.Tapped += async (_, _) => await OpenRoomDetailAsync(targetRoom);
            card.GestureRecognizers.Add(tapCard);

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

                        var stateStrip = new HorizontalStackLayout { Spacing = 8 };
            if (RoomPersistenceService.IsSaved(item.Id))
            {
                var savedPill = new Border
                {
                    BackgroundColor = Color.FromArgb("#EEF2FF"),
                    Stroke = Color.FromArgb("#818CF8"),
                    StrokeThickness = 1,
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
                    Padding = new Thickness(8, 3)
                };
                savedPill.Content = new Label { Text = "📌 Đã lưu vĩnh viễn", FontSize = 11, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#3730A3") };
                stateStrip.Children.Add(savedPill);
            }
            if (RoomPersistenceService.IsViewed(item.Id))
            {
                var viewedPill = new Border
                {
                    BackgroundColor = Color.FromArgb("#DCFCE7"),
                    Stroke = Color.FromArgb("#86EFAC"),
                    StrokeThickness = 1,
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
                    Padding = new Thickness(8, 3)
                };
                viewedPill.Content = new Label { Text = "✓ Đã xem", FontSize = 11, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#166534") };
                stateStrip.Children.Add(viewedPill);
            }
            if (stateStrip.Children.Count > 0)
            {
                stack.Children.Add(stateStrip);
            }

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
            directionsBtn.Clicked += async (_, _) => await OpenMapDirectionsAsync(targetRoom);

            geoGrid.Add(coordBox, 0, 0);
            geoGrid.Add(directionsBtn, 1, 0);
            stack.Children.Add(geoGrid);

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

        ResultSummaryLabel.Text = $"Hiển thị {count} phòng trọ & chung cư mini — Bấm vào phòng để xem chi tiết";
    }
}







