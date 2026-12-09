using System.Diagnostics;

namespace RoomToRentRadar.Features.Map
{
    public partial class RoomMapPage : ContentPage
    {
        private readonly RoomMapPageModel _viewModel;

        public RoomMapPage(RoomMapPageModel vm)
        {
            InitializeComponent();
            BindingContext = _viewModel = vm;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            if (_viewModel.MapHtmlSource is null)
            {
                await _viewModel.InitializeAsync();
            }
        }

        private void OnMapWebViewNavigating(object? sender, WebNavigatingEventArgs e)
        {
            if (!e.Url.StartsWith(CampusMapService.PinScheme, StringComparison.Ordinal))
                return;

            e.Cancel = true;

            var roomIdStr = e.Url[CampusMapService.PinScheme.Length..];
            if (int.TryParse(roomIdStr, out var roomId))
                _viewModel.OnPinTapped(roomId);
        }

        private async void OnCenterIctuClicked(object? sender, EventArgs e)
        {
            // async void event handler: an exception here would crash the app, so never let one escape
            // (e.g. the WebView has not finished loading, or the page is being closed).
            try
            {
                await MapWebView.EvaluateJavaScriptAsync(CampusMapService.BuildCenterMapScript());
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[RoomMapPage] Could not re-center the map on ICTU: {ex.Message}");
            }
        }
    }
}
