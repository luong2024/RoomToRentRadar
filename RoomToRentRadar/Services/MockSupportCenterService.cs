using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

public sealed class MockSupportCenterService : ISupportCenterService
{
    public Task<IReadOnlyList<SupportFaqItemContract>> GetFaqAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<SupportFaqItemContract> items =
        [
            new()
            {
                Id = "faq-1",
                Question = "Cần kiểm tra gì trước khi đặt cọc phòng?",
                Answer = "Kiểm tra ảnh 360° và lịch sử phiên bản nội quy (US11) trước khi đặt cọc."
            },
            new()
            {
                Id = "faq-2",
                Question = "Làm sao liên hệ tổng đài hỗ trợ sinh viên ICTU?",
                Answer = "Gọi 1900 6868 (08:00–21:00) hoặc Zalo/Hotline 0984.112.999."
            }
        ];

        return Task.FromResult(items);
    }
}
