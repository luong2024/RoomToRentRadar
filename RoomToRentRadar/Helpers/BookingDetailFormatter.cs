using System.Globalization;
using System.Net;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.Helpers;

public static class BookingDetailFormatter
{
    public static string FormatVnd(long amount)
        => $"{amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))} đ";

    public static string FormatLocalTimestamp(DateTime timestamp)
        => timestamp.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string FormatBookingStatus(BookingStatus status, PaymentStatus? paymentStatus)
        => status switch
        {
            BookingStatus.PendingPayment => "Đang chờ thanh toán",
            BookingStatus.Deposited => "Đã đặt cọc thành công",
            BookingStatus.Cancelled when paymentStatus == PaymentStatus.Refunded => "Đã hoàn tiền",
            BookingStatus.Cancelled => "Đã hủy",
            BookingStatus.Expired => "Đã hết hạn",
            _ => status.ToString()
        };

    public static string FormatBookingStatusNote(BookingStatus status, string? txnRef)
        => status switch
        {
            BookingStatus.PendingPayment =>
                "Hoàn tất thanh toán trước hạn để giữ phòng.",
            BookingStatus.Deposited when txnRef?.StartsWith("demo-", StringComparison.OrdinalIgnoreCase) == true =>
                "Bạn có thể kiểm tra thông tin và trạng thái tại chi tiết đặt cọc.",
            BookingStatus.Deposited =>
                "Chủ phòng đã được thông báo và sẽ liên hệ với bạn để hoàn tất nhận phòng.",
            BookingStatus.Cancelled =>
                "Lượt giữ chỗ đã bị hủy. Bạn có thể đặt cọc lại với một giao dịch mới.",
            BookingStatus.Expired =>
                "Đã hết thời gian giữ chỗ. Bạn có thể đặt cọc lại từ trang phòng.",
            _ => string.Empty
        };

    public static string FormatPaymentStatus(PaymentStatus? paymentStatus)
        => paymentStatus switch
        {
            null => "—",
            PaymentStatus.Pending => "Chờ thanh toán",
            PaymentStatus.Succeeded => "Thành công",
            PaymentStatus.Failed => "Thất bại",
            PaymentStatus.Expired => "Hết hạn",
            PaymentStatus.Refunded => "Đã hoàn tiền",
            _ => paymentStatus.ToString()!
        };

    public static string FormatCancelApiError(HttpStatusCode statusCode, bool isDemoRefund)
        => statusCode switch
        {
            HttpStatusCode.Unauthorized =>
                "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại rồi làm mới trạng thái đặt cọc.",
            HttpStatusCode.NotFound =>
                "Không tìm thấy lượt đặt cọc hoặc chức năng hủy hiện không khả dụng. Vui lòng làm mới trạng thái.",
            HttpStatusCode.Conflict => isDemoRefund
                ? "Lượt đặt cọc này không còn đủ điều kiện hủy và hoàn tiền. Vui lòng làm mới trạng thái."
                : "Lượt đặt cọc này không còn đủ điều kiện hủy. Vui lòng làm mới trạng thái.",
            HttpStatusCode.TooManyRequests =>
                "Bạn thao tác quá nhanh. Vui lòng đợi một lát rồi làm mới trạng thái.",
            _ => "Chưa xác nhận được kết quả hủy đặt cọc. Vui lòng kiểm tra kết nối và làm mới trạng thái."
        };

    public static bool TryFormatPayNowError(ApiException exception, out string message)
    {
        message = exception.Code switch
        {
            "booking_expired" =>
                "Lượt đặt cọc này đã hết hạn thanh toán. Vui lòng đặt cọc lại từ trang phòng.",
            "booking_not_payable" =>
                "Lượt đặt cọc này không còn ở trạng thái chờ thanh toán. Vui lòng làm mới trạng thái.",
            "payment_provider_unavailable" =>
                "Cổng thanh toán chưa sẵn sàng. Vui lòng thử lại sau.",
            "payment_rate_limited" =>
                "Bạn thao tác quá nhanh. Vui lòng đợi một lát rồi thử lại.",
            _ => string.Empty
        };
        return message.Length > 0;
    }
}
