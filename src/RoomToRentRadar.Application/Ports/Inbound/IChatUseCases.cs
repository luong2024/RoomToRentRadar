using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Application.Ports.Inbound;

public interface ICreateConversationUseCase
{
    Task<ConversationResponse> ExecuteAsync(Guid tenantId, string roomId, CancellationToken cancellationToken = default);
}

public interface IGetConversationsUseCase
{
    Task<PagedConversationsResponse> ExecuteAsync(Guid userId, int limit, DateTimeOffset? beforeUpdatedAt, string? beforeId, CancellationToken cancellationToken = default);
}

public interface IGetConversationDetailUseCase
{
    Task<ConversationResponse> ExecuteAsync(Guid userId, string conversationId, CancellationToken cancellationToken = default);
}

public interface IGetMessagesUseCase
{
    Task<PagedMessagesResponse> ExecuteAsync(Guid userId, string conversationId, int limit, long? beforeSequence, CancellationToken cancellationToken = default);
}

public interface ISendMessageUseCase
{
    Task<MessageResponse> ExecuteAsync(Guid senderId, string conversationId, string clientMessageId, string content, CancellationToken cancellationToken = default);
}

public interface IMarkConversationAsReadUseCase
{
    Task<ConversationResponse> ExecuteAsync(Guid userId, string conversationId, long lastReadSequence, CancellationToken cancellationToken = default);
}

public interface IGetUnreadCountUseCase
{
    Task<UnreadCountResponse> ExecuteAsync(Guid userId, CancellationToken cancellationToken = default);
}
