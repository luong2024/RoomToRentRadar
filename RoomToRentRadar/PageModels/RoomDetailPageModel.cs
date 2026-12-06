using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.Communication;
using Microsoft.Maui.Controls;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.PageModels;

public partial class RoomDetailPageModel : ObservableObject
{
    [ObservableProperty] public partial RoomDetailItem CurrentRoom { get; set; }
    [ObservableProperty] public partial bool IsSaved { get; set; }
    [ObservableProperty] public partial string SaveIconText { get; set; } = "🔖";
    [ObservableProperty] public partial int TotalViewCount { get; set; }
    [ObservableProperty] public partial bool IsReviewsExpanded { get; set; } = true;
    [ObservableProperty] public partial bool IsReportBoxVisible { get; set; }
    [ObservableProperty] public partial bool IsMessageBoxVisible { get; set; }
    [ObservableProperty] public partial string DraftMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial string SelectedReportReason { get; set; } = "Giá điện nước / chi phí chưa rõ ràng";
    [ObservableProperty] public partial string ReportDetails { get; set; } = string.Empty;
    [ObservableProperty] public partial string StatusBannerText { get; set; } = string.Empty;

    public List<StarBreakdownItem> StarBreakdown => CurrentRoom.StarBreakdown;
    public ObservableCollection<string> SentMessages { get; } = new();
    public ObservableCollection<string> ReportReasons { get; } = new()
    {
        "Giá điện nước / chi phí chưa rõ ràng",
        "Thông tin hoặc hình ảnh phòng không khớp",
        "Không liên lạc được với chủ trọ / hotline",
        "Cần cảnh báo thêm cho sinh viên khác"
    };

    public RoomDetailPageModel()
        : this(CreateDefaultRoom())
    {
    }

    public RoomDetailPageModel(RoomDetailItem room)
    {
        CurrentRoom = room;
        RoomPersistenceService.MarkAsViewed(room.Id);
        TotalViewCount = room.ViewCount + (RoomPersistenceService.IsViewed(room.Id) ? 1 : 0);
        RefreshSavedState();
    }

    public void RefreshSavedState()
    {
        IsSaved = RoomPersistenceService.IsSaved(CurrentRoom.Id);
        SaveIconText = IsSaved ? "📌" : "🔖";
    }

    [RelayCommand]
    private void ToggleSaveRoom()
    {
        IsSaved = RoomPersistenceService.ToggleSaved(CurrentRoom.Id);
        SaveIconText = IsSaved ? "📌" : "🔖";
        StatusBannerText = IsSaved
            ? "Đã lưu & đánh dấu phòng này."
            : "Đã bỏ lưu & đánh dấu phòng.";
    }

    [RelayCommand]
    private void ToggleReviewsExpanded()
    {
        IsReviewsExpanded = !IsReviewsExpanded;
    }

    [RelayCommand]
    private void ToggleReportBox()
    {
        IsReportBoxVisible = !IsReportBoxVisible;
    }

    [RelayCommand]
    private void ToggleMessageBox()
    {
        IsMessageBoxVisible = !IsMessageBoxVisible;
    }

    [RelayCommand]
    private async Task CallHotlineAsync()
    {
        try
        {
            if (PhoneDialer.Default.IsSupported)
                PhoneDialer.Default.Open(CurrentRoom.HotlinePhone);
            else
                await Shell.Current.DisplayAlertAsync("Hotline người cho thuê", $"Số điện thoại: {CurrentRoom.HotlinePhone}", "OK");
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Không mở được trình gọi", $"Hotline: {CurrentRoom.HotlinePhone}\nChi tiết: {ex.Message}", "OK");
        }
    }

    [RelayCommand]
    private async Task SendMessageAsync()
    {
        var text = DraftMessage?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            await Shell.Current.DisplayAlertAsync("Chưa nhập nội dung", "Vui lòng nhập tin nhắn gửi tới người cho thuê.", "OK");
            return;
        }

        SentMessages.Insert(0, $"💬 Gửi tới hotline {CurrentRoom.HotlinePhone}: {text}");
        DraftMessage = string.Empty;
        IsMessageBoxVisible = false;
        StatusBannerText = "Đã gửi tin nhắn tới người cho thuê.";

