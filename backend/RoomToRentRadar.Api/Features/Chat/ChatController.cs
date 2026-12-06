using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Api.Features.Auth;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Pagination;

namespace RoomToRentRadar.Api.Features.Chat;

[ApiController]
[Authorize]
[Produces("application/json", "application/problem+json")]
public sealed class ChatController(IChatUseCase chatUseCase) : ControllerBase
{
    [HttpPost("api/v1/listings/{listingId:guid}/chat")]
    [ProducesResponseType<ChatConversationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetOrCreateListingConversation(
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        var displayName = User.GetDisplayName();
        var result = await chatUseCase.GetOrCreateListingConversationAsync(
            listingId,
            userId,
            string.IsNullOrWhiteSpace(displayName) ? "Sinh viên" : displayName,
            cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value)
            : ToProblem(result.Error!);
    }

    [HttpGet("api/v1/chat/conversations")]
    [ProducesResponseType<PagedResult<ChatConversationSummaryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetConversations(
        [FromQuery(Name = "as_landlord")] bool asLandlord = false,
        [FromQuery] string? status = null,
        [FromQuery(Name = "listing_id")] Guid? listingId = null,
        [FromQuery] string? cursor = null,
        [FromQuery] int limit = ChatRules.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        ChatConversationStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseStatus(status, out var resolved))
            {
                return BadRequest(ChatProblemFactory.FromApplicationError(
                    new Ports.Models.Common.ApplicationError(
                        "invalid_chat_status",
                        "status must be one of: ai_active, handoff_pending, landlord_active, closed.")));
            }

            parsedStatus = resolved;
        }

        var userId = User.GetUserId();
        var result = await chatUseCase.GetConversationsAsync(
            userId,
            asLandlord,
            parsedStatus,
            listingId,
            cursor,
            limit,
            cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value)
            : ToProblem(result.Error!);
    }

    [HttpGet("api/v1/chat/conversations/{conversationId:guid}")]
    [ProducesResponseType<ChatConversationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetConversation(
        Guid conversationId,
        CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        var result = await chatUseCase.GetConversationAsync(
            conversationId,
            userId,
            cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value)
            : ToProblem(result.Error!);
    }

    [HttpGet("api/v1/chat/conversations/{conversationId:guid}/messages")]
    [ProducesResponseType<PagedResult<ChatMessageDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMessages(
        Guid conversationId,
        [FromQuery] string? cursor = null,
        [FromQuery] int limit = ChatRules.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var userId = User.GetUserId();
        var result = await chatUseCase.GetMessagesAsync(
            conversationId,
            userId,
            cursor,
            limit,
            cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value)
            : ToProblem(result.Error!);
    }

    [HttpPost("api/v1/chat/conversations/{conversationId:guid}/messages")]
    [EnableRateLimiting(ChatRateLimitPolicy.Name)]
    [ProducesResponseType<SendChatMessageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> SendMessage(
        Guid conversationId,
        [FromBody] SendChatMessageRequest request,
        CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        var displayName = User.GetDisplayName();
        var result = await chatUseCase.SendMessageAsync(
            conversationId,
            userId,
            string.IsNullOrWhiteSpace(displayName) ? "Người dùng" : displayName,
            request.Content,
            cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value)
            : ToProblem(result.Error!);
    }

    [HttpPost("api/v1/chat/conversations/{conversationId:guid}/handoff")]
    [ProducesResponseType<ChatConversationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RequestHandoff(
        Guid conversationId,
        [FromBody] RequestHandoffRequest? request,
        CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        var result = await chatUseCase.RequestHandoffAsync(
            conversationId,
            userId,
            request?.Reason,
            cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value)
            : ToProblem(result.Error!);
    }

    [HttpPost("api/v1/chat/conversations/{conversationId:guid}/close")]
    [ProducesResponseType<ChatConversationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CloseConversation(
        Guid conversationId,
        CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        var result = await chatUseCase.CloseConversationAsync(
            conversationId,
            userId,
            cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value)
            : ToProblem(result.Error!);
    }

    private ObjectResult ToProblem(Ports.Models.Common.ApplicationError error)
    {
        var problem = ChatProblemFactory.FromApplicationError(error);
        return StatusCode(problem.Status ?? StatusCodes.Status400BadRequest, problem);
    }

    private static bool TryParseStatus(string raw, out ChatConversationStatus status)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "ai_active":
                status = ChatConversationStatus.AiActive;
                return true;
            case "handoff_pending":
                status = ChatConversationStatus.HandoffPending;
                return true;
            case "landlord_active":
                status = ChatConversationStatus.LandlordActive;
                return true;
            case "closed":
                status = ChatConversationStatus.Closed;
                return true;
            default:
                return Enum.TryParse(raw, ignoreCase: true, out status);
        }
    }
}
