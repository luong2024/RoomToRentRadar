using RoomToRentRadar.Application.Assistant;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;
using RoomToRentRadar.Ports.Inbound.UseCases.Assistant;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Assistant;

public sealed class ConfirmAssistantActionUseCase : IConfirmAssistantActionUseCase
{
    private readonly IAssistantPendingActionRepository _pendingActions;
    private readonly IAiToolRegistry _registry;
    private readonly IAiToolExecutor _toolExecutor;
    private readonly IUnitOfWork _unitOfWork;
    private readonly AiAuditHelper _audit;
    private readonly IClock _clock;

    public ConfirmAssistantActionUseCase(
        IAssistantPendingActionRepository pendingActions,
        IAiToolRegistry registry,
        IAiToolExecutor toolExecutor,
        IUnitOfWork unitOfWork,
        AiAuditHelper audit,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(pendingActions);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(toolExecutor);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(clock);

        _pendingActions = pendingActions;
        _registry = registry;
        _toolExecutor = toolExecutor;
        _unitOfWork = unitOfWork;
        _audit = audit;
        _clock = clock;
    }

    public async Task<AssistantActionExecutionDto> ExecuteAsync(
        ConfirmAssistantActionCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var action = await _pendingActions.GetByIdAsync(command.ActionId, ct);
        if (action is null)
        {
            throw new AiActionNotFoundException($"Pending AI action '{command.ActionId}' was not found.");
        }

        var nowUtc = new DateTimeOffset(_clock.UtcNow, TimeSpan.Zero);
        var context = new AiExecutionContext(
            command.ActorUserId,
            command.EffectiveRole,
            command.IsVerifiedLandlord,
            command.Locale);

        try
        {
            action.EnsureCanConfirm(command.ActorUserId, nowUtc);
            // BR-AI-01: re-validate role/tool permission inside audit-logged block.
            _registry.EnsureToolAllowed(context, action.ToolName);
        }
        catch (AiActionExpiredException)
        {
            if (action.Status == AssistantPendingActionStatus.Pending)
            {
                var expectedVersion = action.Version;
                action.MarkExpired(nowUtc);
                await _pendingActions.TryUpdateAsync(action, expectedVersion, ct);
            }

            throw;
        }
        catch (AiToolForbiddenException ex)
        {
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

        var expectedBeforeConfirm = action.Version;
        AiConfirmedWriteResult? execution = null;

        // BR-AI-02 / GUARDRAILS §1.5.2: claim pending action and execute target write atomically.
        await _unitOfWork.ExecuteAsync(async innerCt =>
        {
            action.Confirm(command.ActorUserId, nowUtc);
            var updated = await _pendingActions.TryUpdateAsync(action, expectedBeforeConfirm, innerCt);
            if (!updated)
            {
                throw new AiActionAlreadyResolvedException($"Pending AI action '{action.Id}' was already resolved.");
            }

            execution = await _toolExecutor.ExecuteConfirmedWriteAsync(context, action, innerCt);
        }, ct);

        await _audit.TryLogAsync(
            context,
            "AI_ACTION_CONFIRMED",
            "AssistantPendingAction",
            action.Id,
            new { toolName = action.ToolName, targetEntityId = action.TargetEntityId },
            isSuccess: true,
            ct: ct);

        return new AssistantActionExecutionDto(
            action.Id,
            action.Status,
            execution!.Reply,
            execution.ClientActions);
    }
}
