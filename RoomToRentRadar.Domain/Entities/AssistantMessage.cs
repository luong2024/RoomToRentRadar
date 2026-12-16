using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Single persisted message inside an <see cref="Aggregates.AssistantConversation"/> (US17, docs/erd.md §4.22).
/// </summary>
public sealed class AssistantMessage
{
    public const int MaxContentLength = 4000;

    public string Id { get; private set; }
    public string ConversationId { get; private set; }
    public AssistantMessageSender Sender { get; private set; }
    public string Content { get; private set; }
    public string? ClientActionsJson { get; private set; }
    public string? PendingActionId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    private AssistantMessage(
        string id,
        string conversationId,
        AssistantMessageSender sender,
        string content,
        string? clientActionsJson,
        string? pendingActionId,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        ConversationId = conversationId;
        Sender = sender;
        Content = content;
        ClientActionsJson = clientActionsJson;
        PendingActionId = pendingActionId;
        CreatedAtUtc = createdAtUtc;
    }

    public static AssistantMessage Create(
        string id,
        string conversationId,
        AssistantMessageSender sender,
        string content,
        DateTimeOffset createdAtUtc,
        string? clientActionsJson = null,
        string? pendingActionId = null)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new DomainValidationException("Message Id is required.");
        }

        if (string.IsNullOrWhiteSpace(conversationId))
        {
            throw new DomainValidationException("ConversationId is required.");
        }

        if (!Enum.IsDefined(sender))
        {
            throw new DomainValidationException("Invalid message sender.");
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            throw new DomainValidationException("Message content is required.");
        }

        var trimmedContent = content.Trim();
        if (trimmedContent.Length > MaxContentLength)
        {
            throw new DomainValidationException($"Message content must not exceed {MaxContentLength} characters.");
        }

        return new AssistantMessage(
            id.Trim(),
            conversationId.Trim(),
            sender,
            trimmedContent,
            string.IsNullOrWhiteSpace(clientActionsJson) ? null : clientActionsJson,
            string.IsNullOrWhiteSpace(pendingActionId) ? null : pendingActionId.Trim(),
            createdAtUtc.ToUniversalTime());
    }

    public static AssistantMessage Rehydrate(
        string id,
        string conversationId,
        AssistantMessageSender sender,
        string content,
        string? clientActionsJson,
        string? pendingActionId,
        DateTimeOffset createdAtUtc) =>
        Create(id, conversationId, sender, content, createdAtUtc, clientActionsJson, pendingActionId);
}
