using System.ComponentModel.DataAnnotations;

namespace RoomToRentRadar.Api.Models
{
    // ============================================================================
    // US09 / T09.2 — MVC Request/Response DTOs for RoomPublishController.
    // ============================================================================

    /// <summary>Body of POST /api/rooms and PUT /api/rooms/{id}.</summary>
    public sealed record PublishListingRequest(
        [Required(ErrorMessage = "Vui lòng nhập tiêu đề tin đăng.")]
        [StringLength(200, MinimumLength = 5, ErrorMessage = "Tiêu đề phải từ 5 đến 200 ký tự.")]
        string Title,

        [StringLength(2000, ErrorMessage = "Mô tả tối đa 2000 ký tự.")]
        string? Description,

        [Range(100_000, 100_000_000, ErrorMessage = "Giá thuê hàng tháng phải từ 100.000 đ trở lên.")]
        decimal MonthlyRent,

        [Range(0, 100_000_000, ErrorMessage = "Tiền cọc không hợp lệ.")]
        decimal Deposit,

        [Range(5, 500, ErrorMessage = "Diện tích phải từ 5 m² đến 500 m².")]
        double Area,

        [Required(ErrorMessage = "Vui lòng chọn loại phòng.")]
        string RoomType,

        [Required(ErrorMessage = "Vui lòng nhập địa chỉ phòng.")]
        string Address,

        string? Ward,
        double Latitude,
        double Longitude,
        string? AmenitiesCsv,
        List<string>? PhotoUrls,
        string? Panorama360Url);

    /// <summary>Body of PATCH /api/rooms/{id}/status.</summary>
    public sealed record UpdateListingStatusRequest(
        [Required(ErrorMessage = "Vui lòng chọn trạng thái tin đăng.")]
        string Status,
        bool IsVerified);

    /// <summary>Response returned after creating, updating, or changing status of a listing.</summary>
    public sealed record PublishListingResponse(
        int Id,
        string Title,
        string Status,
        bool IsVerified,
        int LandlordId,
        string UpdatedAt);
}
