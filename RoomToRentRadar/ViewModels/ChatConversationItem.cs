using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.ViewModels;

public sealed class ChatConversationItem
{
    public ChatConversationItem(ChatConversationSummaryDto dto, bool asLandlord)
    {
        Id = dto.Id;
        ListingId = dto.ListingId;
        ListingTitle = dto.ListingTitle;
        CounterpartName = asLandlord ? dto.StudentName : dto.LandlordName;
        Status = dto.Status;
        HandoffReason = dto.HandoffReason;
        LastMessagePreview = string.IsNullOrWhiteSpace(dto.LastMessagePreview)
            ? "Chưa có tin nhắn"
            : dto.LastMessagePreview;
        LastMessageAt = dto.LastMessageAt;
    }

    public Guid Id { get; }
    public Guid ListingId { get; }
    public string ListingTitle { get; }
    public string CounterpartName { get; }
    public ChatConversationStatus Status { get; }
    public string? HandoffReason { get; }
    public string LastMessagePreview { get; }
    public DateTime LastMessageAt { get; }

    public bool IsHandoffPending => Status == ChatConversationStatus.HandoffPending;

    public string StatusBadgeText => Status switch
    {
        ChatConversationStatus.AiActive => "AI đang hỗ trợ",
        ChatConversationStatus.HandoffPending => "Chờ chủ nhà",
        ChatConversationStatus.LandlordActive => "Đang chat",
        ChatConversationStatus.Closed => "Đã đóng",
        _ => string.Empty
    };

    public string TimeText => LastMessageAt.ToLocalTime().ToString("dd/MM HH:mm");
}
