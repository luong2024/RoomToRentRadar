using RoomToRentRadar.Application.Assistant;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;
using RoomToRentRadar.Ports.Inbound.UseCases.Assistant;
using RoomToRentRadar.Ports.Inbound.UseCases.Campuses;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Assistant;

public sealed class SendAssistantMessageUseCase : ISendAssistantMessageUseCase
{
    private const int MaxMessageLength = 1000;
    private const int MaxHistoryMessages = 10;
    private const int MaxHistoryTurnLength = 2000;
    private const int MaxCurrentRouteLength = 100;
    private const int MaxToolRounds = 3;

    private readonly IAiAssistantProviderPort _provider;
    private readonly IAiToolRegistry _registry;
    private readonly AiSystemPromptBuilder _promptBuilder;
    private readonly IAiToolExecutor _toolExecutor;
    private readonly IAssistantConversationRepository _conversations;
    private readonly IAssistantPendingActionRepository _pendingActions;
    private readonly IListCampusesUseCase _listCampuses;
    private readonly IUnitOfWork _unitOfWork;
    private readonly AiAuditHelper _audit;
    private readonly IClock _clock;

    public SendAssistantMessageUseCase(
        IAiAssistantProviderPort provider,
        IAiToolRegistry registry,
        AiSystemPromptBuilder promptBuilder,
        IAiToolExecutor toolExecutor,
        IAssistantConversationRepository conversations,
        IAssistantPendingActionRepository pendingActions,
        IListCampusesUseCase listCampuses,
        IUnitOfWork unitOfWork,
        AiAuditHelper audit,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(promptBuilder);
        ArgumentNullException.ThrowIfNull(toolExecutor);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(pendingActions);
        ArgumentNullException.ThrowIfNull(listCampuses);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(clock);

        _provider = provider;
        _registry = registry;
        _promptBuilder = promptBuilder;
        _toolExecutor = toolExecutor;
        _conversations = conversations;
        _pendingActions = pendingActions;
        _listCampuses = listCampuses;
        _unitOfWork = unitOfWork;
        _audit = audit;
        _clock = clock;
    }

    public async Task<AssistantMessageResponseDto> ExecuteAsync(
        SendAssistantMessageCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Request);

        var messageText = command.Request.Message?.Trim();
        if (string.IsNullOrWhiteSpace(messageText))
        {
            throw new DomainValidationException("Message is required.");
        }

        if (messageText.Length > MaxMessageLength)
        {
            throw new DomainValidationException($"Message must not exceed {MaxMessageLength} characters.");
        }

        // BR-AI-06 / openapi.yaml: validate currentRoute (maxLength=100, single-line route whitelist).
        var validatedRoute = ValidateCurrentRoute(command.Request.CurrentRoute);

        var nowUtc = new DateTimeOffset(_clock.UtcNow, TimeSpan.Zero);
        var context = new AiExecutionContext(
            command.ActorUserId,
            command.EffectiveRole,
            command.IsVerifiedLandlord,
            command.Request.Locale,
            validatedRoute);

        AssistantConversation? conversation = null;
        var isNewConversation = false;
        var providerMessages = new List<AiProviderMessage>();

