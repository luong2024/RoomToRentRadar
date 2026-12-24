using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.Chat;
using RoomToRentRadar.Services.Chat;

namespace RoomToRentRadar.ViewModels.Chat;

/// <summary>Coordinates an accessible, optimistic chat timeline for one conversation.</summary>
public sealed partial class ConversationViewModel : ObservableObject, IQueryAttributable
{
    private const int PageSize = 30;
    private readonly IConversationService _conversationService;
    private readonly IMessageService _messageService;
    private readonly IConversationMetadataResolver _metadataResolver;
    private readonly IChatRealtimeClient _realtimeClient;
    private readonly IAuthenticationSessionService _sessionService;
    private CancellationTokenSource? _loadCts;
    private long? _nextBeforeSequence;
    private long _latestLoadedSequence;
    private long _lastMarkedReadSequence;
    private bool _hasLoadedPage;
    private bool _isActive;

    public ConversationViewModel(
        IConversationService conversationService,
        IMessageService messageService,
        IConversationMetadataResolver metadataResolver,
        IChatRealtimeClient realtimeClient,
        IAuthenticationSessionService sessionService)
    {
        _conversationService = conversationService ?? throw new ArgumentNullException(nameof(conversationService));
        _messageService = messageService ?? throw new ArgumentNullException(nameof(messageService));
        _metadataResolver = metadataResolver ?? throw new ArgumentNullException(nameof(metadataResolver));
        _realtimeClient = realtimeClient ?? throw new ArgumentNullException(nameof(realtimeClient));
        _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
    }

    internal async Task<bool> DeleteAsync()
    {
        var result = await _conversationService.DeleteConversationAsync(ConversationId);
        if (result.IsSuccess)
        {
            return true;
        }

        ErrorMessage = result.ErrorMessage ?? "Unable to delete the conversation.";
        return false;
    }

    public ObservableCollection<ChatMessageItem> Messages { get; } = [];

