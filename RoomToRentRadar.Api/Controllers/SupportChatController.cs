using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Services.Support;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>US15 / T15.1 — "Chat bot AI" trong Trung tâm hỗ trợ: tư vấn phòng dựa trên tin đăng thật đang công khai.</summary>
[ApiController]
[Route("api/v1/support/chat")]
[Produces("application/json")]
public sealed class SupportChatController(ISupportChatService chatService) : ControllerBase
{
    /// <summary>
    /// Trả lời câu hỏi thuê phòng (tối đa 500 ký tự, gửi kèm tối đa 8 lượt gần nhất) và gợi ý tối đa 3 phòng
    /// đã xác minh, còn trống khớp ngân sách/khoảng cách/loại phòng. Khách (Guest) cũng dùng được.
    /// </summary>
    /// <param name="request">Câu hỏi, lịch sử hội thoại và campus (tùy chọn).</param>
    /// <param name="cancellationToken">Hủy yêu cầu khi client ngắt kết nối.</param>
    [HttpPost]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SupportChatResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SupportChatResponse>> Chat(
        [FromBody] SupportChatRequest request,
        CancellationToken cancellationToken = default) =>
        Ok(await chatService.ChatAsync(request, cancellationToken));
}
