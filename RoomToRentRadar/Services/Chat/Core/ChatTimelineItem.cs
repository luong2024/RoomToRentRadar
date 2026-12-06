using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Chat.Core;

/// <summary>
/// One row of the conversation list (SCR-CHAT-02): either a day separator or a message bubble.
/// A single row type keeps the CollectionView on one DataTemplate (cheaper than a template selector).
/// </summary>
public sealed partial class ChatTimelineItem : ObservableObject
{
    private readonly Func<DateTime, DateTime> _toLocal;

    private ChatTimelineItem(
        bool isSeparator,
        DateTime localDate,
        string key,
        string clientMessageId,
        string body,
        DateTime sentAtUtc,
        bool isMine,
        Func<DateTime, DateTime> toLocal)
    {
        IsSeparator = isSeparator;
        LocalDate = localDate.Date;
        Key = key;
        ClientMessageId = clientMessageId;
        Body = body;
        SentAtUtc = sentAtUtc;
        IsMine = isMine;
        _toLocal = toLocal;
    }

    public bool IsSeparator { get; }

    public bool IsMessage => !IsSeparator;

    /// <summary>Local calendar day; groups messages and drives the separator text.</summary>
    public DateTime LocalDate { get; }

    /// <summary>Server message id once known, otherwise the client message id.</summary>
    public string Key { get; private set; }

    public string ClientMessageId { get; }

    public string Body { get; }

    public DateTime SentAtUtc { get; private set; }

    public bool IsMine { get; }

    public bool IsMineMessage => IsMessage && IsMine;

    public bool IsOtherMessage => IsMessage && !IsMine;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(MetaText))]
    [NotifyPropertyChangedFor(nameof(ShowMetaLine))]
    [NotifyPropertyChangedFor(nameof(IsNotSent))]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial ChatMessageStatus Status { get; set; } = ChatMessageStatus.Sent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(MetaText))]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial bool IsRead { get; set; }

    /// <summary>True for the last message of a run by the same sender (time shown once per run).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMetaLine))]
    public partial bool ShowMeta { get; set; } = true;

    public bool IsNotSent => Status == ChatMessageStatus.NotSent;

    public bool ShowMetaLine => IsMessage && (ShowMeta || Status != ChatMessageStatus.Sent);

    public string SeparatorText => IsSeparator ? CultureFormatting.FormatDate(LocalDate, Culture) : string.Empty;

    public string TimeText => CultureFormatting.FormatTime(_toLocal(SentAtUtc), Culture);

    public string StatusText => !IsMine
        ? string.Empty
        : Status switch
        {
            ChatMessageStatus.Sending => AppResources.GetString("Chat_Status_Sending"),
            ChatMessageStatus.NotSent => AppResources.GetString("Chat_Status_NotSent"),
            _ => AppResources.GetString(IsRead ? "Chat_Status_Read" : "Chat_Status_Sent")
        };

    /// <summary>"15:42 · Read" for my messages, the bare time for theirs.</summary>
    public string MetaText => IsMine ? $"{TimeText} · {StatusText}" : TimeText;

    public string AccessibilityText => IsSeparator
        ? SeparatorText
        : string.Format(Culture, AppResources.GetString(IsMine ? "Chat_A11y_Mine" : "Chat_A11y_Other"), Body, MetaText);

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentUICulture;

    public static ChatTimelineItem CreateSeparator(DateTime localDate) =>
        new(true, localDate, "sep:" + localDate.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            string.Empty, string.Empty, DateTime.MinValue, false, static d => d);

    public static ChatTimelineItem FromDto(MessageDto dto, bool isMine, Func<DateTime, DateTime> toLocal)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var utc = DateTime.SpecifyKind(dto.SentAtUtc, DateTimeKind.Utc);
        return new ChatTimelineItem(false, toLocal(utc), dto.Id, dto.ClientMessageId, dto.Body, utc, isMine, toLocal)
        {
            Status = ChatMessageStatus.Sent
        };
    }

    public static ChatTimelineItem CreatePending(
        string clientMessageId, string body, DateTime nowUtc, Func<DateTime, DateTime> toLocal)
    {
        var utc = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
        return new ChatTimelineItem(false, toLocal(utc), clientMessageId, clientMessageId, body, utc, true, toLocal)
        {
            Status = ChatMessageStatus.Sending
        };
    }

    /// <summary>Adopts the server's copy of a message I sent (id and authoritative timestamp).</summary>
    public void ApplyServerCopy(MessageDto dto)
    {
        Key = dto.Id;
        SentAtUtc = DateTime.SpecifyKind(dto.SentAtUtc, DateTimeKind.Utc);
        Status = ChatMessageStatus.Sent;
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(MetaText));
    }

    public void RefreshLocalized()
    {
        OnPropertyChanged(nameof(SeparatorText));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(MetaText));
        OnPropertyChanged(nameof(AccessibilityText));
    }
}
