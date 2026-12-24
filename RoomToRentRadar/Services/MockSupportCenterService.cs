using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

/// <summary>
/// Dịch vụ AI RoomRadar, FAQ và gửi góp ý offline khi Backend T15.1/T15.2 chưa khả dụng.
/// </summary>
public sealed class MockSupportCenterService : ISupportCenterService
{
    public Task<SupportChatResponseContract> AskChatAsync(
        string message,
        IReadOnlyList<SupportChatTurnContract>? history = null,
        CancellationToken cancellationToken = default)
    {
        var q = (message ?? string.Empty).Trim();
        string reply;
        List<ListingCardDto> suggestions =
        [
            new()
            {
                Id = "room-2026-001",
                CampusId = "ictu-main",
                Title = "Phòng khép kín ban công - Ngõ 118 Z115",
                Rent = 1_450_000m,
                Area = 20,
                DistanceMeters = 320,
                RoomType = "Khép kín",
                Address = "Ngõ 118 Z115, Quyết Thắng",
                IsVerified = true
            },
            new()
            {
                Id = "room-2026-002",
                CampusId = "ictu-main",
                Title = "Studio Full nội thất gần Cổng chính ICTU",
                Rent = 1_950_000m,
                Area = 24,
                DistanceMeters = 240,
                RoomType = "Studio",
                Address = "Đường Z115, Tân Thịnh",
                IsVerified = true
            }
        ];

        if (q.Contains("1.5", StringComparison.OrdinalIgnoreCase)
            || q.Contains("rẻ", StringComparison.OrdinalIgnoreCase))
        {
            reply = "Hiện có phòng <= 1.5tr gần trường (Ngõ 118 Z115, 1.450.000đ, cách 320m).";
        }
        else if (q.Contains("an ninh", StringComparison.OrdinalIgnoreCase)
                 || q.Contains("an toàn", StringComparison.OrdinalIgnoreCase))
        {
            reply = "Trục Z115 (Xanh lá) được đánh giá cao nhất, khu Tân Thịnh & Quyết Thắng (Xanh biển) có an ninh tốt.";
        }
        else if (q.Contains("360", StringComparison.OrdinalIgnoreCase))
        {
            reply = "Bạn có thể bật bộ lọc 'Có ảnh 360°' hoặc bấm nút 'Xem 360°' trên thẻ chi tiết phòng Ngõ 118 Z115.";
        }
        else
        {
            reply = "Mình gợi ý các phòng phù hợp tiêu chí của bạn tại Thái Nguyên bên dưới:";
        }

        return Task.FromResult(new SupportChatResponseContract
        {
            Reply = reply,
            ReplySource = "rule",
            SuggestedListings = suggestions,
            QuickPrompts = ["Phòng dưới 1.5tr gần trường", "Khu nào an ninh cao?"],
            GeneratedAt = DateTimeOffset.UtcNow
        });
    }

    public Task<SupportFeedbackResponseContract> SubmitFeedbackAsync(
        string email,
        string content,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new SupportFeedbackResponseContract
        {
            TicketId = $"FB-{DateTimeOffset.UtcNow:yyyyMMddHHmm}",
            Message = "Đã gửi góp ý tới roomtorentradar.g3@gmail.com",
            Status = "Received",
            CreatedAt = DateTimeOffset.UtcNow
        });
    }

    public Task<IReadOnlyList<SupportFaqItemContract>> GetFaqAsync(
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<SupportFaqItemContract> items =
        [
            new()
            {
                Id = "faq-1",
                Category = "An toàn",
                Question = "Làm sao kiểm tra phòng trọ uy tín trước khi đặt cọc?",
                Answer = "Kiểm tra nhãn Đã xác minh, xem ảnh toàn cảnh 360° và đọc kỹ phiên bản Nội quy (US11) trước khi đặt cọc."
            },
            new()
            {
                Id = "faq-2",
                Category = "Tìm phòng",
                Question = "Làm sao nhận cảnh báo khi có phòng mới?",
                Answer = "Vào Bản đồ -> khoanh vùng quanh trường bạn chọn -> bấm Lưu vùng tìm kiếm (tối đa 3 thông báo/ngày)."
            }
        ];

        return Task.FromResult(items);
    }

    public Task<SupportContactInfoContract> GetContactsAsync(
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new SupportContactInfoContract
        {
            Hotline = "1900 6868",
            HotlineHours = "08:00 – 21:00",
            Zalo = "0984.112.999",
            SupportEmail = "roomtorentradar.g3@gmail.com",
            ReportListingPath = "/api/v1/listings/{listingId}/reports"
        });
    }
}