        try
        {
            if (Sms.Default.IsComposeSupported)
            {
                await Sms.Default.ComposeAsync(new SmsMessage(text, CurrentRoom.HotlinePhone));
            }
        }
        catch
        {
            // Giữ lại tin nhắn đã ghi nhận trên giao diện
        }
    }

    [RelayCommand]
    private async Task SubmitReportAsync()
    {
        var entry = new RoomReportEntry(
            RoomId: CurrentRoom.Id,
            RoomTitle: CurrentRoom.Title,
            Reason: SelectedReportReason,
            Details: ReportDetails?.Trim() ?? string.Empty,
            HotlinePhone: CurrentRoom.HotlinePhone,
            SubmittedAt: DateTime.Now.ToString("dd/MM/yyyy HH:mm"));

        RoomPersistenceService.AddReport(entry);
        ReportDetails = string.Empty;
        IsReportBoxVisible = false;
        StatusBannerText = $"Đã gửi báo cáo ({entry.Reason}).";
        await Shell.Current.DisplayAlertAsync("Đã gửi báo cáo", "Báo cáo của bạn đã được lưu lại.", "OK");
    }

    [RelayCommand]
    private async Task ShareRoomAsync()
    {
        try
        {
            await Share.Default.RequestAsync(new ShareTextRequest
            {
                Title = CurrentRoom.Title,
                Text = CurrentRoom.ExportSummaryText
            });
        }
        catch
        {
            await Clipboard.Default.SetTextAsync(CurrentRoom.ExportSummaryText);
            StatusBannerText = "Đã sao chép nội dung phòng để chia sẻ.";
        }
    }

    [RelayCommand]
    private async Task ExportRoomContentAsync()
    {
        await Clipboard.Default.SetTextAsync(CurrentRoom.ExportSummaryText);
        StatusBannerText = "Đã xuất toàn bộ nội dung chi tiết phòng ra bộ nhớ tạm.";
        await Shell.Current.DisplayAlertAsync("Xuất nội dung phòng", CurrentRoom.ExportSummaryText, "OK");
    }

    [RelayCommand]
    private async Task OpenTour360VideoAsync()
    {
        try
        {
            await Launcher.Default.OpenAsync(CurrentRoom.Tour360VideoUrl);
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Video review 360°", $"{CurrentRoom.Tour360VideoUrl}\nChi tiết: {ex.Message}", "OK");
        }
    }

    [RelayCommand]
    private async Task OpenMapAsync()
    {
        try
        {
            await Launcher.Default.OpenAsync(CurrentRoom.DirectionsUrl);
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Không mở được bản đồ", $"Liên kết: {CurrentRoom.DirectionsUrl}\nChi tiết: {ex.Message}", "OK");
        }
    }

    private static RoomDetailItem CreateDefaultRoom() => new(
        Id: "1",
        Title: "Phòng khép kín ban công thoáng sát cổng chính ICTU",
        RoomType: "Phòng khép kín",
        Address: "Ngõ 12 Đường Z115, Quyết Thắng, Thái Nguyên",
        Latitude: 21.586120,
        Longitude: 105.805410,
        MonthlyPrice: 1_500_000m,
        DepositAmount: 1_500_000m,
        UtilitySummary: "Điện: 3.500đ/kWh · Nước: 70.000đ/người/tháng",
        AreaM2: 22,
        IsAvailable: true,
        AvailabilityWindow: "Có thể thuê từ 08/12/2026",
        LeaseTermSummary: "Hạn thuê tối thiểu 6 tháng — Gia hạn linh hoạt",
        LockType: "Khóa thông minh",
        ViewCount: 128,
        StarRating: 4.8,
        TotalReviewCount: 38,
        HotlinePhone: "0987654321",
        Tour360PhotoUrl: "https://images.unsplash.com/photo-1522708323590-d24dbb6b0267?auto=format&fit=crop&w=1000&q=80",
        Tour360VideoUrl: "https://www.youtube.com/results?search_query=room+tour+360+apartment",
        AttractionHighlights: new()
        {
            new("📍", "Đi bộ 3 phút tới cổng ICTU, tiết kiệm thời gian đi học mỗi sáng"),
            new("🌿", "Ban công đón gió mát tự nhiên, ít nóng bức vào mùa hè"),
            new("🛡️", "Không chung chủ, chủ nhà thân thiện, hỗ trợ sửa chữa nhanh")
        },
        GalleryImages: new()
        {
            "https://images.unsplash.com/photo-1540518614846-7eded433c457?auto=format&fit=crop&w=900&q=80",
            "https://images.unsplash.com/photo-1560185893-a55cbc8c57e8?auto=format&fit=crop&w=900&q=80",
            "https://images.unsplash.com/photo-1584622650111-993a426fbf0a?auto=format&fit=crop&w=900&q=80",
            "https://images.unsplash.com/photo-1522708323590-d24dbb6b0267?auto=format&fit=crop&w=900&q=80",
            "https://images.unsplash.com/photo-1505693416388-ac5ce068fe85?auto=format&fit=crop&w=900&q=80",
            "https://images.unsplash.com/photo-1493809842364-78817add7ffb?auto=format&fit=crop&w=900&q=80"
        },
        HighlightedAmenities: new() { "Wi-Fi cáp quang riêng", "Bình nóng lạnh", "Ban công đón gió", "Chỗ để xe có mái che" },
        ImportantNotes: new()
        {
            "Giữ vệ sinh khu vực chung và không nấu ăn gây ám mùi hành lang.",
            "Khóa cổng chính sau 23:00 (có chìa khóa riêng cho người thuê).",
            "Kiểm tra công tơ điện, nước và phiếu thu tiền cọc trước khi bàn giao."
        },
        Reviews: new()
        {
            new("Nguyễn Minh Tuấn", "SV K20 CNTT", 5.0, true, "🌟 Đi bộ 3 phút ra cổng ICTU, phòng thoáng sáng, chốt điện nước rõ ràng.", "2 ngày trước", "https://images.unsplash.com/photo-1540518614846-7eded433c457?auto=format&fit=crop&w=700&q=80"),
            new("Lê Thu Hà", "SV K21 Kinh tế", 3.4, false, "⚠️ Giờ cao điểm buổi chiều đường ngõ hơi đông xe, cần đi chậm khi ra cổng.", "1 tuần trước", "https://images.unsplash.com/photo-1560185893-a55cbc8c57e8?auto=format&fit=crop&w=700&q=80")
        });
}



