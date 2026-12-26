using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Layouts;
using RoomToRentRadar.ViewModels.Chat;

namespace RoomToRentRadar.Views.Chat;

public partial class ChatBubble : AbsoluteLayout
{
    private const double BubbleSize = 60;
    private const double Edge = 12;
    private const double LauncherBottomInset = 136;
    private const double PanelBottomInset = 72;
    private readonly IServiceProvider _services;
    private readonly SemaphoreSlim _transition = new(1, 1);
    private ConversationsViewModel? _inbox;
    private ConversationViewModel? _conversation;
    private Guid? _userId;
    private bool _showLauncher = true;
    private bool _dragged;
    private DateTimeOffset _lastDragEnd;
    private bool _deleteInProgress;
    private Point? _position;
    private Point _dragStart;
    private long _panelVersion;

    public ChatBubble(IServiceProvider services)
    {
        _services = services;
        InitializeComponent();
    }

    public bool IsOpen => Panel.IsVisible;

    public void SetUser(Guid? userId)
    {
        if (_userId == userId)
        {
            return;
        }

        _userId = userId;
        _showLauncher = userId is null || Preferences.Default.Get(PreferenceKey, true);
        _position = null;
        _dragged = false;
        _lastDragEnd = default;
        _ = CloseAsync();
    }

    public Task ShowAsync(string? conversationId = null)
    {
        if (_userId is null)
        {
            return Task.CompletedTask;
        }

        _showLauncher = true;
        Preferences.Default.Set(PreferenceKey, true);
        return ShowPanelAsync(conversationId);
    }

    public Task CloseAsync()
    {
        _panelVersion++;
        Panel.IsVisible = false;
        Launcher.IsVisible = _userId.HasValue && _showLauncher;
        return ClearContentAsync();
    }

    private string PreferenceKey => $"show-chat-bubble-{_userId:N}";

    private async Task ShowPanelAsync(string? conversationId)
    {
        var version = ++_panelVersion;
        Task? load = null;
        await _transition.WaitAsync();
        try
        {
            if (_userId is null || version != _panelVersion)
            {
                return;
            }

            await StopContentAsync();
            if (_userId is null || version != _panelVersion)
            {
                return;
            }

            BackButton.IsVisible = DeleteButton.IsVisible = conversationId is not null;
            Launcher.IsVisible = false;
            Panel.IsVisible = true;
            if (conversationId is null)
            {
                var inbox = _services.GetRequiredService<ConversationsViewModel>();
                inbox.OpenInBubbleAsync = ShowPanelAsync;
                _inbox = inbox;
                ChatContent.Content = new ConversationsView { BindingContext = inbox };
                load = inbox.ActivateAsync();
            }
            else
            {
                var conversation = _services.GetRequiredService<ConversationViewModel>();
                conversation.ConversationId = conversationId;
                _conversation = conversation;
                ChatContent.Content = new ConversationView { BindingContext = conversation };
                load = conversation.ActivateAsync();
            }
        }
        finally
        {
            _transition.Release();
        }

        if (load is not null)
        {
            await load;
        }
    }

    private async Task ClearContentAsync()
    {
        await _transition.WaitAsync();
        try
        {
            await StopContentAsync();
        }
        finally
        {
            _transition.Release();
        }
    }

    private async Task StopContentAsync()
    {
        var inbox = _inbox;
        var conversation = _conversation;
        _inbox = null;
        _conversation = null;
        ChatContent.Content = null;
        if (inbox is not null)
        {
            await inbox.DeactivateAsync();
        }
        if (conversation is not null)
        {
            await conversation.DeactivateAsync();
        }
    }

    private void OnSizeChanged(object? sender, EventArgs eventArgs)
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        PlaceLauncher(_position ?? new Point(Width - BubbleSize - Edge, Height - BubbleSize - LauncherBottomInset), remember: false);
        var width = Math.Min(440, Math.Max(1, Width - Edge * 2));
        var bottom = Height >= 400 ? PanelBottomInset : Edge;
        var height = Math.Min(580, Math.Max(1, Height - bottom - Edge));
        SetLayoutBounds((BindableObject)Panel, new Rect(Width - width - Edge, Height - height - bottom, width, height));
    }

    private void PlaceLauncher(Point point, bool remember)
    {
        var x = Math.Clamp(point.X, 0, Math.Max(0, Width - BubbleSize));
        var y = Math.Clamp(point.Y, 0, Math.Max(0, Height - BubbleSize));
        SetLayoutFlags((BindableObject)Launcher, AbsoluteLayoutFlags.None);
        SetLayoutBounds((BindableObject)Launcher, new Rect(x, y, BubbleSize, BubbleSize));
        if (remember)
        {
            _position = new Point(x, y);
        }
    }

    private void OnDrag(object? sender, PanUpdatedEventArgs args)
    {
        if (args.StatusType == GestureStatus.Started)
        {
            _dragged = false;
            _dragStart = Launcher.Bounds.Location;
        }
        else if (args.StatusType == GestureStatus.Running &&
                 (_dragged || Math.Abs(args.TotalX) + Math.Abs(args.TotalY) >= 6))
        {
            _dragged = true;
            PlaceLauncher(new Point(_dragStart.X + args.TotalX, _dragStart.Y + args.TotalY), remember: true);
        }
        else if (args.StatusType is GestureStatus.Completed or GestureStatus.Canceled && _dragged)
        {
            _lastDragEnd = DateTimeOffset.UtcNow;
            _dragged = false;
        }
    }

    private async void OnLauncherTapped(object? sender, TappedEventArgs args)
    {
        if (!_dragged && DateTimeOffset.UtcNow - _lastDragEnd > TimeSpan.FromMilliseconds(250))
        {
            await ShowAsync();
        }
    }

    private async void OnInboxClicked(object? sender, EventArgs args) => await ShowPanelAsync(null);

    private async void OnMinimizeClicked(object? sender, EventArgs args) => await CloseAsync();

    private async void OnHideClicked(object? sender, EventArgs args)
    {
        _showLauncher = false;
        Preferences.Default.Set(PreferenceKey, false);
        await CloseAsync();
    }

    private async void OnDeleteClicked(object? sender, EventArgs args)
    {
        if (_conversation is not { } conversation || Shell.Current?.CurrentPage is not { } page || _deleteInProgress)
        {
            return;
        }

        _deleteInProgress = true;
        try
        {
            var confirmed = await page.DisplayAlertAsync("Delete conversation?",
                "This removes the chat history from your account. New messages can reopen the conversation.",
                "Delete", "Cancel");
            if (confirmed && ReferenceEquals(conversation, _conversation) &&
                await conversation.DeleteAsync() && ReferenceEquals(conversation, _conversation))
            {
                await ShowPanelAsync(null);
            }
        }
        finally
        {
            _deleteInProgress = false;
        }
    }
}
