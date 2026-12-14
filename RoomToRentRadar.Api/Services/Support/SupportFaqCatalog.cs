using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Support;

/// <summary>US15 / T15.2 — danh mục câu hỏi thường gặp hiển thị trong Support Center (MAUI T15.3/T15.4).</summary>
public static class SupportFaqCatalog
{
    public const string Search = "Tìm phòng";
    public const string Safety = "An toàn";
    public const string Landlord = "Chủ trọ";
    public const string Account = "Tài khoản";

    public static readonly IReadOnlyList<SupportFaqItemDto> Items =
    [
        Faq("faq-verified", Search, "Huy hiệu \"Đã xác minh\" nghĩa là gì?",
            "Tin đăng đã được Moderator kiểm tra ảnh, địa chỉ và giá thuê. Danh sách mặc định chỉ hiển thị phòng còn trống và đã xác minh."),
        Faq("faq-draw-area", Search, "Làm sao tìm phòng trong một khu vực cụ thể?",
            "Mở tab Bản đồ, bấm \"Vẽ khu vực\" rồi khoanh vùng bằng ngón tay. Bạn có thể lưu vùng vẽ thành tìm kiếm có tên để nhận thông báo phòng mới."),
        Faq("faq-alerts", Search, "Tôi nhận tối đa bao nhiêu thông báo phòng mới mỗi ngày?",
            "Tối đa 3 thông báo cho mỗi tìm kiếm đã lưu mỗi ngày. Bạn có thể tạm dừng hoặc xóa cảnh báo bất kỳ lúc nào."),
        Faq("faq-commute", Search, "Thời gian di chuyển tới trường được tính thế nào?",
            "Ứng dụng ước tính thời gian đi xe máy, xe buýt và đi bộ tới campus bạn chọn. Khi dịch vụ bản đồ lỗi, app hiển thị khoảng cách đường chim bay."),
        Faq("faq-safety-map", Safety, "Màu trên bản đồ an ninh có ý nghĩa gì?",
            "5 mức: Đỏ đậm (rủi ro cao), Cam, Vàng, Xanh nước biển, Xanh lá cây (đánh giá cao). Chạm vào vùng để xem ghi chú đánh giá khu vực."),
        Faq("faq-report", Safety, "Tôi thấy tin đăng sai sự thật thì làm gì?",
            "Bấm \"Báo cáo tin đăng\" trên trang chi tiết phòng, chọn lý do (ảnh giả, sai giá, đã cho thuê) và ghi chú. Moderator sẽ xử lý trong hàng đợi kiểm duyệt."),
        Faq("faq-phone", Account, "Vì sao tôi không thấy số điện thoại chủ trọ?",
            "Số điện thoại chỉ hiển thị cho người dùng đã đăng nhập để bảo vệ chủ trọ khỏi spam."),
        Faq("faq-post-listing", Landlord, "Đăng tin cho thuê cần những gì?",
            "Tiêu đề, địa chỉ, giá thuê, tiền cọc, diện tích, loại phòng và ít nhất 3 ảnh JPG/PNG (≤ 10 MB/ảnh). Tin mới ở trạng thái Chờ duyệt cho tới khi được xác minh."),
        Faq("faq-house-rules", Landlord, "Tôi sửa nội quy nhà trọ được không?",
            "Được. Mỗi lần cập nhật nội quy sẽ tạo phiên bản mới và người thuê luôn thấy phiên bản mới nhất trước khi liên hệ.")
    ];

    public static IReadOnlyList<string> Categories { get; } = Items.Select(i => i.Category).Distinct().ToArray();

    private static SupportFaqItemDto Faq(string id, string category, string question, string answer) => new()
    {
        Id = id,
        Category = category,
        Question = question,
        Answer = answer
    };
}
