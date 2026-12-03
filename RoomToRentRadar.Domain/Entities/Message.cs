using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Append-only text message inside a conversation
/// (<c>docs/erd.md</c> §4.18, US14 AC2/AC4, BR-CHT-03..04).
/// </summary>
public sealed class Message
{
    public const int BodyMinLength = 1;
    public const int BodyMaxLength = 2000;

    public string Id { get; private set; }
    public string ConversationId { get; private set; }
    public string SenderId { get; private set; }
    public string ClientMessageId { get; private set; }
    public string Body { get; private set; }
    public DateTime SentAtUtc { get; private set; }

    private Message(
        string id,
        string conversationId,
        string senderId,
        string clientMessageId,
        string body,
        DateTime sentAtUtc)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new DomainValidationException("Message Id is required.");
        }

        if (string.IsNullOrWhiteSpace(conversationId))
        {
            throw new DomainValidationException("ConversationId is required.");
        }

        if (string.IsNullOrWhiteSpace(senderId))
        {
            throw new DomainValidationException("SenderId is required.");
        }

        if (string.IsNullOrWhiteSpace(clientMessageId) || !Guid.TryParse(clientMessageId.Trim(), out var parsedClientId))
        {
            throw new DomainValidationException("ClientMessageId must be a valid UUID.");
        }

        var trimmedBody = body?.Trim() ?? string.Empty;
        if (trimmedBody.Length < BodyMinLength || trimmedBody.Length > BodyMaxLength)
        {
            throw new DomainValidationException(
                $"Message body must be between {BodyMinLength} and {BodyMaxLength} characters.");
        }

        Id = id.Trim();
        ConversationId = conversationId.Trim();
        SenderId = senderId.Trim();
        ClientMessageId = parsedClientId.ToString("D");
        Body = trimmedBody;
        SentAtUtc = NormalizeUtc(sentAtUtc);
    }

    public static Message Create(
        string conversationId,
        string senderId,
        string clientMessageId,
        string body,
        DateTime? utcNow = null) =>
        new(
            id: Guid.NewGuid().ToString("N"),
            conversationId: conversationId,
            senderId: senderId,
            clientMessageId: clientMessageId,
            body: body,
            sentAtUtc: utcNow ?? DateTime.UtcNow);

    public static Message Reconstitute(
        string id,
        string conversationId,
        string senderId,
        string clientMessageId,
        string body,
        DateTime sentAtUtc) =>
        new(id, conversationId, senderId, clientMessageId, body, sentAtUtc);

    private static DateTime NormalizeUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
}
