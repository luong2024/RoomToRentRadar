using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.Chat;
using RoomToRentRadar.Services.Chat;
using RoomToRentRadar.Shared.Services;

namespace RoomToRentRadar.ViewModels.Chat;

/// <summary>Owns the paged conversation inbox and foreground refresh lifecycle.</summary>
public sealed partial class ConversationsViewModel : ObservableObject
{
    private const int PageSize = 20;
    private readonly IConversationService _conversationService;
    private readonly IConversationMetadataResolver _metadataResolver;
    private readonly IChatRealtimeClient _realtimeClient;
    private readonly IAuthenticationSessionService _sessionService;
    private readonly INavigationService _navigationService;
    private CancellationTokenSource? _loadCts;
    private DateTimeOffset? _nextBeforeUpdatedAt;
    private string? _nextBeforeId;
    private bool _hasLoadedPage;
    private bool _hasLoadedOlderPage;
    private bool _isActive;

    public ConversationsViewModel(
        IConversationService conversationService,
        IConversationMetadataResolver metadataResolver,
        IChatRealtimeClient realtimeClient,
        IAuthenticationSessionService sessionService,
        INavigationService navigationService)
    {
        _conversationService = conversationService ?? throw new ArgumentNullException(nameof(conversationService));
        _metadataResolver = metadataResolver ?? throw new ArgumentNullException(nameof(metadataResolver));
        _realtimeClient = realtimeClient ?? throw new ArgumentNullException(nameof(realtimeClient));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
    }

    internal Func<string, Task>? OpenInBubbleAsync { get; set; }

