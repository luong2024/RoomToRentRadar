using RoomToRentRadar.ViewModels.RoomGallery;

namespace RoomToRentRadar.Views.RoomGallery;

public partial class Panorama360ViewerPage : ContentPage
{
    private readonly Panorama360ViewerViewModel _viewModel;
    private bool _isWebViewReady;
    private bool _isPageActive;

    public Panorama360ViewerPage(Panorama360ViewerViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        BindingContext = _viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _isPageActive = true;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _isPageActive = false;
        _isWebViewReady = false;
        _viewModel.SetViewerReady(false);
    }

    private void OnWebViewNavigating(object? sender, WebNavigatingEventArgs e)
    {
        _isWebViewReady = false;
        _viewModel.SetViewerReady(false);
    }

    private void OnWebViewNavigated(object? sender, WebNavigatedEventArgs e)
    {
        _isWebViewReady = _isPageActive && e.Result == WebNavigationResult.Success && !_viewModel.HasError;
        _viewModel.SetViewerReady(_isWebViewReady);
    }

    private async void OnZoomInTapped(object? sender, TappedEventArgs e)
    {
        await TryEvaluateViewerScriptAsync("if (window.zoomIn) window.zoomIn();");
    }

    private async void OnZoomOutTapped(object? sender, TappedEventArgs e)
    {
        await TryEvaluateViewerScriptAsync("if (window.zoomOut) window.zoomOut();");
    }

    private async void OnResetViewTapped(object? sender, TappedEventArgs e)
    {
        await TryEvaluateViewerScriptAsync("if (window.resetView) window.resetView();");
    }

    internal async Task<bool> TryEvaluateViewerScriptAsync(string script)
    {
        if (!_isPageActive ||
            !_isWebViewReady ||
            !_viewModel.IsControlsEnabled ||
            PanoramaWebView?.Handler is null)
        {
            return false;
        }

        try
        {
            await PanoramaWebView.EvaluateJavaScriptAsync(script);
            return true;
        }
        catch
        {
            // Ignore transient native WebView disposal/lifecycle errors so controls never crash the app.
            return false;
        }
    }
}
