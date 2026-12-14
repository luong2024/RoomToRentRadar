using RoomToRentRadar.Pages.Controls.MapPanels;

namespace RoomToRentRadar.Pages;

public partial class MapPage : ContentPage
{
    private readonly PageModels.MapPageModel _viewModel;
    private Window? _watchedWindow;
    private readonly LazyView[] _panels;

    public MapPage(PageModels.MapPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        _panels = [PreviewPanel, HalfPanel, ListPanel, FullPanel, RulesPanel, DirectionsHost];
        Map.SizeChanged += (_, _) => MakeRoomForSheet();
        HalfPanel.SizeChanged += (_, _) => MakeRoomForSheet();
        HalfPanel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsVisible))
            {
                MakeRoomForSheet();
            }
        };
        // A layout change reaches the map and the panel one after the other, so both report it.
        DirectionsHost.SizeChanged += (_, _) => MakeRoomForSheet();
        DirectionsHost.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsVisible))
            {
                MakeRoomForSheet();
            }
            else if (e.PropertyName == nameof(DirectionsHost.Content) &&
                     DirectionsHost.Content is DirectionsPanel directions)
            {
                // The panel is built anew each time the page resumes, so there is nothing to unsubscribe.
                directions.SheetHeightChanged += (_, _) => MakeRoomForSheet();
                MakeRoomForSheet();
            }
        };
    }

    // The Android Back button closes the open card, sheet or list before it leaves the app.
    protected override bool OnBackButtonPressed() => _viewModel.HandleBack() || base.OnBackButtonPressed();

    // The half sheet fits the map's height, and the map credit moves above any sheet that reaches the
    // bottom edge (ADR-006). Cards with a margin below leave room for the credit under them.
    private void MakeRoomForSheet()
    {
        if (HalfPanel.Content is RoomHalfSheet sheet)
        {
            sheet.AvailableHeight = Map.Height;
        }

        if (DirectionsHost.IsVisible && DirectionsHost.Content is DirectionsPanel directions)
        {
            // The directions reach below the map, over the row of the bottom bar.
            Map.AttributionOffset = Math.Max(0, directions.SheetHeight - Math.Max(0, DirectionsHost.Height - Map.Height));
            return;
        }

        Map.AttributionOffset = HalfPanel.IsVisible ? Math.Max(0, HalfPanel.Height) : 0;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        WatchWindow(Window ?? Application.Current?.Windows.FirstOrDefault());
        foreach (var panel in _panels)
        {
            panel.Resume();
        }

        await _viewModel.InitializeAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        WatchWindow(null);
        foreach (var panel in _panels)
        {
            panel.Suspend();
        }

        _viewModel.StopLocationUpdates();
        _viewModel.RememberView();
        _ = _viewModel.FlushPendingRemovalsAsync();
    }

    // Leaving the app and coming back (for example from the system settings) does not make the page
    // disappear, so the window tells when to stop and resume the position (BR-LOC-02).
    private void WatchWindow(Window? window)
    {
        if (_watchedWindow is not null)
        {
            _watchedWindow.Stopped -= OnWindowStopped;
            _watchedWindow.Resumed -= OnWindowResumed;
        }

        _watchedWindow = window;
        if (window is not null)
        {
            window.Stopped += OnWindowStopped;
            window.Resumed += OnWindowResumed;
        }
    }

    private void OnWindowStopped(object? sender, EventArgs e) => _viewModel.StopLocationUpdates();

    private async void OnWindowResumed(object? sender, EventArgs e) => await _viewModel.InitializeAsync();
}
