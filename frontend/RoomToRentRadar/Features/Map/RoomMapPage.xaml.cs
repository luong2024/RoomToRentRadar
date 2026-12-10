using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace RoomToRentRadar.Features.Map
{
    public partial class RoomMapPage : ContentPage
    {
        private readonly RoomMapPageModel _viewModel;

        public RoomMapPage(RoomMapPageModel vm)
        {
            InitializeComponent();
            BindingContext = _viewModel = vm;
            // T06.2 (US06 AC2): page and PageModel are created together (transient), so no unsubscribe is needed.
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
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
            if (!Uri.TryCreate(e.Url, UriKind.Absolute, out var uri) || uri.Scheme != "rtr" || uri.Host != "pin")
                return;

            e.Cancel = true;
            const string queryPrefix = "?roomId=";
            if (uri.AbsolutePath is not ("" or "/") || !uri.Query.StartsWith(queryPrefix, StringComparison.Ordinal))
                return;

            if (int.TryParse(uri.Query.AsSpan(queryPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var roomId) &&
                roomId > 0)
                _viewModel.OnPinTapped(roomId);
        }

        private async void OnCenterIctuClicked(object? sender, EventArgs e) =>
            await RunMapScriptAsync(CampusMapService.BuildCenterMapScript(), "re-center the map on ICTU");

        /// <summary>T06.2: when the preview card closes, the highlighted pin goes back to normal (US06 AC2).</summary>
        private async void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(RoomMapPageModel.IsPreviewCardVisible) && !_viewModel.IsPreviewCardVisible)
            {
                await RunMapScriptAsync(CampusMapService.BuildClearHighlightScript(), "clear the pin highlight");
            }
        }

        /// <summary>
        /// Runs a script in the map. Callers are async void event handlers, where an exception would crash
        /// the app, so none may escape (e.g. the WebView has not finished loading, or the page is closing).
        /// </summary>
        private async Task RunMapScriptAsync(string script, string action)
        {
            try
            {
                await MapWebView.EvaluateJavaScriptAsync(script);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[RoomMapPage] Could not {action}: {ex.Message}");
            }
        }
    }
}
