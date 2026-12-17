using System.Text.Json.Serialization;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.Chat;

namespace RoomToRentRadar.Services.Chat;

/// <summary>HTTP-backed read and write operations for messages in one conversation.</summary>
public sealed class MessageService(IApiClient apiClient) : IMessageService
{
    private const int MaxPageSize = 50;
    private const int MaxMessageLength = 2_000;

    public Task<ChatResult<PagedMessagesResult>> GetMessagesAsync(
        string conversationId,
        int limit = 20,
        long? beforeSequence = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(conversationId) || limit is < 1 or > MaxPageSize || beforeSequence is <= 0)
        {
            return Task.FromResult(ChatResult<PagedMessagesResult>.Failure("The message page request is invalid.", isValidationError: true));
        }

        var endpoint = $"api/conversations/{Uri.EscapeDataString(conversationId.Trim())}/messages?limit={limit}";
        if (beforeSequence is { } sequence)
        {
            endpoint += $"&beforeSequence={sequence}";
        }

        return ConversationService.ExecuteAsync(
            () => apiClient.GetAsync<PagedMessagesResponse>(endpoint, cancellationToken),
            response => new PagedMessagesResult(
                (response.Items ?? []).Select(MapMessage).ToArray(),
                response.HasMore,
                response.NextBeforeSequence),
            cancellationToken);
    }

    public Task<ChatResult<ChatMessageModel>> SendMessageAsync(
        string conversationId,
        string clientMessageId,
        string content,
        CancellationToken cancellationToken = default)
    {
        var normalizedContent = content?.Trim();
        if (string.IsNullOrWhiteSpace(conversationId) || string.IsNullOrWhiteSpace(clientMessageId) ||
            string.IsNullOrWhiteSpace(normalizedContent) || normalizedContent.Length > MaxMessageLength)
        {
            return Task.FromResult(ChatResult<ChatMessageModel>.Failure("A message must contain between 1 and 2000 characters.", isValidationError: true));
        }

        return ConversationService.ExecuteAsync(
            () => apiClient.PostAsync<SendMessageRequest, MessageResponse>(
                $"api/conversations/{Uri.EscapeDataString(conversationId.Trim())}/messages",
                new SendMessageRequest(clientMessageId.Trim(), normalizedContent),
                cancellationToken),
            MapMessage, cancellationToken);
    }

    private static ChatMessageModel MapMessage(MessageResponse response) => new(
        response.Id, response.ConversationId, response.SenderId, response.Content,
        response.Sequence, response.SentAt, response.ClientMessageId);

    private sealed record SendMessageRequest(
        [property: JsonPropertyName("clientMessageId")] string ClientMessageId,
        [property: JsonPropertyName("content")] string Content);
    private sealed record MessageResponse(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("conversationId")] string ConversationId,
        [property: JsonPropertyName("senderId")] Guid SenderId,
        [property: JsonPropertyName("content")] string Content,
        [property: JsonPropertyName("sequence")] long Sequence,
        [property: JsonPropertyName("sentAt")] DateTimeOffset SentAt,
        [property: JsonPropertyName("clientMessageId")] string? ClientMessageId);
    private sealed record PagedMessagesResponse(
        [property: JsonPropertyName("items")] IReadOnlyList<MessageResponse>? Items,
        [property: JsonPropertyName("hasMore")] bool HasMore,
        [property: JsonPropertyName("nextBeforeSequence")] long? NextBeforeSequence);
}
