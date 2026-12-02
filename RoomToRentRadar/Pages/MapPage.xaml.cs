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
    }

    // The Android Back button closes the open card, sheet or list before it leaves the app.
    protected override bool OnBackButtonPressed() => _viewModel.HandleBack() || base.OnBackButtonPressed();

    // The half sheet fits the map's height, and the tile attribution moves above it (ADR-006).
    private void MakeRoomForSheet()
    {
        if (HalfPanel.Content is RoomHalfSheet sheet)
        {
            sheet.AvailableHeight = Map.Height;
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