    [ObservableProperty]
    public partial string ConversationId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RoomTitle { get; set; } = "Conversation";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRoomPrice))]
    public partial string? RoomPriceText { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial string Draft { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    [NotifyPropertyChangedFor(nameof(CanLoadOlder))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial bool IsSending { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadOlder))]
    public partial bool HasOlderMessages { get; set; }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool CanLoadOlder => HasOlderMessages && !IsBusy;
    public bool HasRoomPrice => !string.IsNullOrWhiteSpace(RoomPriceText);

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("id", out var id) && !string.IsNullOrWhiteSpace(id?.ToString()))
        {
            ConversationId = id.ToString()!.Trim();
        }
    }

    partial void OnConversationIdChanged(string value)
    {
        Interlocked.Exchange(ref _loadCts, null)?.Cancel();
        Messages.Clear();
        _nextBeforeSequence = null;
        _latestLoadedSequence = 0;
        _lastMarkedReadSequence = 0;
        _hasLoadedPage = false;
        HasOlderMessages = false;
        IsBusy = false;
    }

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
    public Task LoadAsync() => LoadMessagesAsync(reset: true);

    [RelayCommand]
    public Task LoadOlderAsync() => CanLoadOlder ? LoadMessagesAsync(reset: false) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var content = Draft.Trim();
        if (string.IsNullOrWhiteSpace(content) || IsSending || string.IsNullOrWhiteSpace(ConversationId))
        {
            return;
        }

        var currentUserId = _sessionService.CurrentUser?.Id;
        if (currentUserId is null || currentUserId == Guid.Empty)
        {
            ErrorMessage = "Please sign in to send a message.";
            return;
        }

        var clientMessageId = Guid.NewGuid().ToString("N");
        var optimistic = new ChatMessageItem(
            new ChatMessageModel($"local-{clientMessageId}", ConversationId, currentUserId.Value, content, 0, DateTimeOffset.UtcNow, clientMessageId, ChatMessageDeliveryStatus.Sending),
            isMine: true);
        Messages.Add(optimistic);
        Draft = string.Empty;
        await SendMessageAsync(optimistic, clientMessageId);
    }

    [RelayCommand]
    private Task RetrySendAsync(ChatMessageItem? message)
    {
        if (IsSending || message?.IsFailed != true || message.ClientMessageId is not { } clientMessageId ||
            !Messages.Contains(message))
        {
            return Task.CompletedTask;
        }

        return SendMessageAsync(message, clientMessageId);
    }

    private async Task SendMessageAsync(ChatMessageItem optimistic, string clientMessageId)
    {
        var conversationId = ConversationId;
        ErrorMessage = string.Empty;
        IsSending = true;
        optimistic.DeliveryStatus = ChatMessageDeliveryStatus.Sending;
        try
        {
            var result = await _messageService.SendMessageAsync(conversationId, clientMessageId, optimistic.Content);
            if (!optimistic.IsSending || !Messages.Contains(optimistic))
            {
                return;
            }

            if (!result.IsSuccess || result.Data is null)
            {
                optimistic.DeliveryStatus = ChatMessageDeliveryStatus.Failed;
                ErrorMessage = result.ErrorMessage ?? "Message could not be sent.";
                return;
            }

            MergeMessages([result.Data with { ClientMessageId = clientMessageId }], result.Data.SenderId);
        }
        catch (Exception)
        {
            if (optimistic.IsSending && Messages.Contains(optimistic))
            {
                optimistic.DeliveryStatus = ChatMessageDeliveryStatus.Failed;
                ErrorMessage = "Message could not be sent. Please try again.";
            }
        }
        finally
        {
            IsSending = false;
        }
    }

    private bool CanSend() => !IsSending && !string.IsNullOrWhiteSpace(Draft);

    private async Task LoadMessagesAsync(bool reset, bool polling = false)
    {
        if (string.IsNullOrWhiteSpace(ConversationId))
        {
            ErrorMessage = "Conversation information is missing.";
            return;
        }

        if (_sessionService.CurrentUser?.CanUseChat != true)
        {
            ErrorMessage = "Verify your account to view messages.";
            return;
        }

        var conversationId = ConversationId;
        var currentUserId = _sessionService.CurrentUser?.Id;
        var previousMessages = reset ? Messages.Where(message => message.Sequence > 0).ToArray() : [];
        var currentCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _loadCts, currentCts)?.Cancel();
        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            if (reset)
            {
                var detail = await _conversationService.GetConversationDetailAsync(conversationId, currentCts.Token);
                currentCts.Token.ThrowIfCancellationRequested();
                if (!detail.IsSuccess || detail.Data is null)
                {
                    ErrorMessage = detail.ErrorMessage ?? "Unable to open this conversation.";
                    return;
                }

                var metadata = await _metadataResolver.ResolveAsync(detail.Data.RoomId, currentCts.Token);
                currentCts.Token.ThrowIfCancellationRequested();
                var readSequence = detail.Data.TenantId == currentUserId
                    ? detail.Data.TenantLastReadSequence
                    : detail.Data.LandlordLastReadSequence;
                _lastMarkedReadSequence = Math.Max(_lastMarkedReadSequence, readSequence);
                RoomTitle = metadata.RoomTitle;
                RoomPriceText = metadata.PriceText;
            }
            else if (polling)
            {
                var detail = await _conversationService.GetConversationDetailAsync(conversationId, currentCts.Token);
                if (!ReferenceEquals(_loadCts, currentCts) || !_isActive)
                {
                    return;
                }

                if (!detail.IsSuccess && detail.IsNotFound)
                {
                    Messages.Clear();
                    _nextBeforeSequence = null;
                    _latestLoadedSequence = 0;
                    _hasLoadedPage = false;
                    HasOlderMessages = false;
                    ErrorMessage = "This conversation is no longer available.";
                    return;
                }

                if (!detail.IsSuccess)
                {
                    ErrorMessage = detail.ErrorMessage ?? "Unable to open this conversation.";
                    return;
                }
            }

            var cursor = reset || polling ? null : _nextBeforeSequence;
            var oldestLoadedSequence = polling ? _nextBeforeSequence : _latestLoadedSequence;
            var incoming = new List<ChatMessageModel>();
            var coveredLoadedHistory = false;
            PagedMessagesResult page;
            do
            {
                var result = await _messageService.GetMessagesAsync(conversationId, PageSize, cursor, currentCts.Token);
                if (!ReferenceEquals(_loadCts, currentCts) || !_isActive)
                {
                    return;
                }

                if (result is null || !result.IsSuccess || result.Data is null)
                {
                    ErrorMessage = result?.ErrorMessage ?? "Unable to load messages.";
                    return;
                }

                page = result.Data;
                incoming.AddRange(page.Items);
                cursor = page.NextBeforeSequence;
                coveredLoadedHistory = !page.HasMore ||
                    oldestLoadedSequence is { } boundary && cursor is { } nextBefore && nextBefore <= boundary;
                // A busy conversation can gain more than one page between sync ticks.
            }
            while (polling && page.HasMore && cursor is { } beforeSequence &&
                   (oldestLoadedSequence is null || beforeSequence > oldestLoadedSequence.Value));

            if (reset)
            {
                _latestLoadedSequence = 0;
            }

            foreach (var message in previousMessages)
            {
                Messages.Remove(message);
            }

            MergeMessages(incoming, currentUserId);
            if (polling && coveredLoadedHistory)
            {
                var presentIds = incoming.Select(message => message.Id).ToHashSet(StringComparer.Ordinal);
                for (var index = Messages.Count - 1; index >= 0; index--)
                {
                    var message = Messages[index];
                    if (message.Sequence > 0 &&
                        (oldestLoadedSequence is null || message.Sequence >= oldestLoadedSequence.Value) &&
                        !presentIds.Contains(message.Id))
                    {
                        Messages.RemoveAt(index);
                    }
                }
            }
            if (!polling)
            {
                _nextBeforeSequence = page.NextBeforeSequence;
                HasOlderMessages = page.HasMore;
                _hasLoadedPage = true;
            }

            if (reset || polling)
            {
                var lastSequence = incoming.Select(message => message.Sequence).DefaultIfEmpty().Max();
                _latestLoadedSequence = Math.Max(_latestLoadedSequence, lastSequence);
                if (_latestLoadedSequence > _lastMarkedReadSequence)
                {
                    var readSequence = _latestLoadedSequence;
                    var read = await _conversationService.MarkAsReadAsync(conversationId, readSequence, currentCts.Token);
                    if (read.IsSuccess && ReferenceEquals(_loadCts, currentCts))
                    {
                        _lastMarkedReadSequence = readSequence;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (currentCts.IsCancellationRequested)
        {
            // The view was closed or a newer reload superseded this request.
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

    private void MergeMessages(IEnumerable<ChatMessageModel> page, Guid? currentUserId)
    {
        var persistedIds = Messages.Where(message => message.Sequence > 0)
            .Select(message => message.Id).ToHashSet(StringComparer.Ordinal);
        var pending = Messages.Where(message => message.Sequence == 0 && message.ClientMessageId is not null)
            .ToDictionary(message => message.ClientMessageId!, StringComparer.Ordinal);
        foreach (var message in page.OrderBy(message => message.Sequence))
        {
            var isMine = message.SenderId == currentUserId;
            ChatMessageItem? optimistic = null;
            if (isMine && message.ClientMessageId is { } clientMessageId &&
                pending.Remove(clientMessageId, out optimistic))
            {
                Messages.Remove(optimistic);
                optimistic.Confirm(message);
            }

            if (!persistedIds.Add(message.Id))
            {
                continue;
            }

            var index = Messages.Count;
            while (index > 0 && (Messages[index - 1].Sequence == 0 || Messages[index - 1].Sequence > message.Sequence))
            {
                index--;
            }

            Messages.Insert(index, optimistic ?? new ChatMessageItem(message, isMine));
        }
    }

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
        if (_isActive && !IsBusy && !IsSending)
        {
            await LoadMessagesAsync(reset: !_hasLoadedPage, polling: _hasLoadedPage);
        }
    }
}
