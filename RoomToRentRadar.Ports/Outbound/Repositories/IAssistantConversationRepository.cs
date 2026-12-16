using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>Persistence port for authenticated users' AI Assistant conversations and messages (docs/erd.md §4.21–§4.22).</summary>
public interface IAssistantConversationRepository
{
    Task<AssistantConversation?> GetByIdForUserAsync(string conversationId, string userId, CancellationToken ct = default);

    Task<(IReadOnlyList<AssistantConversation> Items, int TotalCount)> ListForUserAsync(
        string userId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);

    Task<(IReadOnlyList<AssistantMessage> Items, int TotalCount)> ListMessagesAsync(
        string conversationId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);

    Task<IReadOnlyList<AssistantMessage>> GetRecentMessagesAsync(
        string conversationId,
        int maxCount,
        CancellationToken ct = default);

    Task AddConversationAsync(AssistantConversation conversation, CancellationToken ct = default);

    Task UpdateConversationAsync(AssistantConversation conversation, CancellationToken ct = default);

    Task AddMessageAsync(AssistantMessage message, CancellationToken ct = default);
}
