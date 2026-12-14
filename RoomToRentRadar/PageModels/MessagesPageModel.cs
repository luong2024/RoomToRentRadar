using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Chat.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// <c>SCR-CHAT-01</c> Conversations list (US14 AC3, UC-17, BR-CHT-06): other party, listing, last message,
/// time and unread badge; live updates from the hub; sign-in invitation for guests (BR-AUTH-07).
/// </summary>
public partial class MessagesPageModel : BasePageModel
{
    private const int PageSize = 20;

    private readonly IAppSession _appSession;
    private readonly INavigationService _navigation;
    private readonly IChatGateway _gateway;
    private readonly IChatRealtimeCoordinator _realtime;
    private readonly IChatUnreadState _unread;

    private int _loadedPage;
    private bool _hasMorePages;
    private bool _isNavigating;
    private bool _subscribed;

    public MessagesPageModel(
        IAppSession appSession,
        INavigationService navigation,
        IChatGateway gateway,
        IChatRealtimeCoordinator realtime,
        IChatUnreadState unread)
    {
        _appSession = appSession ?? throw new ArgumentNullException(nameof(appSession));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _realtime = realtime ?? throw new ArgumentNullException(nameof(realtime));
        _unread = unread ?? throw new ArgumentNullException(nameof(unread));
    }

