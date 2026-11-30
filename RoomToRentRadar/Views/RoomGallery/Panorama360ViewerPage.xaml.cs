using RoomToRentRadar.ViewModels.RoomGallery;

namespace RoomToRentRadar.Views.RoomGallery;

public partial class Panorama360ViewerPage : ContentPage
{
    public Panorama360ViewerPage(Panorama360ViewerViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    private async void OnZoomInTapped(object? sender, TappedEventArgs e)
    {
        await PanoramaWebView.EvaluateJavaScriptAsync("if (window.zoomIn) window.zoomIn();");
    }

    private async void OnZoomOutTapped(object? sender, TappedEventArgs e)
    {
        await PanoramaWebView.EvaluateJavaScriptAsync("if (window.zoomOut) window.zoomOut();");
    }

    private async void OnResetViewTapped(object? sender, TappedEventArgs e)
    {
        await PanoramaWebView.EvaluateJavaScriptAsync("if (window.resetView) window.resetView();");
    }
}
