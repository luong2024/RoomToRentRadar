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
        ErrorMessage = string.Empty;
        IsSending = true;
        try
        {
            var result = await _messageService.SendMessageAsync(ConversationId, clientMessageId, content);
            if (!result.IsSuccess || result.Data is null)
            {
                optimistic.DeliveryStatus = ChatMessageDeliveryStatus.Failed;
                ErrorMessage = result.ErrorMessage ?? "Message could not be sent.";
                return;
            }

            optimistic.Confirm(result.Data);
        }
        catch (Exception)
        {
            optimistic.DeliveryStatus = ChatMessageDeliveryStatus.Failed;
            ErrorMessage = "Message could not be sent. Please try again.";
        }
        finally
        {
            IsSending = false;
        }
    }

    private bool CanSend() => !IsSending && !string.IsNullOrWhiteSpace(Draft);

    private async Task LoadMessagesAsync(bool reset)
    {
        if (string.IsNullOrWhiteSpace(ConversationId))
        {
            ErrorMessage = "Conversation information is missing.";
            return;
        }

        if (!_sessionService.IsAuthenticated)
        {
            ErrorMessage = "Please sign in to view messages.";
            return;
        }

        var currentCts = new CancellationTokenSource();
        Interlocked.Exchange(ref _loadCts, currentCts)?.Cancel();
        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            if (reset)
            {
                var detail = await _conversationService.GetConversationDetailAsync(ConversationId, currentCts.Token);
                if (!detail.IsSuccess || detail.Data is null)
                {
                    ErrorMessage = detail.ErrorMessage ?? "Unable to open this conversation.";
                    return;
                }

                var metadata = await _metadataResolver.ResolveAsync(detail.Data.RoomId, currentCts.Token);
                RoomTitle = metadata.RoomTitle;
                RoomPriceText = metadata.PriceText;
            }

            var result = await _messageService.GetMessagesAsync(ConversationId, PageSize, reset ? null : _nextBeforeSequence, currentCts.Token);
            if (!ReferenceEquals(_loadCts, currentCts) || !_isActive)
            {
                return;
            }

            if (!result.IsSuccess || result.Data is null)
            {
                ErrorMessage = result.ErrorMessage ?? "Unable to load messages.";
                return;
            }

            var currentUserId = _sessionService.CurrentUser?.Id;
            var page = result.Data.Items
                .OrderBy(message => message.Sequence)
                .Select(message => new ChatMessageItem(message, message.SenderId == currentUserId))
                .ToList();

            if (reset)
            {
                var optimistic = Messages.Where(message => message.IsSending || message.IsFailed).ToArray();
                Messages.Clear();
                foreach (var message in page)
                {
                    Messages.Add(message);
                }
                foreach (var message in optimistic)
                {
                    Messages.Add(message);
                }
            }
            else
            {
                for (var index = page.Count - 1; index >= 0; index--)
                {
                    Messages.Insert(0, page[index]);
                }
            }

            _nextBeforeSequence = result.Data.NextBeforeSequence;
            HasOlderMessages = result.Data.HasMore;
            var lastSequence = Messages.Where(message => message.Sequence > 0).Select(message => message.Sequence).DefaultIfEmpty().Max();
            if (lastSequence > 0)
            {
                _ = _conversationService.MarkAsReadAsync(ConversationId, lastSequence, CancellationToken.None);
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
            await LoadMessagesAsync(reset: true);
        }
    }
}
