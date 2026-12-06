using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class ChatConversationPage : ContentPage
{
    private readonly ChatConversationPageModel _viewModel;
    private bool _isNearEnd = true;
    private bool _hasScrolledToEnd;

    public ChatConversationPage(ChatConversationPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        ComposerEditor.HandlerChanged += OnComposerHandlerChanged;
    }

    // Remove the default Android EditText underline inside the rounded composer (same approach as ReportListingPage).
    private void OnComposerHandlerChanged(object? sender, EventArgs e)
    {
#if ANDROID
        if (ComposerEditor.Handler?.PlatformView is Android.Widget.EditText editText)
        {
            editText.Background = null;
            editText.SetPadding(0, 0, 0, 0);
            editText.Gravity = Android.Views.GravityFlags.CenterVertical;
        }
#endif
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.OlderRowsInserted += OnOlderRowsInserted;
        _viewModel.ScrollToEndRequested += OnScrollToEndRequested;
        await _viewModel.AppearAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.OlderRowsInserted -= OnOlderRowsInserted;
        _viewModel.ScrollToEndRequested -= OnScrollToEndRequested;
        _viewModel.Disappear();
    }

    /// <summary>Loads older history when the user scrolls near the top (US14 AC4).</summary>
    private void OnMessagesScrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        _isNearEnd = e.LastVisibleItemIndex >= _viewModel.Items.Count - 2;

        if (e.VerticalDelta < 0 && e.FirstVisibleItemIndex <= 2 && _viewModel.LoadOlderCommand.CanExecute(null))
        {
            _viewModel.LoadOlderCommand.Execute(null);
        }
    }

    /// <summary>Keeps the message the user was reading in place after older rows are inserted above it.</summary>
    private void OnOlderRowsInserted(int inserted) =>
        Dispatcher.Dispatch(() => ScrollToRow(inserted, animate: false));

    /// <summary>
    /// <paramref name="force"/>: my own send or the first load. Otherwise a new message only scrolls the list
    /// when the reader is already at the bottom, so reading older history is never interrupted.
    /// </summary>
    private void OnScrollToEndRequested(bool force)
    {
        if (!force && !_isNearEnd)
        {
            return;
        }

        var animate = _hasScrolledToEnd;
        _hasScrolledToEnd = true;
        Dispatcher.Dispatch(() => ScrollToRow(_viewModel.Items.Count - 1, animate, ScrollToPosition.End));

        // Rows are measured lazily (and the list may only just have become visible), so the first jump can
        // stop short of the real end; one more silent pass lands exactly on the last row.
        Dispatcher.DispatchDelayed(
            TimeSpan.FromMilliseconds(250),
            () => ScrollToRow(_viewModel.Items.Count - 1, animate: false, ScrollToPosition.End));
        _isNearEnd = true;
    }

    private void ScrollToRow(int index, bool animate, ScrollToPosition position = ScrollToPosition.Start)
    {
        if (index < 0 || index >= _viewModel.Items.Count)
        {
            return;
        }

        MessagesList.ScrollTo(index, position: position, animate: animate);
    }
}
