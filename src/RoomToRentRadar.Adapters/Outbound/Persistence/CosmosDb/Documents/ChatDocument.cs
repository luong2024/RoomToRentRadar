using Newtonsoft.Json;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

public sealed class ChatDocument
{
    public const string ConversationType = "conversation";
    public const string MessageType = "message";

    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("type")]
    public string Type { get; set; } = string.Empty;

    [JsonProperty("conversationId")]
    public string ConversationId { get; set; } = string.Empty;

    [JsonProperty("roomId", NullValueHandling = NullValueHandling.Ignore)]
    public string? RoomId { get; set; }

    [JsonProperty("tenantId", NullValueHandling = NullValueHandling.Ignore)]
    public string? TenantId { get; set; }

    [JsonProperty("landlordId", NullValueHandling = NullValueHandling.Ignore)]
    public string? LandlordId { get; set; }

    [JsonProperty("lastMessageId", NullValueHandling = NullValueHandling.Ignore)]
    public string? LastMessageId { get; set; }

    [JsonProperty("lastMessageContent", NullValueHandling = NullValueHandling.Ignore)]
    public string? LastMessageContent { get; set; }

    [JsonProperty("lastMessageAt", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? LastMessageAt { get; set; }

    [JsonProperty("lastSequence", NullValueHandling = NullValueHandling.Ignore)]
    public long? LastSequence { get; set; }

    [JsonProperty("tenantLastReadSequence", NullValueHandling = NullValueHandling.Ignore)]
    public long? TenantLastReadSequence { get; set; }

    [JsonProperty("landlordLastReadSequence", NullValueHandling = NullValueHandling.Ignore)]
    public long? LandlordLastReadSequence { get; set; }

    [JsonProperty("tenantDeletedThrough", NullValueHandling = NullValueHandling.Ignore)]
    public long? TenantDeletedThrough { get; set; }

    [JsonProperty("landlordDeletedThrough", NullValueHandling = NullValueHandling.Ignore)]
    public long? LandlordDeletedThrough { get; set; }

    [JsonProperty("clientMessageId", NullValueHandling = NullValueHandling.Ignore)]
    public string? ClientMessageId { get; set; }

    [JsonProperty("senderId", NullValueHandling = NullValueHandling.Ignore)]
    public string? SenderId { get; set; }

    [JsonProperty("content", NullValueHandling = NullValueHandling.Ignore)]
    public string? Content { get; set; }

    [JsonProperty("sequence", NullValueHandling = NullValueHandling.Ignore)]
    public long? Sequence { get; set; }

    [JsonProperty("sentAt", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? SentAt { get; set; }

    [JsonProperty("createdAt", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? CreatedAt { get; set; }

    [JsonProperty("updatedAt", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? UpdatedAt { get; set; }

    [JsonProperty("_etag", NullValueHandling = NullValueHandling.Ignore)]
    public string? ETag { get; set; }

    public static ChatDocument FromConversation(Conversation conversation) => new()
    {
        Id = conversation.Id,
        Type = ConversationType,
        ConversationId = conversation.Id,
        RoomId = conversation.RoomId,
        TenantId = conversation.TenantId.ToString("D"),
        LandlordId = conversation.LandlordId.ToString("D"),
        LastMessageId = conversation.LastMessageId,
        LastMessageContent = conversation.LastMessageContent,
        LastMessageAt = conversation.LastMessageAt,
        LastSequence = conversation.LastSequence,
        TenantLastReadSequence = conversation.TenantLastReadSequence,
        LandlordLastReadSequence = conversation.LandlordLastReadSequence,
        TenantDeletedThrough = conversation.TenantDeletedThrough,
        LandlordDeletedThrough = conversation.LandlordDeletedThrough,
        CreatedAt = conversation.CreatedAt,
        UpdatedAt = conversation.UpdatedAt
    };

    public static ChatDocument FromMessage(Message message) => new()
    {
        Id = message.Id,
        Type = MessageType,
        ConversationId = message.ConversationId,
        ClientMessageId = message.ClientMessageId,
        SenderId = message.SenderId.ToString("D"),
        Content = message.Content,
        Sequence = message.Sequence,
        SentAt = message.SentAt
    };

    public Conversation ToConversation()
    {
        EnsureType(ConversationType);
        return Conversation.Reconstitute(
            Id,
            RoomId ?? string.Empty,
            ParseGuid(TenantId, "tenantId"),
            ParseGuid(LandlordId, "landlordId"),
            LastMessageId,
            LastMessageContent,
            LastMessageAt,
            LastSequence ?? 0,
            TenantLastReadSequence ?? 0,
            LandlordLastReadSequence ?? 0,
            CreatedAt ?? DateTimeOffset.MinValue,
            UpdatedAt ?? DateTimeOffset.MinValue,
            TenantDeletedThrough,
            LandlordDeletedThrough);
    }

    public Message ToMessage()
    {
        EnsureType(MessageType);
        return Message.Reconstitute(
            Id,
            ConversationId,
            ParseGuid(SenderId, "senderId"),
            ClientMessageId ?? string.Empty,
            Content ?? string.Empty,
            Sequence ?? 0,
            SentAt ?? DateTimeOffset.MinValue);
    }

    private void EnsureType(string expected)
    {
        if (!string.Equals(Type, expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Chat document '{Id}' is not a {expected} document.");
        }
    }

    private static Guid ParseGuid(string? value, string propertyName) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty
            ? id
            : throw new InvalidOperationException($"Chat document contains an invalid {propertyName}.");
}
