namespace RoomToRentRadar.Ports.Inbound.UseCases.Chat;

/// <summary>Marks a conversation as read up to the current server time for the caller (US14 AC3, BR-CHT-02/06, <c>operationId: markConversationRead</c>).</summary>
public interface IMarkConversationReadUseCase
{
    Task ExecuteAsync(string userId, string conversationId, CancellationToken ct = default);
}
