using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Chat.Core;

/// <summary>Row of the conversations list (SCR-CHAT-01, US14 AC3).</summary>
public sealed partial class ConversationListItem : ObservableObject
{
    public const int UnreadCap = 99;

    private readonly Func<DateTime, DateTime> _toLocal;

    public ConversationListItem(ConversationDto dto, Func<DateTime, DateTime>? toLocal = null)
    {
        Dto = dto ?? throw new ArgumentNullException(nameof(dto));
        _toLocal = toLocal ?? (static utc => utc.ToLocalTime());
        UnreadCount = dto.UnreadCount;
    }

    public ConversationDto Dto { get; private set; }

    public string Id => Dto.Id;

    public string OtherPartyName => Dto.OtherParty.DisplayName;

    public string Initials => ChatNaming.Initials(Dto.OtherParty.DisplayName);

    public string RoomTitle => Dto.Room.Title;

    public string? CoverUrl => Dto.Room.CoverThumbUrl;

    public Uri? CoverUri => ChatNaming.ToHttpUri(Dto.Room.CoverThumbUrl);

    public bool HasCover => CoverUri is not null;

    public bool HasNoCover => !HasCover;

    public string PreviewText => string.IsNullOrWhiteSpace(Dto.LastMessagePreview)
        ? AppResources.GetString("Chat_NoMessagesYet")
        : Dto.LastMessagePreview!;

    public DateTime LastActivityUtc => Dto.LastMessageAtUtc ?? Dto.CreatedAtUtc;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnread))]
    [NotifyPropertyChangedFor(nameof(UnreadText))]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    public partial int UnreadCount { get; set; }

    public bool HasUnread => UnreadCount > 0;

    public string UnreadText => UnreadCount > UnreadCap
        ? UnreadCap.ToString(CultureInfo.InvariantCulture) + "+"
        : UnreadCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>Time today, otherwise a relative/absolute date (ui-ux-spec §6).</summary>
    public string TimeText
    {
        get
        {
            var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
            var local = _toLocal(DateTime.SpecifyKind(LastActivityUtc, DateTimeKind.Utc));
            return local.Date == DateTime.Today
                ? CultureFormatting.FormatTime(local, culture)
                : CultureFormatting.FormatDate(local, culture);
        }
    }

    public string AccessibilityText
    {
        get
        {
            var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
            var key = HasUnread ? "Chat_ItemA11yUnread" : "Chat_ItemA11y";
            return string.Format(culture, AppResources.GetString(key), OtherPartyName, RoomTitle, PreviewText, UnreadCount);
        }
    }

    public void Apply(ConversationDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        Dto = dto;
        UnreadCount = dto.UnreadCount;
        RaiseAllChanged();
    }

    /// <summary>Realtime update: new last message, optionally one more unread.</summary>
    public void ApplyIncoming(MessageDto message, bool countAsUnread)
    {
        ArgumentNullException.ThrowIfNull(message);
        Dto = Dto with
        {
            LastMessagePreview = Conversation.BuildPreview(message.Body.Trim()),
            LastMessageAtUtc = message.SentAtUtc
        };
        if (countAsUnread)
        {
            UnreadCount++;
        }

        RaiseAllChanged();
    }

    public void MarkRead() => UnreadCount = 0;

    public void RefreshLocalized()
    {
        OnPropertyChanged(nameof(PreviewText));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(AccessibilityText));
    }

    private void RaiseAllChanged()
    {
        OnPropertyChanged(nameof(PreviewText));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(LastActivityUtc));
        OnPropertyChanged(nameof(AccessibilityText));
    }
}