    public ObservableCollection<ConversationListItem> Conversations { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAuthenticated))]
    [NotifyPropertyChangedFor(nameof(IsPromptVisible))]
    [NotifyPropertyChangedFor(nameof(IsGuestDismissed))]
    [NotifyPropertyChangedFor(nameof(IsListVisible))]
    public partial bool IsGuest { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPromptVisible))]
    [NotifyPropertyChangedFor(nameof(IsGuestDismissed))]
    [NotifyPropertyChangedFor(nameof(IsListVisible))]
    public partial bool IsPromptDismissed { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingMore { get; set; }

    [ObservableProperty]
    public partial bool IsLoadMoreFailed { get; set; }

    public bool IsAuthenticated => !IsGuest;

    // BR-AUTH-07: guests see an in-place invitation instead of the list.
    public bool IsPromptVisible => IsGuest && !IsPromptDismissed;

    /// <summary>A guest who closed the invitation still sees an explanation instead of a blank page.</summary>
    public bool IsGuestDismissed => IsGuest && IsPromptDismissed;

    public bool IsListVisible => IsAuthenticated;

    public string PageTitle => AppResources.GetString("Messages_Title");
    public string EmptyTitle => AppResources.GetString("Messages_EmptyTitle");
    public string EmptyMessage => AppResources.GetString("Messages_EmptyMessage");
    public string PromptTitle => AppResources.GetString("Prompt_SignIn_Title");
    public string PromptMessage => AppResources.GetString("Prompt_SignIn_MessagesMessage");
    public string PromptSignInText => AppResources.GetString("Prompt_SignIn_Button");
    public string PromptNotNowText => AppResources.GetString("Prompt_SignIn_NotNow");
    public string LoadMoreErrorText => AppResources.GetString("Chat_LoadMoreError");
    public string RetryText => AppResources.GetString("State_Retry");

    /// <summary>Called by the page each time it appears.</summary>
    public async Task AppearAsync()
    {
        _isNavigating = false;
        IsGuest = _appSession.CurrentRole is null;
        IsPromptDismissed = false;
        Subscribe();

        if (IsGuest)
        {
            Conversations.Clear();
            HasContent = false;
            return;
        }

        // First visit shows the skeleton; coming back refreshes quietly so the list does not flicker.
        await RunAsync(LoadFirstPageAsync, isRefresh: HasContent, showSpinner: false);
    }

    public void Disappear() => Unsubscribe();

    [RelayCommand]
    private Task RefreshAsync() => RunAsync(LoadFirstPageAsync, isRefresh: true);

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (!_hasMorePages || IsLoadingMore || IsLoading || IsRefreshing || IsLoadMoreFailed)
        {
            return;
        }

        IsLoadingMore = true;
        try
        {
            var next = _loadedPage + 1;
            var page = await _gateway.ListMyConversationsAsync(next, PageSize);
            _loadedPage = next;
            _hasMorePages = page.HasNextPage;
            MergePage(page.Items, replaceAll: false);
            TrackUnread(page.Items);
        }
        catch (Exception)
        {
            IsLoadMoreFailed = true;
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    [RelayCommand]
    private Task RetryLoadMoreAsync()
    {
        IsLoadMoreFailed = false;
        return LoadMoreAsync();
    }

    [RelayCommand]
    private async Task OpenConversationAsync(ConversationListItem? item)
    {
        if (item is null || _isNavigating)
        {
            return;
        }

        _isNavigating = true;
        await _navigation.GoToAsync($"{AppRoutes.ChatConversation}?id={Uri.EscapeDataString(item.Id)}");
    }

    [RelayCommand]
    private async Task SignInAsync()
    {
        await _navigation.RequireSignInAsync("//" + AppRoutes.Messages);
    }

    [RelayCommand]
    private void DismissPrompt()
    {
        IsPromptDismissed = true;
    }

    protected override void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(PageTitle));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(PromptTitle));
        OnPropertyChanged(nameof(PromptMessage));
        OnPropertyChanged(nameof(PromptSignInText));
        OnPropertyChanged(nameof(PromptNotNowText));
        OnPropertyChanged(nameof(LoadMoreErrorText));
        OnPropertyChanged(nameof(RetryText));
        foreach (var item in Conversations)
        {
            item.RefreshLocalized();
        }
    }

    private async Task<bool> LoadFirstPageAsync()
    {
        IsLoadMoreFailed = false;
        try
        {
            var page = await _gateway.ListMyConversationsAsync(1, PageSize);
            _loadedPage = 1;
            _hasMorePages = page.HasNextPage;
            MergePage(page.Items, replaceAll: true);
            TrackUnread(page.Items);

            return Conversations.Count > 0;
        }
        catch (Exception ex) when (HasContent && ex is not OperationCanceledException and not ApiException { IsNetworkError: true })
        {
            // A quiet refresh that fails (not offline) keeps what is already on screen,
            // while still syncing tracked rows' unread counts with the shared unread state (e.g. just read).
            foreach (var item in Conversations)
            {
                if (_unread.TryGetUnread(item.Id, out var unread))
                {
                    item.UnreadCount = unread;
                }
            }

            return true;
        }
    }

    private void TrackUnread(IReadOnlyList<ConversationDto> items)
    {
        foreach (var dto in items)
        {
            _unread.Set(dto.Id, dto.UnreadCount);
        }
    }

    /// <summary>
    /// Updates rows in place (so scroll position and bindings survive) and orders by last activity.
    /// </summary>
    private void MergePage(IReadOnlyList<ConversationDto> incoming, bool replaceAll)
    {
        var byId = Conversations.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dto in incoming)
        {
            keep.Add(dto.Id);
            if (byId.TryGetValue(dto.Id, out var existing))
            {
                existing.Apply(dto);
            }
            else
            {
                var item = new ConversationListItem(dto);
                byId[dto.Id] = item;
                Conversations.Add(item);
            }
        }

        if (replaceAll)
        {
            for (var i = Conversations.Count - 1; i >= 0; i--)
            {
                if (!keep.Contains(Conversations[i].Id))
                {
                    Conversations.RemoveAt(i);
                }
            }
        }

        SortByActivity();
    }

    private void SortByActivity()
    {
        var sorted = Conversations
            .OrderByDescending(c => c.LastActivityUtc)
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .ToList();
        for (var target = 0; target < sorted.Count; target++)
        {
            var current = Conversations.IndexOf(sorted[target]);
            if (current != target)
            {
                Conversations.Move(current, target);
            }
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
        _realtime.Reconnected -= OnReconnected;
    }

    private void OnMessageReceived(object? sender, ChatMessageEvent e)
    {
        var row = Conversations.FirstOrDefault(c => string.Equals(c.Id, e.Message.ConversationId, StringComparison.Ordinal));
        if (row is null)
        {
            // First message of a conversation this list has not seen yet.
            _ = RunAsync(LoadFirstPageAsync, isRefresh: HasContent, showSpinner: false);
            return;
        }

        var countsAsUnread = !e.IsMine
            && !string.Equals(_realtime.ActiveConversationId, e.Message.ConversationId, StringComparison.Ordinal);
        row.ApplyIncoming(e.Message, countsAsUnread);
        SortByActivity();
    }

    private void OnReconnected(object? sender, EventArgs e) =>
        _ = RunAsync(LoadFirstPageAsync, isRefresh: HasContent, showSpinner: false);
}
