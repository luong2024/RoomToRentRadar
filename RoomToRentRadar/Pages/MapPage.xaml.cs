namespace RoomToRentRadar.Pages;

public partial class MapPage : ContentPage
{
    private readonly PageModels.MapPageModel _viewModel;
    private Window? _watchedWindow;

    public MapPage(PageModels.MapPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        WatchWindow(Window ?? Application.Current?.Windows.FirstOrDefault());
        await _viewModel.InitializeAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        WatchWindow(null);
        _viewModel.StopLocationUpdates();
        _viewModel.RememberView();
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
