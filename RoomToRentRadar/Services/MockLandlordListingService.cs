using System;
using System.Threading;
using System.Threading.Tasks;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

/// <summary>
/// Dịch vụ mô phỏng đăng tin phòng trọ khi Backend API T08.2 chưa khả dụng.
/// Sau khi vượt qua kiểm duyệt tự động, tin được xuất bản công khai ngay (Published / IsVerified = true).
/// </summary>
public sealed class MockLandlordListingService : ILandlordListingService
{
    public Task<CreateListingSubmitResult> SubmitListingAsync(
        CreateListingRequestContract request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Photos.Count < 3)
        {
            throw new ArgumentException("Cần tối thiểu 3 ảnh phòng trọ (JPG/PNG <= 10MB).", nameof(request));
        }

        var response = new CreateListingResponseContract
        {
            ListingId = $"room-pub-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..4]}",
            Status = "Published",
            IsVerified = true,
            ModerationStatus = "AutoApproved",
            SubmittedAt = DateTimeOffset.UtcNow,
            Message = "Tin đăng đã vượt qua kiểm duyệt tự động (chống spam, từ ngữ nhạy cảm, phản động) và được đăng công khai ngay."
        };

        return Task.FromResult(new CreateListingSubmitResult(response, IsFromLiveApi: false));
    }
}
