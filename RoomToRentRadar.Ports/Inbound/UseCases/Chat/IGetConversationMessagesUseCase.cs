using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Chat;

/// <summary>Loads keyset-paged message history newest-first for a participant (US14 AC4, BR-CHT-02, <c>operationId: getConversationMessages</c>).</summary>
public interface IGetConversationMessagesUseCase
{
    Task<MessagePage> ExecuteAsync(string userId, string conversationId, string? before = null, int limit = 30, CancellationToken ct = default);
}
