using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Ports.Inbound.UseCases.Chat;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Chat;

/// <summary>
/// Loads keyset-paged message history newest-first for a conversation participant
/// (US14 AC4, BR-CHT-02, <c>operationId: getConversationMessages</c>).
/// </summary>
public sealed class GetConversationMessagesUseCase : IGetConversationMessagesUseCase
{
    private readonly IConversationRepository _conversationRepository;
    private readonly IMessageRepository _messageRepository;

    public GetConversationMessagesUseCase(
        IConversationRepository conversationRepository,
        IMessageRepository messageRepository)
    {
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));
        _messageRepository = messageRepository ?? throw new ArgumentNullException(nameof(messageRepository));
    }

    public async Task<MessagePage> ExecuteAsync(
        string userId,
        string conversationId,
        string? before = null,
        int limit = 30,
        CancellationToken ct = default)
    {
        var conversation = await ChatRulesHelper
            .GetParticipantConversationOrThrowAsync(_conversationRepository, conversationId, userId, ct)
            .ConfigureAwait(false);

        if (limit < 1 || limit > ChatRulesHelper.MaxMessagePageSize)
        {
            throw new DomainValidationException(
                $"Limit must be between 1 and {ChatRulesHelper.MaxMessagePageSize}.",
                ProblemCodes.ValidationFailed);
        }

        DateTime? beforeSentAtUtc = null;
        string? beforeId = null;
        if (!string.IsNullOrWhiteSpace(before))
        {
            (beforeSentAtUtc, beforeId) = ChatRulesHelper.DecodeCursor(before);
        }

        var rows = await _messageRepository
            .ListPageAsync(conversation.Id, beforeSentAtUtc, beforeId, limit + 1, ct)
            .ConfigureAwait(false);

        var hasMore = rows.Count > limit;
        var pageItems = hasMore ? rows.Take(limit).ToList() : rows;
        var nextBefore = hasMore && pageItems.Count > 0
            ? ChatRulesHelper.EncodeCursor(pageItems[^1].SentAtUtc, pageItems[^1].Id)
            : null;

        return new MessagePage(
            Items: pageItems.Select(ChatMapper.ToDto).ToList(),
            NextBefore: nextBefore);
    }
}
