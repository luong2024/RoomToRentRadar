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
        string question,
        CancellationToken cancellationToken = default)
    {
        var q = (question ?? string.Empty).Trim();
        string reply;

        if (q.Contains("1.5", StringComparison.OrdinalIgnoreCase)
            || q.Contains("rẻ", StringComparison.OrdinalIgnoreCase))
        {
            reply = "Hiện có 3 phòng <= 1.5tr: Gò Cao (1.1tr), Quyết Thắng (1.3tr) và Ngõ 12 Z115 (1.5tr, cách ICTU 190m).";
        }
        else if (q.Contains("an ninh", StringComparison.OrdinalIgnoreCase)
                 || q.Contains("an toàn", StringComparison.OrdinalIgnoreCase))
        {
            reply = "Trục Z115 (Xanh lá) được đánh giá cao nhất, khu Tân Thịnh & Quyết Thắng (Xanh biển) có an ninh tốt.";
        }
        else if (q.Contains("360", StringComparison.OrdinalIgnoreCase))
        {
            reply = "Bạn có thể bật bộ lọc 'Có ảnh 360°' hoặc bấm nút 'Xem 360°' trên thẻ chi tiết phòng Ngõ 42 Z115 / Tân Thịnh.";
        }
        else
        {
            reply = "Bạn có thể dùng Bộ lọc theo khoảng giá hoặc mở tab Bản đồ để xem các vùng an toàn quanh ICTU.";
        }

        return Task.FromResult(new SupportChatResponseContract
        {
            Reply = reply,
            SuggestedRoomIds = ["room-2026-001", "room-2026-002"]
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
            Message = "Đã gửi góp ý tới roomtorentradar.g3@gmail.com"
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
                Question = "Làm sao kiểm tra phòng trọ uy tín trước khi đặt cọc?",
                Answer = "Kiểm tra nhãn Đã xác minh, xem ảnh toàn cảnh 360° và đọc kỹ phiên bản Nội quy (US11) trước khi đặt cọc."
            },
            new()
            {
                Id = "faq-2",
                Question = "Làm sao nhận cảnh báo khi có phòng mới?",
                Answer = "Vào Bản đồ -> khoanh vùng quanh ICTU -> bấm Lưu vùng tìm kiếm (tối đa 3 thông báo/ngày)."
            }
        ];

        return Task.FromResult(items);
    }
}
