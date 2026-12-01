using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// An immutable, persisted message belonging to one conversation.
/// </summary>
public sealed class Message
{
    public const int MaxContentLength = 2_000;
    public const int MaxClientMessageIdLength = 128;

    private Message()
    {
    }

    public string Id { get; private set; } = string.Empty;
    public string ClientMessageId { get; private set; } = string.Empty;
    public string ConversationId { get; private set; } = string.Empty;
    public Guid SenderId { get; private set; }
    public string Content { get; private set; } = string.Empty;
    public long Sequence { get; private set; }
    public DateTimeOffset SentAt { get; private set; }

    public static Message Create(
        string conversationId,
        Guid senderId,
        string clientMessageId,
        string content,
        long sequence,
        DateTimeOffset sentAt)
    {
        var canonicalConversationId = ValidateConversationId(conversationId);
        var canonicalClientMessageId = ValidateClientMessageId(clientMessageId);
        var canonicalContent = ValidateContent(content);
        if (senderId == Guid.Empty)
        {
            throw new InvalidMessageException("Sender identifier is required.");
        }

        if (sequence <= 0)
        {
            throw new InvalidMessageException("Message sequence must be greater than zero.");
        }

        return new Message
        {
            Id = BuildId(canonicalConversationId, senderId, canonicalClientMessageId),
            ClientMessageId = canonicalClientMessageId,
            ConversationId = canonicalConversationId,
            SenderId = senderId,
            Content = canonicalContent,
            Sequence = sequence,
            SentAt = sentAt
        };
    }

    public static Message Reconstitute(
        string id,
        string conversationId,
        Guid senderId,
        string clientMessageId,
        string content,
        long sequence,
        DateTimeOffset sentAt)
    {
        var message = Create(conversationId, senderId, clientMessageId, content, sequence, sentAt);
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new InvalidMessageException("Message identifier is required.");
        }

        message.Id = id;
        return message;
    }

    public static string BuildId(string conversationId, Guid senderId, string clientMessageId)
    {
        var value = $"{ValidateConversationId(conversationId)}|{senderId:D}|{ValidateClientMessageId(clientMessageId)}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return $"message-{Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    private static string ValidateConversationId(string? conversationId)
    {
        var canonicalId = conversationId?.Trim();
        if (string.IsNullOrWhiteSpace(canonicalId))
        {
            throw new InvalidMessageException("Conversation identifier is required.");
        }

        return canonicalId;
    }

    private static string ValidateClientMessageId(string? clientMessageId)
    {
        var canonicalId = clientMessageId?.Trim();
        if (string.IsNullOrWhiteSpace(canonicalId) || canonicalId.Length > MaxClientMessageIdLength)
        {
            throw new InvalidMessageException($"Client message identifier is required and must not exceed {MaxClientMessageIdLength} characters.");
        }

        return canonicalId;
    }

    private static string ValidateContent(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new InvalidMessageException("Message content must not be empty.");
        }

        if (content.Length > MaxContentLength)
        {
            throw new InvalidMessageException($"Message content must not exceed {MaxContentLength} characters.");
        }

        return content;
    }
}
