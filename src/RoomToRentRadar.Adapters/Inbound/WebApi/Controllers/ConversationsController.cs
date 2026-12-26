using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.RateLimiting;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.UseCases.Chat;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

[ApiController]
[Route("api/conversations")]
[Authorize(Policy = AuthorizationPolicies.VerifiedChatUser)]
[EnableRateLimiting(RateLimitingPolicies.Chat)]
[Produces("application/json")]
public sealed class ConversationsController : ControllerBase
{
    private readonly ICreateConversationUseCase _createConversation;
    private readonly IGetConversationsUseCase _getConversations;
    private readonly IGetConversationDetailUseCase _getConversationDetail;
    private readonly IGetMessagesUseCase _getMessages;
    private readonly ISendMessageUseCase _sendMessage;
    private readonly IMarkConversationAsReadUseCase _markAsRead;
    private readonly IGetUnreadCountUseCase _getUnreadCount;

    public ConversationsController(
        ICreateConversationUseCase createConversation,
        IGetConversationsUseCase getConversations,
        IGetConversationDetailUseCase getConversationDetail,
        IGetMessagesUseCase getMessages,
        ISendMessageUseCase sendMessage,
        IMarkConversationAsReadUseCase markAsRead,
        IGetUnreadCountUseCase getUnreadCount)
    {
        _createConversation = createConversation ?? throw new ArgumentNullException(nameof(createConversation));
        _getConversations = getConversations ?? throw new ArgumentNullException(nameof(getConversations));
        _getConversationDetail = getConversationDetail ?? throw new ArgumentNullException(nameof(getConversationDetail));
        _getMessages = getMessages ?? throw new ArgumentNullException(nameof(getMessages));
        _sendMessage = sendMessage ?? throw new ArgumentNullException(nameof(sendMessage));
        _markAsRead = markAsRead ?? throw new ArgumentNullException(nameof(markAsRead));
        _getUnreadCount = getUnreadCount ?? throw new ArgumentNullException(nameof(getUnreadCount));
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.StudentOnly)]
    [ProducesResponseType(typeof(ConversationResponse), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateConversation([FromBody] CreateConversationRequest? request, CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var failure))
        {
            return failure!;
        }

        if (request is null)
        {
            throw new RequestValidationException("request", "A conversation request is required.");
        }

        var conversation = await _createConversation.ExecuteAsync(userId, request.RoomId, cancellationToken);
        return CreatedAtAction(nameof(GetConversation), new { id = conversation.Id }, conversation);
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedConversationsResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetConversations([FromQuery] int limit = 0, [FromQuery] DateTimeOffset? beforeUpdatedAt = null, [FromQuery] string? beforeId = null, CancellationToken cancellationToken = default)
    {
        if (!TryGetCurrentUserId(out var userId, out var failure))
        {
            return failure!;
        }

        return Ok(await _getConversations.ExecuteAsync(userId, limit, beforeUpdatedAt, beforeId, cancellationToken));
    }

    [HttpGet("unread-count")]
    [ProducesResponseType(typeof(UnreadCountResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUnreadCount(CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var failure))
        {
            return failure!;
        }

        return Ok(await _getUnreadCount.ExecuteAsync(userId, cancellationToken));
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(ConversationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetConversation([FromRoute] string id, CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var failure))
        {
            return failure!;
        }

        return Ok(await _getConversationDetail.ExecuteAsync(userId, id, cancellationToken));
    }

    [HttpGet("{id}/messages")]
    [ProducesResponseType(typeof(PagedMessagesResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMessages([FromRoute] string id, [FromQuery] int limit = 0, [FromQuery] long? beforeSequence = null, CancellationToken cancellationToken = default)
    {
        if (!TryGetCurrentUserId(out var userId, out var failure))
        {
            return failure!;
        }

        return Ok(await _getMessages.ExecuteAsync(userId, id, limit, beforeSequence, cancellationToken));
    }

    [HttpPost("{id}/messages")]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status201Created)]
    public async Task<IActionResult> SendMessage([FromRoute] string id, [FromBody] SendMessageRequest? request, CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var failure))
        {
            return failure!;
        }

        if (request is null)
        {
            throw new RequestValidationException("request", "A message request is required.");
        }

        var message = await _sendMessage.ExecuteAsync(userId, id, request.ClientMessageId, request.Content, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, message);
    }

    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteConversation(
        [FromRoute] string id, [FromServices] DeleteConversationUseCase deleteConversation, CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var failure))
        {
            return failure!;
        }

        await deleteConversation.ExecuteAsync(userId, id, cancellationToken);
        return NoContent();
    }

    [HttpPatch("{id}/read")]
    [ProducesResponseType(typeof(ConversationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> MarkAsRead([FromRoute] string id, [FromBody] MarkConversationAsReadRequest? request, CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var failure))
        {
            return failure!;
        }

        if (request is null)
        {
            throw new RequestValidationException("request", "A read-position request is required.");
        }

        return Ok(await _markAsRead.ExecuteAsync(userId, id, request.LastReadSequence, cancellationToken));
    }

    private bool TryGetCurrentUserId(out Guid userId, out IActionResult? failure)
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (Guid.TryParse(value, out userId) && userId != Guid.Empty)
        {
            failure = null;
            return true;
        }

        userId = Guid.Empty;
        failure = Unauthorized(new ProblemDetails
        {
            Status = StatusCodes.Status401Unauthorized,
            Title = "Unauthorized",
            Detail = "A valid authenticated user identity is required."
        });
        return false;
    }
}
