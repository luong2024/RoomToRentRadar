using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;
using RoomToRentRadar.Ports.Inbound.UseCases.Assistant;

namespace RoomToRentRadar.Api.Controllers;

[ApiController]
[Route("api/assistant")]
public sealed class AssistantController : ControllerBase
{
    private readonly ISendAssistantMessageUseCase _sendMessage;
    private readonly IConfirmAssistantActionUseCase _confirmAction;
    private readonly ICancelAssistantActionUseCase _cancelAction;
    private readonly IListAssistantConversationsUseCase _listConversations;
    private readonly IGetAssistantConversationMessagesUseCase _getMessages;

    public AssistantController(
        ISendAssistantMessageUseCase sendMessage,
        IConfirmAssistantActionUseCase confirmAction,
        ICancelAssistantActionUseCase cancelAction,
        IListAssistantConversationsUseCase listConversations,
        IGetAssistantConversationMessagesUseCase getMessages)
    {
        ArgumentNullException.ThrowIfNull(sendMessage);
        ArgumentNullException.ThrowIfNull(confirmAction);
        ArgumentNullException.ThrowIfNull(cancelAction);
        ArgumentNullException.ThrowIfNull(listConversations);
        ArgumentNullException.ThrowIfNull(getMessages);

        _sendMessage = sendMessage;
        _confirmAction = confirmAction;
        _cancelAction = cancelAction;
        _listConversations = listConversations;
        _getMessages = getMessages;
    }

    [HttpPost("messages")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AssistantMessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AssistantMessageResponseDto>> SendMessage(
        [FromBody] SendAssistantMessageRequest request,
        CancellationToken ct = default)
    {
        var (userId, role, isVerifiedLandlord) = ResolveCaller(User);
        var command = new SendAssistantMessageCommand(userId, role, isVerifiedLandlord, request);
        var response = await _sendMessage.ExecuteAsync(command, ct);
        return Ok(response);
    }

    [HttpGet("conversations")]
    [Authorize]
    [ProducesResponseType(typeof(PagedResult<AssistantConversationSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<AssistantConversationSummaryDto>>> ListConversations(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        var result = await _listConversations.ExecuteAsync(
            new ListAssistantConversationsQuery(userId, pageNumber, pageSize),
            ct);
        return Ok(result);
    }

    [HttpGet("conversations/{conversationId}/messages")]
    [Authorize]
    [ProducesResponseType(typeof(PagedResult<AssistantMessageItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResult<AssistantMessageItemDto>>> GetConversationMessages(
        string conversationId,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        var result = await _getMessages.ExecuteAsync(
            new GetAssistantConversationMessagesQuery(userId, conversationId, pageNumber, pageSize),
            ct);
        return Ok(result);
    }

    [HttpPost("actions/{actionId}/confirm")]
    [Authorize]
    [ProducesResponseType(typeof(AssistantActionExecutionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status410Gone)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    public async Task<ActionResult<AssistantActionExecutionDto>> ConfirmAction(
        string actionId,
        [FromQuery] string locale = "vi",
        CancellationToken ct = default)
    {
        var (userId, role, isVerifiedLandlord) = ResolveCaller(User);
        var requiredUserId = userId ?? User.GetRequiredUserId();
        var result = await _confirmAction.ExecuteAsync(
            new ConfirmAssistantActionCommand(actionId, requiredUserId, role, isVerifiedLandlord, locale),
            ct);
        return Ok(result);
    }

    [HttpPost("actions/{actionId}/cancel")]
    [Authorize]
    [ProducesResponseType(typeof(AssistantActionExecutionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AssistantActionExecutionDto>> CancelAction(
        string actionId,
        [FromQuery] string locale = "vi",
        CancellationToken ct = default)
    {
        var (userId, role, _) = ResolveCaller(User);
        var requiredUserId = userId ?? User.GetRequiredUserId();
        var result = await _cancelAction.ExecuteAsync(
            new CancelAssistantActionCommand(actionId, requiredUserId, role, locale),
            ct);
        return Ok(result);
    }

    private static (string? UserId, AssistantEffectiveRole Role, bool IsVerifiedLandlord) ResolveCaller(
        ClaimsPrincipal? principal)
    {
        if (!principal.IsAuthenticatedUser())
        {
            return (null, AssistantEffectiveRole.Guest, false);
        }

        var userId = principal.GetRequiredUserId();

        if (principal.HasRole(UserRole.Admin))
        {
            return (userId, AssistantEffectiveRole.Admin, false);
        }

        if (principal.HasRole(UserRole.Landlord))
        {
            return (userId, AssistantEffectiveRole.Landlord, principal.CanPublishListing());
        }

        return (userId, AssistantEffectiveRole.Student, false);
    }
}
