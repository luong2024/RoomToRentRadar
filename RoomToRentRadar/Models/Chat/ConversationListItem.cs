using CommunityToolkit.Mvvm.ComponentModel;

namespace RoomToRentRadar.Models.Chat;

/// <summary>Presentation-ready row for the conversations inbox.</summary>
public sealed partial class ConversationListItem : ObservableObject
{
    public ConversationListItem(ConversationSummaryModel conversation, ConversationRoomMetadata metadata)
    {
        ConversationId = conversation.Id;
        RoomId = conversation.RoomId;
        RoomTitle = metadata.RoomTitle;
        ThumbnailUrl = metadata.ThumbnailUrl;
        PriceText = metadata.PriceText;
        Preview = string.IsNullOrWhiteSpace(conversation.LastMessageContent)
            ? "No messages yet"
            : conversation.LastMessageContent;
        UpdatedAt = conversation.LastMessageAt ?? conversation.UpdatedAt;
        UnreadCount = conversation.UnreadCount;
    }

    public string ConversationId { get; }
    public string RoomId { get; }
    public string RoomTitle { get; }
    public string? ThumbnailUrl { get; }
    public string? PriceText { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnreadMessages))]
    [NotifyPropertyChangedFor(nameof(UnreadText))]
    [NotifyPropertyChangedFor(nameof(AccessibilityDescription))]
    public partial int UnreadCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibilityDescription))]
    public partial string Preview { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdatedAtText))]
    public partial DateTimeOffset UpdatedAt { get; set; }

    public bool HasUnreadMessages => UnreadCount > 0;
    public bool HasPrice => !string.IsNullOrWhiteSpace(PriceText);
    public string UnreadText => UnreadCount > 99 ? "99+" : UnreadCount.ToString();
    public string UpdatedAtText => UpdatedAt.LocalDateTime.Date == DateTime.Today
        ? UpdatedAt.LocalDateTime.ToString("t")
        : UpdatedAt.LocalDateTime.ToString("dd MMM");
    public string AccessibilityDescription => $"{RoomTitle}. {Preview}. {UnreadCount} unread messages.";
}
