using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Chat.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// <c>SCR-CHAT-02</c> Conversation (US14 AC1–AC4, UC-17, BR-CHT-02..07, ADR-009): pinned listing, bubbles,
/// Sending / Sent / Read / Not sent · Retry, day separators, load older on scroll, composer.
/// Opened with <c>?id=</c> (existing conversation) or <c>?roomId=</c> (start one from a listing).
/// </summary>
#if !UNIT_TESTS
[QueryProperty(nameof(ConversationId), "id")]
[QueryProperty(nameof(RoomId), "roomId")]
#endif
public partial class ChatConversationPageModel : BasePageModel
{
    public const int HistoryPageSize = 30;
    public const int MaxBodyLength = 2000;

    private readonly IChatGateway _gateway;
    private readonly IChatRealtimeCoordinator _realtime;
    private readonly IChatUnreadState _unread;
    private readonly INavigationService _navigation;
    private readonly ChatTimeline _timeline = new();

    private string? _nextBefore;
    private string? _myUserId;
    private ApiException? _lastBannerException;
    private bool _subscribed;
    private bool _loadedOnce;
    private bool _isNavigatingToRoom;
    private bool _isNavigatingToReport;

    public ChatConversationPageModel(
        IChatGateway gateway,
        IChatRealtimeCoordinator realtime,
        IChatUnreadState unread,
        INavigationService navigation)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _realtime = realtime ?? throw new ArgumentNullException(nameof(realtime));
        _unread = unread ?? throw new ArgumentNullException(nameof(unread));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
    }

    /// <summary>Raised on the UI thread; the page keeps the viewport stable after older rows are inserted.</summary>
    public event Action<int>? OlderRowsInserted;

    /// <summary>Raised on the UI thread. <c>true</c> = always scroll to the newest row (my own send, first load); <c>false</c> = only when the reader is already at the bottom.</summary>
    public event Action<bool>? ScrollToEndRequested;

    public ObservableCollection<ChatTimelineItem> Items => _timeline.Items;

    [ObservableProperty]
    public partial string ConversationId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RoomId { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OtherPartyName))]
    [NotifyPropertyChangedFor(nameof(Initials))]
    [NotifyPropertyChangedFor(nameof(RoleText))]
    [NotifyPropertyChangedFor(nameof(RoomTitle))]
    [NotifyPropertyChangedFor(nameof(HasRoomTitle))]
    [NotifyPropertyChangedFor(nameof(RoomSubtitle))]
    [NotifyPropertyChangedFor(nameof(RoomCoverUri))]
    [NotifyPropertyChangedFor(nameof(HasRoomCover))]
    [NotifyPropertyChangedFor(nameof(HasNoRoomCover))]
    [NotifyPropertyChangedFor(nameof(CanSend))]
    [NotifyPropertyChangedFor(nameof(ShowComposer))]
    [NotifyPropertyChangedFor(nameof(ShowCannotSendNotice))]
    [NotifyPropertyChangedFor(nameof(CanReportUser))]
    public partial ConversationDto? Conversation { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    [NotifyPropertyChangedFor(nameof(CanSendDraft))]
    public partial string DraftText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasMoreOlder { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingOlder { get; set; }

    [ObservableProperty]
    public partial bool IsLoadOlderFailed { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBanner))]
    public partial string BannerMessage { get; set; } = string.Empty;

    public bool HasBanner => !string.IsNullOrWhiteSpace(BannerMessage);

    public string OtherPartyName => Conversation?.OtherParty.DisplayName ?? string.Empty;

    public string Initials => ChatNaming.Initials(Conversation?.OtherParty.DisplayName);

    public string RoleText => Conversation?.OtherParty.Role == UserRole.Landlord
        ? AppResources.GetString("Chat_Role_Landlord")
        : AppResources.GetString("Chat_Role_Student");

    public string RoomTitle => Conversation?.Room.Title ?? string.Empty;

    public bool HasRoomTitle => Conversation is not null;

    public Uri? RoomCoverUri => ChatNaming.ToHttpUri(Conversation?.Room.CoverThumbUrl);

    public bool HasRoomCover => RoomCoverUri is not null;

    public bool HasNoRoomCover => !HasRoomCover;

    public string RoomSubtitle
    {
        get
        {
            if (Conversation is null)
            {
                return string.Empty;
            }

            var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
            var statusKey = Conversation.Room.Status switch
            {
                ListingStatus.Available => "RoomDetail_StatusAvailable",
                ListingStatus.Rented => "RoomDetail_StatusRented",
                _ => "RoomDetail_StatusUnpublished"
            };
            return string.Format(
                culture,
                AppResources.GetString("Chat_RoomSubtitle", culture),
                CultureFormatting.FormatMonthlyPrice(Conversation.Room.MonthlyRentVnd, culture),
                AppResources.GetString(statusKey, culture));
        }
    }

    /// <summary>BR-CHT-07: false once the listing has been unavailable for more than 30 days.</summary>
    public bool CanSend => Conversation?.CanSend ?? false;

    public bool ShowComposer => Conversation is not null && Conversation.CanSend;

    public bool ShowCannotSendNotice => Conversation is { CanSend: false };

    public bool CanSendDraft => ShowComposer && !string.IsNullOrWhiteSpace(DraftText);

    /// <summary>US18 AC1–AC2, BR-RPT-06: allows reporting Student/Landlord participants, never self or Admin.</summary>
    public bool CanReportUser =>
        Conversation is not null
        && !string.IsNullOrWhiteSpace(Conversation.OtherParty.Id)
        && !string.Equals(Conversation.OtherParty.Id, _myUserId, StringComparison.Ordinal)
        && Conversation.OtherParty.Role != UserRole.Admin;

    /// <summary>Hint shown in the empty thread so a new conversation does not look broken.</summary>
    public bool ShowEmptyHint => Conversation is not null && Items.Count == 0;

    public string BackDescription => AppResources.GetString("Chat_Back");
    public string ReportUserDescription => AppResources.GetString("Chat_ReportUser_Description");
    public string ComposerHint => AppResources.GetString("Chat_Composer_Hint");
    public string SendDescription => AppResources.GetString("Chat_Send");
    public string ViewRoomText => AppResources.GetString("Chat_ViewRoom");
    public string CannotSendText => AppResources.GetString("Chat_CannotSend");
    public string LoadOlderFailedText => AppResources.GetString("Chat_LoadOlderFailed");
    public string RetryText => AppResources.GetString("State_Retry");
    public string EmptyTitleText => AppResources.GetString("Chat_Empty_Title");
    public string EmptyMessageText => AppResources.GetString("Chat_Empty_Message");

    /// <summary>Called by the page every time it appears.</summary>
    public async Task AppearAsync()
    {
        _isNavigatingToRoom = false;
        _isNavigatingToReport = false;
        Subscribe();
        if (!_loadedOnce)
        {
            await RunAsync(LoadAsync);
            return;
        }

        _realtime.ActiveConversationId = ConversationId;
        await RefreshNewestAsync();
    }

    public void Disappear()
    {
        Unsubscribe();
        if (string.Equals(_realtime.ActiveConversationId, ConversationId, StringComparison.Ordinal))
        {
            _realtime.ActiveConversationId = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSendDraft))]
    private async Task SendAsync()
    {
        var body = DraftText.Trim();
        if (body.Length == 0 || !CanSend || string.IsNullOrEmpty(ConversationId))
        {
            return;
        }

        if (body.Length > MaxBodyLength)
        {
            body = body[..MaxBodyLength];
        }

        _lastBannerException = null;
        BannerMessage = string.Empty;
        DraftText = string.Empty;
        var clientMessageId = Guid.NewGuid().ToString("D");
        var item = _timeline.AppendPending(clientMessageId, body, DateTime.UtcNow);
        OnPropertyChanged(nameof(ShowEmptyHint));
        ScrollToEndRequested?.Invoke(true);
        await DeliverAsync(item);
    }

    [RelayCommand]
    private async Task RetrySendAsync(ChatTimelineItem? item)
    {
        if (item is null || item.Status != ChatMessageStatus.NotSent)
        {
            return;
        }

        _lastBannerException = null;
        BannerMessage = string.Empty;
        _timeline.MarkSending(item.ClientMessageId);
        await DeliverAsync(item);
    }

    [RelayCommand]
    private async Task LoadOlderAsync()
    {
        if (!HasMoreOlder || IsLoadingOlder || IsLoading || string.IsNullOrEmpty(ConversationId))
        {
            return;
        }

        IsLoadingOlder = true;
        IsLoadOlderFailed = false;
        try
        {
            var page = await _gateway.GetConversationMessagesAsync(ConversationId, _nextBefore, HistoryPageSize);
            var ascending = page.Items.Reverse().ToList();
            _nextBefore = page.NextBefore;
            HasMoreOlder = !string.IsNullOrEmpty(page.NextBefore);
            var inserted = _timeline.PrependOlder(ascending);
            if (inserted > 0)
            {
                OlderRowsInserted?.Invoke(inserted);
            }
        }
        catch (Exception)
        {
            IsLoadOlderFailed = true;
        }
        finally
        {
            IsLoadingOlder = false;
        }
    }

    [RelayCommand]
    private Task RetryLoadOlderAsync()
    {
        IsLoadOlderFailed = false;
        return LoadOlderAsync();
    }

    [RelayCommand]
    private Task GoBackAsync() => _navigation.GoBackAsync();

    [RelayCommand]
    private async Task OpenRoomAsync()
    {
        var roomId = Conversation?.Room.Id;
        if (string.IsNullOrWhiteSpace(roomId) || _isNavigatingToRoom)
        {
            return;
        }

        _isNavigatingToRoom = true;
        await _navigation.GoToAsync($"{AppRoutes.RoomDetail}?roomId={Uri.EscapeDataString(roomId)}");
    }

    [RelayCommand]
    private async Task ReportUserAsync()
    {
        if (!CanReportUser || _isNavigatingToReport || Conversation is null)
        {
            return;
        }

        var other = Conversation.OtherParty;
        var targetId = other.Id.Trim();
        var route = $"{AppRoutes.UserReport}?targetType=User&userId={Uri.EscapeDataString(targetId)}";
        if (!string.IsNullOrWhiteSpace(other.DisplayName))
        {
            route += $"&targetName={Uri.EscapeDataString(other.DisplayName.Trim())}";
        }

        route += $"&targetRole={Uri.EscapeDataString(other.Role.ToString())}";

        // US20 AC2, BR-RPT-06, BR-CHT-02: attach conversationId so admins can inspect the relevant chat snippet.
        var conversationId = !string.IsNullOrWhiteSpace(Conversation.Id)
            ? Conversation.Id.Trim()
            : ConversationId?.Trim();
        if (!string.IsNullOrWhiteSpace(conversationId))
        {
            route += $"&conversationId={Uri.EscapeDataString(conversationId)}";
        }

        _isNavigatingToReport = true;
        try
        {
            await _navigation.GoToAsync(route);
        }
        catch
        {
            _isNavigatingToReport = false;
            throw;
        }
    }

    protected override void OnLanguageChanged()
    {
        if (_lastBannerException is not null)
        {
            BannerMessage = ErrorMessageMapper.Map(_lastBannerException, null);
        }

        OnPropertyChanged(nameof(RoleText));
        OnPropertyChanged(nameof(RoomSubtitle));
        OnPropertyChanged(nameof(BackDescription));
        OnPropertyChanged(nameof(ReportUserDescription));
        OnPropertyChanged(nameof(ComposerHint));
        OnPropertyChanged(nameof(SendDescription));
        OnPropertyChanged(nameof(ViewRoomText));
        OnPropertyChanged(nameof(CannotSendText));
        OnPropertyChanged(nameof(LoadOlderFailedText));
        OnPropertyChanged(nameof(RetryText));
        OnPropertyChanged(nameof(EmptyTitleText));
        OnPropertyChanged(nameof(EmptyMessageText));
        _timeline.RefreshLocalized();
    }

    private async Task<bool> LoadAsync()
    {
        _myUserId = await _realtime.GetCurrentUserIdAsync();
        if (string.IsNullOrEmpty(_myUserId))
        {
            throw new ApiException("Not signed in.", System.Net.HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
        }

        ConversationDto conversation;
        if (string.IsNullOrEmpty(ConversationId) && !string.IsNullOrWhiteSpace(RoomId))
        {
            // UC-17 start: returns the existing conversation for this listing or creates one (BR-CHT-01).
            conversation = await _gateway.StartConversationAsync(RoomId);
            ConversationId = conversation.Id;
        }
        else
        {
            conversation = await _gateway.GetConversationAsync(ConversationId);
        }

        var page = await _gateway.GetConversationMessagesAsync(ConversationId, null, HistoryPageSize);
        Conversation = conversation;
        OnPropertyChanged(nameof(CanReportUser));
        _nextBefore = page.NextBefore;
        HasMoreOlder = !string.IsNullOrEmpty(page.NextBefore);
        _timeline.Reset(_myUserId, page.Items.Reverse());
        OnPropertyChanged(nameof(ShowEmptyHint));

        _loadedOnce = true;
        _realtime.ActiveConversationId = ConversationId;
        ScrollToEndRequested?.Invoke(true);
        _ = MarkReadAsync();
        return true;
    }

    /// <summary>Fetches the newest page and appends what this screen missed (re-appear, reconnect).</summary>
    private async Task RefreshNewestAsync()
    {
        if (string.IsNullOrEmpty(ConversationId))
        {
            return;
        }

        try
        {
            var page = await _gateway.GetConversationMessagesAsync(ConversationId, null, HistoryPageSize);
            var added = false;
            foreach (var dto in page.Items.Reverse())
            {
                added |= _timeline.AppendIncoming(dto) is not null;
            }

            if (added)
            {
                OnPropertyChanged(nameof(ShowEmptyHint));
                ScrollToEndRequested?.Invoke(false);
                _ = MarkReadAsync();
            }
        }
        catch (Exception)
        {
            // Quiet: the thread on screen is still valid; the next trigger retries.
        }
    }

    private async Task DeliverAsync(ChatTimelineItem item)
    {
        try
        {
            var sent = await _gateway.SendMessageAsync(
                ConversationId, new SendMessageRequest(item.ClientMessageId, item.Body));
            _timeline.MarkSent(item.ClientMessageId, sent);
        }
        catch (Exception ex)
        {
            _timeline.MarkNotSent(item.ClientMessageId);
            if (ex is ApiException { IsNetworkError: false } api)
            {
                // Offline needs no banner (the bubble says "Not sent · Retry"); other failures explain themselves.
                _lastBannerException = api;
                BannerMessage = ErrorMessageMapper.Map(api, null);
                if (api.ErrorCode == ProblemCodes.ListingNotAvailable && Conversation is not null)
                {
                    Conversation = Conversation with { CanSend = false };
                }
            }
        }
    }

    private async Task MarkReadAsync()
    {
        if (string.IsNullOrEmpty(ConversationId))
        {
            return;
        }

        try
        {
            await _gateway.MarkConversationReadAsync(ConversationId);
            _unread.MarkRead(ConversationId);
        }
        catch (Exception)
        {
            // Best effort: the badge is corrected by the next list refresh.
        }
    }

    private void Subscribe()
    {
        if (_subscribed)
        {
            return;
        }

        _subscribed = true;
        _realtime.MessageReceived += OnMessageReceived;
        _realtime.ConversationRead += OnConversationRead;
        _realtime.Reconnected += OnReconnected;
    }

    private void Unsubscribe()
    {
        if (!_subscribed)
        {
            return;
        }

        _subscribed = false;
        _realtime.MessageReceived -= OnMessageReceived;
        _realtime.ConversationRead -= OnConversationRead;
        _realtime.Reconnected -= OnReconnected;
    }

    private void OnMessageReceived(object? sender, ChatMessageEvent e)
    {
        if (!string.Equals(e.Message.ConversationId, ConversationId, StringComparison.Ordinal))
        {
            return;
        }

        var item = _timeline.AppendIncoming(e.Message);
        if (item is null)
        {
            return;
        }

        OnPropertyChanged(nameof(ShowEmptyHint));
        ScrollToEndRequested?.Invoke(e.IsMine);
        if (!e.IsMine)
        {
            _ = MarkReadAsync();
        }
    }

    private void OnConversationRead(object? sender, ConversationReadEvent e)
    {
        if (string.Equals(e.ConversationId, ConversationId, StringComparison.Ordinal)
            && !string.Equals(e.UserId, _myUserId, StringComparison.Ordinal))
        {
            _timeline.MarkReadUpTo(e.LastReadAtUtc);
        }
    }

    private void OnReconnected(object? sender, EventArgs e) => _ = RefreshNewestAsync();
}
