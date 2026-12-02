using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Chat;

/// <summary>Gets one conversation header for a participant (US14, BR-CHT-02, <c>operationId: getConversation</c>).</summary>
public interface IGetConversationUseCase
{
    Task<ConversationDto> ExecuteAsync(string userId, string conversationId, CancellationToken ct = default);
}
