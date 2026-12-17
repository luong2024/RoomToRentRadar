using RoomToRentRadar.Models.Chat;

namespace RoomToRentRadar.Services.Chat;

/// <summary>
/// Segregated contract for reading and sending conversation messages.
/// </summary>
public interface IMessageService
{
    Task<ChatResult<PagedMessagesResult>> GetMessagesAsync(
        string conversationId,
        int limit = 20,
        long? beforeSequence = null,
        CancellationToken cancellationToken = default);

    Task<ChatResult<ChatMessageModel>> SendMessageAsync(
        string conversationId,
        string clientMessageId,
        string content,
        CancellationToken cancellationToken = default);
}
