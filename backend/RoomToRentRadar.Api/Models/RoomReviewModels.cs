using System.ComponentModel.DataAnnotations;

namespace RoomToRentRadar.Api.Models;

public sealed record SaveRoomReviewRequest(
    [Range(1, 5, ErrorMessage = "Điểm đánh giá phải từ 1 đến 5 sao.")] int Stars,
    bool ConfirmStayed,
    [StringLength(500)] string? Comment = null);
