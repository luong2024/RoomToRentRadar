using RoomToRentRadar.Application.Assistant;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;
using RoomToRentRadar.Ports.Inbound.UseCases.Assistant;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Assistant;

public sealed class CancelAssistantActionUseCase : ICancelAssistantActionUseCase
{
    private readonly IAssistantPendingActionRepository _pendingActions;
    private readonly AiAuditHelper _audit;
    private readonly IClock _clock;

    public CancelAssistantActionUseCase(
        IAssistantPendingActionRepository pendingActions,
        AiAuditHelper audit,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(pendingActions);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(clock);

        _pendingActions = pendingActions;
        _audit = audit;
        _clock = clock;
    }

    public async Task<AssistantActionExecutionDto> ExecuteAsync(
        CancelAssistantActionCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var action = await _pendingActions.GetByIdAsync(command.ActionId, ct);
        if (action is null)
        {
            throw new AiActionNotFoundException($"Pending AI action '{command.ActionId}' was not found.");
        }

        var nowUtc = new DateTimeOffset(_clock.UtcNow, TimeSpan.Zero);
        // BR-AI-01: audit caller's actual JWT role, not the target action's role.
        var context = new AiExecutionContext(command.ActorUserId, command.EffectiveRole, false, command.Locale);
        var expectedVersion = action.Version;
        try
        {
            action.Cancel(command.ActorUserId, nowUtc);
        }
        catch (AiToolForbiddenException ex)
        {
            // BR-AI-01 / UC-51 E1: audit unauthorized action resolution attempt.
            await _audit.TryLogAsync(
                context,
                "AI_ACTION_FORBIDDEN",
                "AssistantPendingAction",
                action.Id,
                new { toolName = action.ToolName },
                isSuccess: false,
                errorMessage: ex.Message,
                ct: ct);
            throw;
        }

        var updated = await _pendingActions.TryUpdateAsync(action, expectedVersion, ct);
        if (!updated)
        {
            throw new AiActionAlreadyResolvedException($"Pending AI action '{action.Id}' was already resolved.");
        }

        await _audit.TryLogAsync(
            context,
            "AI_ACTION_CANCELLED",
            "AssistantPendingAction",
            action.Id,
            new { toolName = action.ToolName, targetEntityId = action.TargetEntityId },
            isSuccess: true,
            ct: ct);

        var reply = context.NormalizedLocale == "en"
            ? "Action cancelled. No changes were made."
            : "Đã hủy yêu cầu. Không có thay đổi nào được thực hiện.";

        return new AssistantActionExecutionDto(
            action.Id,
            AssistantPendingActionStatus.Cancelled,
            reply,
            Array.Empty<AssistantClientActionDto>());
    }
}
