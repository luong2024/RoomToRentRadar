using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.Chat;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.ViewModels;

public sealed partial class ListingChatViewModel : ObservableObject, IQueryAttributable
{
    private readonly IChatApiClient _chatApiClient;
    private readonly IChatRealtimeClient _realtimeClient;
    private readonly AuthService _authService;
    private readonly INavigationService _navigationService;
    private readonly IErrorHandler _errorHandler;

    private Guid? _pendingListingId;
    private Guid? _pendingConversationId;
    private Guid? _activeConversationId;
    private Guid? _currentUserId;
    private string? _nextMessagesCursor;
    private bool _isSubscribed;

    public ListingChatViewModel(
        IChatApiClient chatApiClient,
        IChatRealtimeClient realtimeClient,
        AuthService authService,
        INavigationService navigationService,
        IErrorHandler errorHandler)
    {
        _chatApiClient = chatApiClient;
        _realtimeClient = realtimeClient;
        _authService = authService;
        _navigationService = navigationService;
        _errorHandler = errorHandler;

        QuickPrompts =
        [
            "Giá thuê và tiền cọc bao nhiêu?",
            "Phòng có những tiện ích gì?",
            "Nội quy giờ giấc và nấu ăn thế nào?",
            "Cho mình hẹn lịch xem phòng nhé"
        ];
    }

    public ObservableCollection<ChatMessageItem> Messages { get; } = [];

    public IReadOnlyList<string> QuickPrompts { get; }

    [ObservableProperty]
    private ChatConversationDto? _conversation;

