using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Services.Support;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>US15 / T15.2 — góp ý (Gmail), FAQ và thông tin liên hệ cho Support Center (MAUI T15.3/T15.4).</summary>
[ApiController]
[Route("api/v1/support")]
[Produces("application/json")]
public sealed class SupportFeedbackController(ISupportFeedbackService supportService) : ControllerBase
{
    /// <summary>POST /api/v1/support/feedback — body { "email": "...", "content": "..." }.</summary>
    [HttpPost("feedback")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SupportFeedbackResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<SupportFeedbackResponse>> SubmitFeedback(
        [FromBody] SupportFeedbackRequest request,
        CancellationToken cancellationToken)
    {
        // Khách cũng gửi được; chỉ gắn userId khi client gửi định danh thật (không dùng DevAuth fallback).
        var userId = ControllerIdentityHelper.GetExplicitUserId(this)?.Trim() is { Length: <= 100 } id ? id : null;

        try
        {
            var created = await supportService.SubmitAsync(request, userId, cancellationToken);
            return StatusCode(StatusCodes.Status201Created, created);
        }
        catch (SupportFeedbackRateLimitException ex)
        {
            return Problem(title: "Gửi quá nhiều góp ý", detail: ex.Message, statusCode: StatusCodes.Status429TooManyRequests);
        }
    }

    /// <summary>GET /api/v1/support/faq?q=bản đồ&amp;category=An toàn</summary>
    [HttpGet("faq")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<SupportFaqItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public ActionResult<IReadOnlyList<SupportFaqItemDto>> GetFaq(
        [FromQuery] string? q,
        [FromQuery] string? category) =>
        Ok(supportService.GetFaq(q, category));

    /// <summary>GET /api/v1/support/contacts — tổng đài, Zalo, email hỗ trợ (US15 AC3).</summary>
    [HttpGet("contacts")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SupportContactInfoDto), StatusCodes.Status200OK)]
    public ActionResult<SupportContactInfoDto> GetContacts() => Ok(supportService.GetContactInfo());

    /// <summary>GET /api/v1/support/feedback — hộp thư góp ý (chỉ Moderator/Admin).</summary>
    [HttpGet("feedback")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SupportFeedbackInboxResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<SupportFeedbackInboxResponse>> GetInbox(CancellationToken cancellationToken)
    {
        if (!ControllerIdentityHelper.TryResolveModerator(this, out _, out var authError))
        {
            return authError!;
        }

        return Ok(await supportService.GetInboxAsync(cancellationToken));
    }
}
