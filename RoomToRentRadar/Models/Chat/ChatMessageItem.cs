using CommunityToolkit.Mvvm.ComponentModel;

namespace RoomToRentRadar.Models.Chat;

/// <summary>Display state for a persisted or optimistic message bubble.</summary>
public sealed partial class ChatMessageItem : ObservableObject
{
    public ChatMessageItem(ChatMessageModel message, bool isMine)
    {
        Id = message.Id;
        ClientMessageId = message.ClientMessageId;
        Content = message.Content;
        Sequence = message.Sequence;
        SentAt = message.SentAt;
        IsMine = isMine;
        DeliveryStatus = message.DeliveryStatus;
    }

    public string Id { get; private set; }
    public string? ClientMessageId { get; }
    public string Content { get; }
    public long Sequence { get; private set; }
    public DateTimeOffset SentAt { get; private set; }
    public bool IsMine { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSending))]
    [NotifyPropertyChangedFor(nameof(IsFailed))]
    public partial ChatMessageDeliveryStatus DeliveryStatus { get; set; }

    public bool IsSending => DeliveryStatus == ChatMessageDeliveryStatus.Sending;
    public bool IsFailed => DeliveryStatus == ChatMessageDeliveryStatus.Failed;
    public string SentAtText => SentAt.LocalDateTime.ToString("t");

    public void Confirm(ChatMessageModel message)
    {
        Id = message.Id;
        Sequence = message.Sequence;
        SentAt = message.SentAt;
        DeliveryStatus = ChatMessageDeliveryStatus.Sent;
        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(Sequence));
        OnPropertyChanged(nameof(SentAt));
        OnPropertyChanged(nameof(SentAtText));
    }
}
