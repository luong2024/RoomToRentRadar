using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.Domain.Entities;

public sealed class ChatMessage
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public ChatConversation? Conversation { get; set; }
    public ChatSenderRole SenderRole { get; set; }
    public Guid? SenderUserId { get; set; }
    public string SenderName { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public bool SuggestedHandoff { get; set; }
    public DateTime CreatedAt { get; set; }
}
