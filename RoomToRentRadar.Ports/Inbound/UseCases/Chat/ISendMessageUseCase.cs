using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Chat;

/// <summary>Sends an idempotent text message inside a conversation (US14 AC2, BR-CHT-02..07, <c>operationId: sendMessage</c>).</summary>
public interface ISendMessageUseCase
{
    Task<MessageDto> ExecuteAsync(string senderId, string conversationId, SendMessageRequest request, CancellationToken ct = default);
}
