using System.Globalization;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.UseCases.Payments;

internal static class PaymentNotifications
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public static Notification DepositSucceeded(
        Guid renterId,
        Guid listingId,
        string listingTitle,
        long amount,
        DateTime utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = renterId,
            ListingId = listingId,
            Title = "Đặt cọc thành công",
            Body = $"Bạn đã đặt cọc {amount.ToString("N0", Vietnamese)} ₫ cho phòng “{listingTitle}”.",
            CreatedAt = utcNow
        };

    public static Notification DepositReceived(
        Guid landlordId,
        Guid listingId,
        string listingTitle,
        long amount,
        DateTime utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = landlordId,
            ListingId = listingId,
            Title = "Phòng của bạn đã được đặt cọc",
            Body = $"Một người thuê đã đặt cọc {amount.ToString("N0", Vietnamese)} ₫ cho phòng “{listingTitle}”.",
            CreatedAt = utcNow
        };

    public static Notification PaymentFailed(
        Guid renterId,
        Guid listingId,
        string listingTitle,
        DateTime utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = renterId,
            ListingId = listingId,
            Title = "Thanh toán đặt cọc thất bại",
            Body = $"Giao dịch đặt cọc cho phòng “{listingTitle}” không thành công. Bạn có thể thử lại.",
            CreatedAt = utcNow
        };

    public static Notification BookingExpired(
        Guid renterId,
        Guid listingId,
        string listingTitle,
        DateTime utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = renterId,
            ListingId = listingId,
            Title = "Đặt cọc đã hết hạn",
            Body = $"Thời gian giữ phòng “{listingTitle}” đã hết. Bạn có thể đặt cọc lại.",
            CreatedAt = utcNow
        };
}
