using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.Domain.Entities;

public sealed class ChatConversation
{
    public Guid Id { get; set; }
    public Guid ListingId { get; set; }
    public Listing? Listing { get; set; }
    public Guid StudentId { get; set; }
    public User? Student { get; set; }
    public Guid? LandlordId { get; set; }
    public User? Landlord { get; set; }
    public ChatConversationStatus Status { get; set; } = ChatConversationStatus.AiActive;
    public string? HandoffReason { get; set; }
    public DateTime? HandoffRequestedAt { get; set; }
    public DateTime LastMessageAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public ICollection<ChatMessage> Messages { get; set; } = [];
}