        if (context.IsAuthenticated && !string.IsNullOrWhiteSpace(context.UserId))
        {
            if (!string.IsNullOrWhiteSpace(command.Request.ConversationId))
            {
                conversation = await _conversations.GetByIdForUserAsync(
                    command.Request.ConversationId.Trim(),
                    context.UserId,
                    ct);
                if (conversation is null)
                {
                    throw new EntityNotFoundException("NOT_FOUND", "Assistant conversation was not found.");
                }

                var recent = await _conversations.GetRecentMessagesAsync(conversation.Id, MaxHistoryMessages, ct);
                foreach (var item in recent)
                {
                    providerMessages.Add(new AiProviderMessage(
                        item.Sender == AssistantMessageSender.User
                            ? AiProviderMessageRole.User
                            : AiProviderMessageRole.Assistant,
                        item.Content));
                }
            }
            else
            {
                conversation = AssistantConversation.Create(
                    Guid.NewGuid().ToString("N"),
                    context.UserId,
                    messageText,
                    nowUtc);
                isNewConversation = true;
            }
        }
        else if (command.Request.History is { Count: > 0 })
        {
            // BR-AI-06 / openapi.yaml: cap guest history turn length at 2000 chars.
            var recentGuestTurns = command.Request.History
                .Where(h => h is not null && !string.IsNullOrWhiteSpace(h.Content))
                .TakeLast(MaxHistoryMessages);

            foreach (var turn in recentGuestTurns)
            {
                var trimmedTurn = turn.Content.Trim();
                if (trimmedTurn.Length > MaxHistoryTurnLength)
                {
                    throw new DomainValidationException(
                        $"History turn content must not exceed {MaxHistoryTurnLength} characters.");
                }

                providerMessages.Add(new AiProviderMessage(
                    turn.Sender == AssistantMessageSender.User
                        ? AiProviderMessageRole.User
                        : AiProviderMessageRole.Assistant,
                    trimmedTurn));
            }
        }

        providerMessages.Add(new AiProviderMessage(AiProviderMessageRole.User, messageText));

        var campuses = await _listCampuses.ExecuteAsync(ct);
        var campusMap = campuses.ToDictionary(c => c.ShortName, c => c.Id, StringComparer.OrdinalIgnoreCase);
        var systemPrompt = _promptBuilder.Build(context, campusMap);
        var allowedTools = _registry.GetAllowedToolDefinitions(context);

        var clientActions = new List<AssistantClientActionDto>();
        AssistantPendingAction? proposedPendingAction = null;
        string? finalReply = null;

        for (var round = 0; round < MaxToolRounds; round++)
        {
            var providerResponse = await _provider.GenerateTurnAsync(
                new AiProviderRequest(systemPrompt, providerMessages, allowedTools),
                ct);

            if (!providerResponse.HasToolCalls)
            {
                finalReply = string.IsNullOrWhiteSpace(providerResponse.Text)
                    ? BuildDefaultReply(context)
                    : providerResponse.Text.Trim();
                break;
            }

            var stopLoopForConfirmation = false;
            var executedToolMessages = new List<AiProviderMessage>(providerResponse.ToolCalls.Count);
            foreach (var toolCall in providerResponse.ToolCalls)
            {
                try
                {
                    _registry.EnsureToolAllowed(context, toolCall.ToolName);
                }
                catch (AiToolForbiddenException ex)
                {
                    await _audit.TryLogAsync(
                        context,
                        "AI_TOOL_FORBIDDEN",
                        "AssistantTool",
                        toolCall.ToolName,
                        new { toolName = toolCall.ToolName, role = context.EffectiveRole.ToString() },
                        isSuccess: false,
                        errorMessage: ex.Message,
                        ct: ct);
                    throw;
                }

                var execution = await _toolExecutor.ExecuteAsync(context, toolCall, conversation?.Id, ct);

                if (execution.ClientAction is not null)
                {
                    clientActions.Add(execution.ClientAction);
                }

                if (execution.ProposedPendingAction is not null)
                {
                    proposedPendingAction = execution.ProposedPendingAction;
                    finalReply = BuildConfirmationPromptReply(context, proposedPendingAction);
                    stopLoopForConfirmation = true;
                    break;
                }

                executedToolMessages.Add(new AiProviderMessage(
                    AiProviderMessageRole.Tool,
                    execution.ToolOutputJson,
                    ToolName: toolCall.ToolName,
                    ToolCallId: toolCall.CallId));
            }

            if (stopLoopForConfirmation)
            {
                break;
            }

            // Preserve assistant tool_calls / functionCall turn before tool responses (Gemini & OpenAI protocol).
            providerMessages.Add(new AiProviderMessage(
                AiProviderMessageRole.Assistant,
                providerResponse.Text ?? string.Empty,
                ToolCalls: providerResponse.ToolCalls));
            providerMessages.AddRange(executedToolMessages);
        }

