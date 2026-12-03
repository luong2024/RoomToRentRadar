using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Constants;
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

    public ObservableCollection<ChatConversationItem> Conversations { get; } = [];

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    private bool _onlyHandoffPending;

    [ObservableProperty]
    private bool _isSignInRequired;

    public bool IsInboxVisible => !IsSignInRequired;

    partial void OnIsSignInRequiredChanged(bool value)
    {
        OnPropertyChanged(nameof(IsInboxVisible));
    }

    public bool IsLandlord => authService.CurrentRole == AppUserRole.Landlord;

    public string ScreenTitle => IsLandlord ? "Tin nhắn từ sinh viên" : "Hội thoại của tôi";

    public bool IsEmpty => !IsLoading && Conversations.Count == 0;

    partial void OnOnlyHandoffPendingChanged(bool value)
    {
        _ = LoadAsync();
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
            IsSignInRequired = true;
            return;
        }

        IsSignInRequired = false;

        IsLoading = true;
        OnPropertyChanged(nameof(IsEmpty));
        try
        {
            var asLandlord = IsLandlord;
            var statusFilter = asLandlord && OnlyHandoffPending
                ? ChatConversationStatus.HandoffPending
                : (ChatConversationStatus?)null;

            var page = await chatApiClient.GetConversationsAsync(
                asLandlord: asLandlord,
                status: statusFilter);

            Conversations.Clear();
            foreach (var item in page.Data)
            {
                Conversations.Add(new ChatConversationItem(item, asLandlord));
            }

            if (!_isSubscribed)
            {
                realtimeClient.ConversationUpdated += OnConversationUpdated;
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
            _isSubscribed = false;
        }
    }

    private void OnConversationUpdated(ChatConversationDto conversation)
    {
        _ = LoadAsync();
    }
}
