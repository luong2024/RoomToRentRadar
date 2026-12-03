using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Ports.Inbound.UseCases.Chat;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// In-app chat REST endpoints (US14, UC-17, BR-CHT-01..07).
/// </summary>
[ApiController]
[Authorize]
public sealed class ConversationsController : ControllerBase
{
    private readonly IStartConversationUseCase _startConversationUseCase;
    private readonly IListMyConversationsUseCase _listMyConversationsUseCase;
    private readonly IGetConversationUseCase _getConversationUseCase;
    private readonly IGetConversationMessagesUseCase _getConversationMessagesUseCase;
    private readonly ISendMessageUseCase _sendMessageUseCase;
    private readonly IMarkConversationReadUseCase _markConversationReadUseCase;

    public ConversationsController(
        IStartConversationUseCase startConversationUseCase,
        IListMyConversationsUseCase listMyConversationsUseCase,
        IGetConversationUseCase getConversationUseCase,
        IGetConversationMessagesUseCase getConversationMessagesUseCase,
        ISendMessageUseCase sendMessageUseCase,
        IMarkConversationReadUseCase markConversationReadUseCase)
    {
        _startConversationUseCase = startConversationUseCase ?? throw new ArgumentNullException(nameof(startConversationUseCase));
        _listMyConversationsUseCase = listMyConversationsUseCase ?? throw new ArgumentNullException(nameof(listMyConversationsUseCase));
        _getConversationUseCase = getConversationUseCase ?? throw new ArgumentNullException(nameof(getConversationUseCase));
        _getConversationMessagesUseCase = getConversationMessagesUseCase ?? throw new ArgumentNullException(nameof(getConversationMessagesUseCase));
        _sendMessageUseCase = sendMessageUseCase ?? throw new ArgumentNullException(nameof(sendMessageUseCase));
        _markConversationReadUseCase = markConversationReadUseCase ?? throw new ArgumentNullException(nameof(markConversationReadUseCase));
    }

    [HttpPost("/api/rooms/{roomId}/conversations")]
    [Authorize(Policy = AuthorizationPolicies.StudentPolicy)]
    [ProducesResponseType(typeof(ConversationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ConversationDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ConversationDto>> StartConversation(
        string roomId,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        var result = await _startConversationUseCase.ExecuteAsync(userId, roomId, ct);
        if (result.Created)
        {
            return Created($"/api/conversations/{result.Conversation.Id}", result.Conversation);
        }

        return Ok(result.Conversation);
    }

    [HttpGet("/api/me/conversations")]
    [ProducesResponseType(typeof(PagedResult<ConversationDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<ConversationDto>>> ListMyConversations(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        var result = await _listMyConversationsUseCase.ExecuteAsync(userId, pageNumber, pageSize, ct);
        return Ok(result);
    }

    [HttpGet("/api/conversations/{conversationId}")]
    [ProducesResponseType(typeof(ConversationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ConversationDto>> GetConversation(
        string conversationId,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        var result = await _getConversationUseCase.ExecuteAsync(userId, conversationId, ct);
        return Ok(result);
    }

    [HttpGet("/api/conversations/{conversationId}/messages")]
    [ProducesResponseType(typeof(MessagePage), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MessagePage>> GetConversationMessages(
        string conversationId,
        [FromQuery] string? before = null,
        [FromQuery] int limit = 30,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        var result = await _getConversationMessagesUseCase.ExecuteAsync(userId, conversationId, before, limit, ct);
        return Ok(result);
    }

    [HttpPost("/api/conversations/{conversationId}/messages")]
    [EnableRateLimiting("chat")]
    [ProducesResponseType(typeof(MessageDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<MessageDto>> SendMessage(
        string conversationId,
        [FromBody] SendMessageRequest request,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        var result = await _sendMessageUseCase.ExecuteAsync(userId, conversationId, request, ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpPost("/api/conversations/{conversationId}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkConversationRead(
        string conversationId,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        await _markConversationReadUseCase.ExecuteAsync(userId, conversationId, ct);
        return NoContent();
    }
}