        if (finalReply is null && proposedPendingAction is null)
        {
            var synthesisResponse = await _provider.GenerateTurnAsync(
                new AiProviderRequest(systemPrompt, providerMessages, Array.Empty<AiToolDefinition>()),
                ct);
            if (!string.IsNullOrWhiteSpace(synthesisResponse.Text))
            {
                finalReply = synthesisResponse.Text.Trim();
            }
        }

        finalReply = TruncateReply(finalReply ?? BuildDefaultReply(context));

        string? assistantMessageId = null;
        if (conversation is not null)
        {
            var userMsg = AssistantMessage.Create(
                Guid.NewGuid().ToString("N"),
                conversation.Id,
                AssistantMessageSender.User,
                messageText,
                nowUtc);

            var assistantMsg = AssistantMessage.Create(
                Guid.NewGuid().ToString("N"),
                conversation.Id,
                AssistantMessageSender.Assistant,
                finalReply,
                nowUtc.AddMilliseconds(1),
                AiPendingActionMapper.SerializeClientActions(clientActions),
                proposedPendingAction?.Id);
            assistantMessageId = assistantMsg.Id;

            await _unitOfWork.ExecuteAsync(async innerCt =>
            {
                if (isNewConversation)
                {
                    await _conversations.AddConversationAsync(conversation, innerCt);
                }
                else
                {
                    conversation.Touch(nowUtc);
                    await _conversations.UpdateConversationAsync(conversation, innerCt);
                }

                await _conversations.AddMessageAsync(userMsg, innerCt);

                if (proposedPendingAction is not null)
                {
                    await _pendingActions.AddAsync(proposedPendingAction, innerCt);
                }

                await _conversations.AddMessageAsync(assistantMsg, innerCt);
            }, ct);
        }

        return new AssistantMessageResponseDto(
            ConversationId: conversation?.Id,
            MessageId: assistantMessageId,
            Reply: finalReply,
            EffectiveRole: context.EffectiveRole,
            ClientActions: clientActions,
            PendingAction: proposedPendingAction is null ? null : AiPendingActionMapper.ToDto(proposedPendingAction, nowUtc),
            QuickPrompts: _registry.GetQuickPrompts(context),
            IsFallback: false,
            CreatedAtUtc: nowUtc);
    }

    private static string BuildConfirmationPromptReply(AiExecutionContext context, AssistantPendingAction pending) =>
        context.NormalizedLocale == "en"
            ? $"I prepared this action for you: {pending.PreviewSummary} Please review the confirmation card below and tap Confirm to apply it."
            : $"Tôi đã chuẩn bị yêu cầu: {pending.PreviewSummary} Vui lòng kiểm tra thẻ xác nhận bên dưới và bấm Xác nhận để thực hiện.";

    private static string BuildDefaultReply(AiExecutionContext context) =>
        context.NormalizedLocale == "en"
            ? "Done. Please check the updated view or ask another question."
            : "Đã xong. Bạn hãy xem kết quả vừa cập nhật hoặc hỏi thêm nếu cần nhé.";

    private static string? ValidateCurrentRoute(string? currentRoute)
    {
        if (string.IsNullOrWhiteSpace(currentRoute))
        {
            return null;
        }

        var trimmed = currentRoute.Trim();
        if (trimmed.Length > MaxCurrentRouteLength)
        {
            throw new DomainValidationException($"CurrentRoute must not exceed {MaxCurrentRouteLength} characters.");
        }

        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch) || !(char.IsAsciiLetterOrDigit(ch) || ch is '/' or '-' or '_'))
            {
                throw new DomainValidationException("CurrentRoute contains invalid characters.");
            }
        }

        return trimmed;
    }

    private static string TruncateReply(string reply)
    {
        var trimmed = reply.Trim();
        return trimmed.Length <= AssistantMessage.MaxContentLength
            ? trimmed
            : string.Concat(trimmed.AsSpan(0, AssistantMessage.MaxContentLength - 1), "…");
    }
}
