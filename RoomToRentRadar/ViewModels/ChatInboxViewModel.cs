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

public sealed partial class ChatInboxViewModel(
    IChatApiClient chatApiClient,
    IChatRealtimeClient realtimeClient,
    AuthService authService,
    INavigationService navigationService,
    IErrorHandler errorHandler) : ObservableObject
{
    private bool _isSubscribed;
    private bool _hasInitializedMode;
    private bool _pendingReload;
    private Guid? _currentUserId;
    private string? _nextCursor;

    public ObservableCollection<ChatConversationItem> Conversations { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMore))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMore))]
    private bool _isLoadingMore;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMore))]
    private bool _hasMoreConversations;

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    private bool _onlyHandoffPending;

    [ObservableProperty]
    private bool _isSignInRequired;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLandlord))]
    [NotifyPropertyChangedFor(nameof(ShowHandoffFilter))]
    [NotifyPropertyChangedFor(nameof(ScreenTitle))]
    private bool _isViewingLandlordInbox;

    public bool IsInboxVisible => !IsSignInRequired;

    public bool CanLoadMore => HasMoreConversations && !IsLoadingMore && !IsLoading;

    partial void OnIsSignInRequiredChanged(bool value)
    {
        OnPropertyChanged(nameof(IsInboxVisible));
    }

    public bool IsLandlordAccount => authService.CurrentRole == AppUserRole.Landlord;

    public bool IsLandlord => IsViewingLandlordInbox;

    public bool ShowHandoffFilter => IsViewingLandlordInbox;

    public string ScreenTitle => IsViewingLandlordInbox ? "Tin nhắn từ sinh viên" : "Hội thoại của tôi";

    public bool IsEmpty => !IsLoading && Conversations.Count == 0;

    partial void OnOnlyHandoffPendingChanged(bool value)
    {
        if (IsViewingLandlordInbox)
        {
            _ = LoadAsync();
        }
    }

    [RelayCommand]
    private async Task SelectLandlordInboxAsync()
    {
        if (!IsLandlordAccount || IsViewingLandlordInbox)
        {
            return;
        }

        IsViewingLandlordInbox = true;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task SelectStudentInboxAsync()
    {
        if (!IsViewingLandlordInbox)
        {
            return;
        }

        IsViewingLandlordInbox = false;
        await LoadAsync();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsLoading)
        {
            return;
        }

        if (!await authService.IsSignedInAsync())
        {
            _currentUserId = null;
            _hasInitializedMode = false;
            IsViewingLandlordInbox = false;
            IsSignInRequired = true;
            OnPropertyChanged(nameof(IsLandlordAccount));
            return;
        }

        IsSignInRequired = false;
        OnPropertyChanged(nameof(IsLandlordAccount));

        if (!_hasInitializedMode)
        {
            IsViewingLandlordInbox = IsLandlordAccount;
            _hasInitializedMode = true;
        }
        else if (!IsLandlordAccount && IsViewingLandlordInbox)
        {
            IsViewingLandlordInbox = false;
        }

        IsLoading = true;
        _nextCursor = null;
        HasMoreConversations = false;
        OnPropertyChanged(nameof(IsEmpty));
        try
        {
            _currentUserId = await authService.GetCurrentUserIdAsync();

            var asLandlord = IsViewingLandlordInbox;
            var statusFilter = asLandlord && OnlyHandoffPending
                ? ChatConversationStatus.HandoffPending
                : (ChatConversationStatus?)null;

            var page = await chatApiClient.GetConversationsAsync(
                asLandlord: asLandlord,
                status: statusFilter,
                cursor: null);

            Conversations.Clear();
            foreach (var item in page.Data)
            {
                Conversations.Add(CreateConversationItem(item, asLandlord));
            }

            _nextCursor = page.Pagination.NextCursor;
            HasMoreConversations = page.Pagination.HasMore && !string.IsNullOrEmpty(page.Pagination.NextCursor);

            if (!_isSubscribed)
            {
                realtimeClient.ConversationUpdated += OnConversationUpdated;
                realtimeClient.Reconnected += OnRealtimeReconnected;
                _isSubscribed = true;
            }

            try
            {
                await realtimeClient.EnsureConnectedAsync();
            }
            catch
            {
                // Keep REST inbox working even if SignalR is temporarily unreachable.
            }
        }
        catch (Exception ex)
        {
            errorHandler.HandleError(ex);
        }
        finally
        {
            IsLoading = false;
            IsRefreshing = false;
            OnPropertyChanged(nameof(IsEmpty));

            if (_pendingReload)
            {
                _pendingReload = false;
                _ = LoadAsync();
            }
        }
    }

    [RelayCommand]
    public async Task LoadMoreAsync()
    {
        if (IsLoading
            || IsLoadingMore
            || !HasMoreConversations
            || string.IsNullOrWhiteSpace(_nextCursor))
        {
            return;
        }

        IsLoadingMore = true;
        try
        {
            var asLandlord = IsViewingLandlordInbox;
            var statusFilter = asLandlord && OnlyHandoffPending
                ? ChatConversationStatus.HandoffPending
                : (ChatConversationStatus?)null;

            var page = await chatApiClient.GetConversationsAsync(
                asLandlord: asLandlord,
                status: statusFilter,
                cursor: _nextCursor);

            var existingIds = Conversations.Select(c => c.Id).ToHashSet();
            foreach (var item in page.Data)
            {
                if (existingIds.Add(item.Id))
                {
                    Conversations.Add(CreateConversationItem(item, asLandlord));
                }
            }

            _nextCursor = page.Pagination.NextCursor;
            HasMoreConversations = page.Pagination.HasMore && !string.IsNullOrEmpty(page.Pagination.NextCursor);
        }
        catch (Exception ex)
        {
            errorHandler.HandleError(ex);
        }
        finally
        {
            IsLoadingMore = false;
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    [RelayCommand]
    private async Task OpenConversationAsync(ChatConversationItem? item)
    {
        if (item is null)
        {
            return;
        }

        await navigationService.GoToChatConversationAsync(item.Id);
    }

    [RelayCommand]
    private Task GoToLoginAsync() => navigationService.GoToLoginAsync();

    [RelayCommand]
    private Task GoBackAsync() => navigationService.GoBackAsync();

    public void OnDisappearing()
    {
        if (_isSubscribed)
        {
            realtimeClient.ConversationUpdated -= OnConversationUpdated;
            realtimeClient.Reconnected -= OnRealtimeReconnected;
            _isSubscribed = false;
        }
    }

    private ChatConversationItem CreateConversationItem(ChatConversationSummaryDto item, bool fallbackAsLandlord)
    {
        var isLandlordInConversation = _currentUserId.HasValue
            ? item.LandlordId == _currentUserId.Value
            : fallbackAsLandlord;
        return new ChatConversationItem(item, isLandlordInConversation);
    }

    private void OnConversationUpdated(ChatConversationDto conversation)
    {
        TriggerReload();
    }

    private void OnRealtimeReconnected()
    {
        TriggerReload();
    }

    private void TriggerReload()
    {
        if (IsLoading)
        {
            _pendingReload = true;
            return;
        }

        _ = LoadAsync();
    }
}