    public ObservableCollection<ConversationListItem> Conversations { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMore))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConversations))]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMore))]
    public partial bool HasMore { get; set; }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasConversations => Conversations.Count > 0;
    public bool CanLoadMore => HasMore && !IsBusy;

    public async Task ActivateAsync()
    {
        if (_isActive)
        {
            return;
        }

        _isActive = true;
        _realtimeClient.SyncTickReceived += OnSyncTickReceived;
        await _realtimeClient.StartAsync();
        await LoadAsync();
    }

    public async Task DeactivateAsync()
    {
        if (!_isActive)
        {
            return;
        }

        _isActive = false;
        _realtimeClient.SyncTickReceived -= OnSyncTickReceived;
        Interlocked.Exchange(ref _loadCts, null)?.Cancel();
        IsBusy = false;
        await _realtimeClient.StopAsync();
    }

    [RelayCommand]
    public Task LoadAsync() => LoadPageAsync(reset: true);

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsRefreshing = true;
        try
        {
            await LoadPageAsync(reset: true);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    public Task LoadMoreAsync() => CanLoadMore ? LoadPageAsync(reset: false) : Task.CompletedTask;

    [RelayCommand]
    private async Task OpenConversationAsync(ConversationListItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (OpenInBubbleAsync is { } open)
        {
            await open(item.ConversationId);
            return;
        }

        await _navigationService.GoToAsync($"{AppRoutes.Conversation}?id={Uri.EscapeDataString(item.ConversationId)}");
    }

    private async Task LoadPageAsync(bool reset, bool polling = false)
    {
        if (_sessionService.CurrentUser?.CanUseChat != true)
        {
            Conversations.Clear();
            _hasLoadedPage = false;
            _hasLoadedOlderPage = false;
            IsEmpty = true;
            HasMore = false;
            ErrorMessage = "Verify your account to view messages.";
            OnPropertyChanged(nameof(HasConversations));
            return;
        }

        var currentCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _loadCts, currentCts)?.Cancel();
        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            var result = await _conversationService.GetConversationsAsync(
                PageSize,
                reset || polling ? null : _nextBeforeUpdatedAt,
                reset || polling ? null : _nextBeforeId,
                currentCts.Token);
            if (!ReferenceEquals(_loadCts, currentCts) || !_isActive)
            {
                return;
            }

            if (!result.IsSuccess || result.Data is null)
            {
                ErrorMessage = result.ErrorMessage ?? "Unable to load conversations.";
                if (reset)
                {
                    Conversations.Clear();
                    _hasLoadedPage = false;
                    _hasLoadedOlderPage = false;
                    IsEmpty = true;
                    HasMore = false;
                    OnPropertyChanged(nameof(HasConversations));
                }
                return;
            }

            var previouslyLoadedIds = polling
                ? Conversations.Select(row => row.ConversationId).ToHashSet(StringComparer.Ordinal)
                : [];
            var historyCursorUpdatedAt = _nextBeforeUpdatedAt;
            var historyCursorId = _nextBeforeId;
            var headPage = result.Data;
            var polledSummaries = new List<ConversationSummaryModel>(headPage.Items);
            var serverIds = headPage.Items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            var serverSnapshotComplete = !headPage.HasMore;
            if (polling && headPage.HasMore && previouslyLoadedIds.Count > 0)
            {
                var beforeUpdatedAt = headPage.NextBeforeUpdatedAt;
                var beforeId = headPage.NextBeforeId;
                while (beforeUpdatedAt is not null && beforeId is not null &&
                       !previouslyLoadedIds.IsSubsetOf(serverIds))
                {
                    var pageResult = await _conversationService.GetConversationsAsync(
                        PageSize, beforeUpdatedAt, beforeId, currentCts.Token);
                    if (!ReferenceEquals(_loadCts, currentCts) || !_isActive)
                    {
                        return;
                    }

                    if (pageResult is null || !pageResult.IsSuccess || pageResult.Data is null)
                    {
                        break;
                    }

                    polledSummaries.AddRange(pageResult.Data.Items.Where(item =>
                        !_hasLoadedOlderPage || historyCursorUpdatedAt is null || historyCursorId is null ||
                        IsAtOrAheadOfCursor(item, historyCursorUpdatedAt.Value, historyCursorId)));
                    serverIds.UnionWith(pageResult.Data.Items.Select(item => item.Id));
                    if (!pageResult.Data.HasMore)
                    {
                        serverSnapshotComplete = true;
                        break;
                    }

                    beforeUpdatedAt = pageResult.Data.NextBeforeUpdatedAt;
                    beforeId = pageResult.Data.NextBeforeId;
                }
            }

            var rows = await Task.WhenAll((polling ? polledSummaries : headPage.Items).Select(async conversation =>
                new ConversationListItem(conversation, await _metadataResolver.ResolveAsync(conversation.RoomId, currentCts.Token))));
            if (!ReferenceEquals(_loadCts, currentCts) || !_isActive)
            {
                return;
            }

            if (reset)
            {
                Conversations.Clear();
                _hasLoadedOlderPage = false;
            }

            MergeRows(rows, polling);
            if (!polling || !_hasLoadedOlderPage)
            {
                _nextBeforeUpdatedAt = headPage.NextBeforeUpdatedAt;
                _nextBeforeId = headPage.NextBeforeId;
                HasMore = headPage.HasMore;
            }

            if (!polling && !reset)
            {
                _hasLoadedOlderPage = true;
            }

            _hasLoadedPage = true;

            if (polling && (serverSnapshotComplete || previouslyLoadedIds.IsSubsetOf(serverIds)))
            {
                for (var index = Conversations.Count - 1; index >= 0; index--)
                {
                    if (!serverIds.Contains(Conversations[index].ConversationId))
                    {
                        Conversations.RemoveAt(index);
                    }
                }
            }

            IsEmpty = Conversations.Count == 0;
            OnPropertyChanged(nameof(HasConversations));
        }
        catch (OperationCanceledException) when (currentCts.IsCancellationRequested)
        {
            // Superseded by a newer request or navigation away from this page.
        }
        finally
        {
            if (ReferenceEquals(_loadCts, currentCts))
            {
                _loadCts = null;
                IsBusy = false;
            }

            currentCts.Dispose();
        }
    }

    private void MergeRows(IEnumerable<ConversationListItem> rows, bool polling)
    {
        var existing = Conversations.ToDictionary(row => row.ConversationId, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var headIndex = 0;
        foreach (var row in rows)
        {
            if (!seen.Add(row.ConversationId))
            {
                continue;
            }

            if (existing.TryGetValue(row.ConversationId, out var current))
            {
                if (!polling)
                {
                    continue;
                }

                var index = Conversations.IndexOf(current);
                if (index != headIndex)
                {
                    Conversations.Move(index, headIndex);
                }

                if (current.RoomTitle != row.RoomTitle || current.PriceText != row.PriceText || current.ThumbnailUrl != row.ThumbnailUrl)
                {
                    Conversations[headIndex] = row;
                }
                else
                {
                    current.Preview = row.Preview;
                    current.UpdatedAt = row.UpdatedAt;
                    current.UnreadCount = row.UnreadCount;
                }
            }
            else
            {
                Conversations.Insert(polling ? headIndex : Conversations.Count, row);
            }

            headIndex++;
        }
    }

    private static bool IsAtOrAheadOfCursor(
        ConversationSummaryModel conversation,
        DateTimeOffset cursorUpdatedAt,
        string cursorId) =>
        conversation.UpdatedAt > cursorUpdatedAt ||
        conversation.UpdatedAt == cursorUpdatedAt &&
        string.CompareOrdinal(conversation.Id, cursorId) >= 0;

    private void OnSyncTickReceived(object? sender, EventArgs eventArgs)
    {
#if ANDROID || IOS || MACCATALYST || WINDOWS
        MainThread.BeginInvokeOnMainThread(RefreshAfterSyncAsync);
#else
        RefreshAfterSyncAsync();
#endif
    }

    private async void RefreshAfterSyncAsync()
    {
        if (_isActive && !IsBusy && !IsRefreshing)
        {
            await LoadPageAsync(reset: !_hasLoadedPage, polling: _hasLoadedPage);
        }
    }
}