    [ObservableProperty]
    private string _draftMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMoreMessages))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMoreMessages))]
    private bool _isLoadingMoreMessages;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMoreMessages))]
    private bool _hasMoreMessages;

    [ObservableProperty]
    private bool _isSending;

    [ObservableProperty]
    private bool _isAiTyping;

    [ObservableProperty]
    private bool _isRequestingHandoff;

    [ObservableProperty]
    private bool _isSignInRequired;

    public bool IsChatVisible => !IsSignInRequired;

    public bool CanLoadMoreMessages => HasMoreMessages && !IsLoadingMoreMessages && !IsLoading;

    partial void OnIsSignInRequiredChanged(bool value)
    {
        OnPropertyChanged(nameof(IsChatVisible));
    }

    public bool IsLandlordView => Conversation is not null && _currentUserId.HasValue
        ? Conversation.LandlordId == _currentUserId.Value
        : _authService.CurrentRole == AppUserRole.Landlord;

    public string ListingTitle => Conversation?.ListingTitle ?? "Hỏi đáp phòng trọ";

    public string ListingSubtitle => Conversation is null
        ? string.Empty
        : $"{Conversation.ListingPrice:N0} đ/tháng · {Conversation.ListingAddress}";

    public string StatusBadgeText => Conversation?.Status switch
    {
        ChatConversationStatus.AiActive => "AI đang hỗ trợ",
        ChatConversationStatus.HandoffPending => "Đang chờ chủ nhà",
        ChatConversationStatus.LandlordActive => "Đang chat với chủ nhà",
        ChatConversationStatus.Closed => "Đã đóng",
        _ => string.Empty
    };

    public string StatusDescription => Conversation?.Status switch
    {
        ChatConversationStatus.AiActive =>
            "Trợ lý AI trả lời ngay từ thông tin phòng. Bạn có thể chuyển tiếp cho chủ nhà bất kỳ lúc nào.",
        ChatConversationStatus.HandoffPending => IsLandlordView
            ? "Sinh viên đang chờ bạn phản hồi. Gửi tin nhắn để tiếp nhận cuộc trò chuyện."
            : "Đã gửi yêu cầu kết nối. Chủ nhà sẽ sớm tham gia cuộc trò chuyện.",
        ChatConversationStatus.LandlordActive =>
            "Chủ nhà đã tham gia cuộc trò chuyện trực tiếp.",
        ChatConversationStatus.Closed =>
            "Cuộc trò chuyện này đã được đóng.",
        _ => string.Empty
    };

    public bool CanRequestHandoff =>
        !IsLandlordView &&
        Conversation is not null &&
        Conversation.Status == ChatConversationStatus.AiActive &&
        !IsRequestingHandoff;

    public bool CanSendMessage =>
        Conversation is not null &&
        Conversation.Status != ChatConversationStatus.Closed;

    public bool ShowQuickPrompts =>
        !IsLandlordView &&
        Conversation is not null &&
        Conversation.Status is ChatConversationStatus.AiActive or ChatConversationStatus.HandoffPending;

    public bool ShowAiMentionButton =>
        !IsLandlordView &&
        Conversation is not null &&
        Conversation.Status == ChatConversationStatus.LandlordActive;

    public string InputPlaceholder => ShowAiMentionButton
        ? "Nhắn chủ nhà hoặc gõ @AI để hỏi AI..."
        : "Nhập câu hỏi về phòng trọ...";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _pendingListingId = TryParseGuid(query, "listingId");
        _pendingConversationId = TryParseGuid(query, "conversationId");
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (IsLoading)
        {
            return;
        }

        if (!await _authService.IsSignedInAsync())
        {
            _currentUserId = null;
            IsSignInRequired = true;
            return;
        }

        IsSignInRequired = false;
        IsLoading = true;
        _nextMessagesCursor = null;
        HasMoreMessages = false;

        try
        {
            _currentUserId = await _authService.GetCurrentUserIdAsync();

            ChatConversationDto conv;
            if (_pendingConversationId.HasValue)
            {
                conv = await _chatApiClient.GetConversationAsync(_pendingConversationId.Value);
            }
            else if (_pendingListingId.HasValue)
            {
                conv = await _chatApiClient.GetOrCreateListingConversationAsync(_pendingListingId.Value);
            }
            else
            {
                return;
            }

            ApplyConversation(conv);

            var page = await _chatApiClient.GetMessagesAsync(conv.Id);
            Messages.Clear();
            foreach (var msg in page.Data)
            {
                Messages.Add(CreateItem(msg));
            }

            _nextMessagesCursor = page.Pagination.NextCursor;
            HasMoreMessages = page.Pagination.HasMore && !string.IsNullOrEmpty(page.Pagination.NextCursor);

            await ConnectRealtimeAsync(conv.Id);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task LoadOlderMessagesAsync()
    {
        if (Conversation is null
            || IsLoading
            || IsLoadingMoreMessages
            || !HasMoreMessages
            || string.IsNullOrWhiteSpace(_nextMessagesCursor))
        {
            return;
        }

        IsLoadingMoreMessages = true;
        try
        {
            var page = await _chatApiClient.GetMessagesAsync(Conversation.Id, cursor: _nextMessagesCursor);
            var existingIds = Messages.Select(m => m.Id).ToHashSet();
            var insertIndex = 0;

            foreach (var msg in page.Data)
            {
                if (existingIds.Add(msg.Id))
                {
                    Messages.Insert(insertIndex++, CreateItem(msg));
                }
            }

            _nextMessagesCursor = page.Pagination.NextCursor;
            HasMoreMessages = page.Pagination.HasMore && !string.IsNullOrEmpty(page.Pagination.NextCursor);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
        finally
        {
            IsLoadingMoreMessages = false;
        }
    }

    [RelayCommand]
    private async Task SendMessageAsync()
    {
        if (Conversation is null || Conversation.Status == ChatConversationStatus.Closed)
        {
            return;
        }

        var content = DraftMessage?.Trim() ?? string.Empty;
        if (content.Length == 0)
        {
            return;
        }

        var expectAiReply = !IsLandlordView &&
            (Conversation.Status is ChatConversationStatus.AiActive or ChatConversationStatus.HandoffPending ||
             content.Contains("@ai", StringComparison.OrdinalIgnoreCase));

        // Optimistic UI: show the user's message immediately without waiting for network
        var tempId = Guid.NewGuid();
        var optimisticDto = new ChatMessageDto(
            tempId,
            Conversation.Id,
            IsLandlordView ? ChatSenderRole.Landlord : ChatSenderRole.Student,
            _currentUserId,
            _authService.CurrentDisplayName ?? (IsLandlordView ? "Chủ nhà" : "Bạn"),
            content,
            false,
            DateTime.UtcNow);
        var optimisticItem = CreateItem(optimisticDto);

        DraftMessage = string.Empty;
        Messages.Add(optimisticItem);
        IsSending = true;
        if (expectAiReply)
        {
            IsAiTyping = true;
        }

        try
        {
            var response = await _chatApiClient.SendMessageAsync(Conversation.Id, content);
            ApplyConversation(response.Conversation);

            // Replace optimistic bubble with confirmed server message
            var tempIndex = Messages.IndexOf(optimisticItem);
            if (tempIndex >= 0)
            {
                if (Messages.Any(m => m.Id == response.UserMessage.Id))
                {
                    Messages.RemoveAt(tempIndex);
                }
                else
                {
                    Messages[tempIndex] = CreateItem(response.UserMessage);
                }
            }
            else
            {
                UpsertMessage(response.UserMessage);
            }

            if (response.AiReply is not null)
            {
                UpsertMessage(response.AiReply);
            }
        }
        catch (Exception ex)
        {
            Messages.Remove(optimisticItem);
            DraftMessage = content;
            _errorHandler.HandleError(ex);
        }
        finally
        {
            IsSending = false;
            IsAiTyping = false;
        }
    }

    [RelayCommand]
    private void InsertAiMention()
    {
        var current = DraftMessage?.TrimStart() ?? string.Empty;
        if (!current.StartsWith("@AI", StringComparison.OrdinalIgnoreCase))
        {
            DraftMessage = string.IsNullOrEmpty(current) ? "@AI " : $"@AI {current}";
        }
    }

    [RelayCommand]
    private async Task SendQuickPromptAsync(string? prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return;
        }

        DraftMessage = prompt;
        await SendMessageAsync();
    }

    [RelayCommand]
    private async Task RequestHandoffAsync()
    {
        if (Conversation is null || !CanRequestHandoff)
        {
            return;
        }

        IsRequestingHandoff = true;
        OnPropertyChanged(nameof(CanRequestHandoff));
        try
        {
            var updated = await _chatApiClient.RequestHandoffAsync(Conversation.Id);
            ApplyConversation(updated);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
        finally
        {
            IsRequestingHandoff = false;
            OnPropertyChanged(nameof(CanRequestHandoff));
        }
    }

    [RelayCommand]
    private Task GoToLoginAsync() => _navigationService.GoToLoginAsync();

    [RelayCommand]
    private Task GoBackAsync() => _navigationService.GoBackAsync();

    public async Task OnDisappearingAsync()
    {
        if (_isSubscribed)
        {
            _realtimeClient.MessageReceived -= OnRealtimeMessageReceived;
            _realtimeClient.ConversationUpdated -= OnRealtimeConversationUpdated;
            _realtimeClient.Reconnected -= OnRealtimeReconnected;
            _isSubscribed = false;
        }

        if (_activeConversationId.HasValue)
        {
            try
            {
                await _realtimeClient.LeaveConversationAsync(_activeConversationId.Value);
            }
            catch
            {
                // Best effort leave on page exit.
            }
        }
    }

    private async Task ConnectRealtimeAsync(Guid conversationId)
    {
        _activeConversationId = conversationId;
        if (!_isSubscribed)
        {
            _realtimeClient.MessageReceived += OnRealtimeMessageReceived;
            _realtimeClient.ConversationUpdated += OnRealtimeConversationUpdated;
            _realtimeClient.Reconnected += OnRealtimeReconnected;
            _isSubscribed = true;
        }

        try
        {
            await _realtimeClient.JoinConversationAsync(conversationId);
        }
        catch
        {
            // Keep REST messaging functional even if SignalR handshake fails transiently.
        }
    }

    private void OnRealtimeMessageReceived(ChatMessageDto message)
    {
        if (Conversation is null || message.ConversationId != Conversation.Id)
        {
            return;
        }

        UpsertMessage(message);
    }

    private void OnRealtimeConversationUpdated(ChatConversationDto updated)
    {
        if (Conversation is null || updated.Id != Conversation.Id)
        {
            return;
        }

        ApplyConversation(updated);
    }

    private void OnRealtimeReconnected()
    {
        if (Conversation is { } conv && !IsLoading)
        {
            _ = SyncLatestAfterReconnectAsync(conv.Id);
        }
    }

    private async Task SyncLatestAfterReconnectAsync(Guid conversationId)
    {
        try
        {
            var latestConversation = await _chatApiClient.GetConversationAsync(conversationId);
            if (Conversation is null || Conversation.Id != conversationId)
            {
                return;
            }

            ApplyConversation(latestConversation);

            var latestPage = await _chatApiClient.GetMessagesAsync(conversationId);
            foreach (var msg in latestPage.Data)
            {
                UpsertMessage(msg);
            }
        }
        catch
        {
            // Best effort catch-up sync after reconnect.
        }
    }

    private void ApplyConversation(ChatConversationDto conv)
    {
        Conversation = conv;
        OnPropertyChanged(nameof(IsLandlordView));
        OnPropertyChanged(nameof(ListingTitle));
        OnPropertyChanged(nameof(ListingSubtitle));
        OnPropertyChanged(nameof(StatusBadgeText));
        OnPropertyChanged(nameof(StatusDescription));
        OnPropertyChanged(nameof(CanRequestHandoff));
        OnPropertyChanged(nameof(CanSendMessage));
        OnPropertyChanged(nameof(ShowQuickPrompts));
        OnPropertyChanged(nameof(ShowAiMentionButton));
        OnPropertyChanged(nameof(InputPlaceholder));
    }

    private void UpsertMessage(ChatMessageDto dto)
    {
        if (Messages.Any(m => m.Id == dto.Id))
        {
            return;
        }

        Messages.Add(CreateItem(dto));
    }

    private ChatMessageItem CreateItem(ChatMessageDto dto)
    {
        var isMine = IsLandlordView
            ? dto.SenderRole == ChatSenderRole.Landlord
            : dto.SenderRole == ChatSenderRole.Student;
        return new ChatMessageItem(dto, isMine);
    }

    private static Guid? TryParseGuid(IDictionary<string, object> query, string key)
    {
        if (!query.TryGetValue(key, out var raw) || raw is null)
        {
            return null;
        }

        return raw switch
        {
            Guid guid => guid,
            string str when Guid.TryParse(str, out var parsed) => parsed,
            _ => null
        };
    }
}
