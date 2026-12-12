using System.ComponentModel;
using System.Diagnostics;
using RoomToRentRadar.Features.Map.Guide;
using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Map
{
    public partial class RoomMapPage : ContentPage
    {
        private readonly RoomMapPageModel _viewModel;
        private readonly MapPublishPage _publishPage;
        private readonly MapListingManagementPage _managementPage;
        private readonly RentalGuidePage _guidePage;
        private readonly ApiRentalIssueClient _issues;
        private readonly AuthTokenStore _tokens;
        private bool _openingPublish;
        private bool _openingAccountAction;
        private bool _openingGuide;
        private bool _refreshOnReturn;

        public RoomMapPage(RoomMapPageModel vm, MapPublishPage publishPage, MapListingManagementPage managementPage,
            ApiRentalIssueClient issues, AuthTokenStore tokens, RentalGuidePage guidePage)
        {
            InitializeComponent();
            BindingContext = _viewModel = vm;
            _publishPage = publishPage;
            _managementPage = managementPage;
            _guidePage = guidePage;
            _issues = issues;
            _tokens = tokens;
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
            else if (_refreshOnReturn)
            {
                _refreshOnReturn = false;
                await _viewModel.ReloadAsync();
            }
            else
            {
                await ApplyAccountMenuAsync();
            }
        }

        private async void OnMapWebViewNavigating(object? sender, WebNavigatingEventArgs e)
        {
            if (e.Url is "rtr://rental-guide" or "rtr://rental-guide/")
            {
                e.Cancel = true;
                await OpenRentalGuideAsync();
                return;
            }

            if (e.Url is "rtr://manage-listings" or "rtr://manage-listings/")
            {
                e.Cancel = true;
                await OpenManagementPageAsync();
                return;
            }

            if (Uri.TryCreate(e.Url, UriKind.Absolute, out var uri) && uri.Scheme == "rtr" && uri.Host == "publish")
            {
                e.Cancel = true;
                await OpenPublishPageAsync(uri);
                return;
            }
            if (uri?.Scheme == "rtr" && uri.Host == "account")
            {
                e.Cancel = true;
                await OpenAccountActionAsync(uri.AbsolutePath);
                return;
            }
            if (uri?.Scheme == "rtr" && uri.Host == "external-google")
            {
                e.Cancel = true;
                await OpenGoogleMapsAsync(uri);
                return;
            }

            if (e.Url is "rtr://locate" or "rtr://locate/")
            {
                e.Cancel = true;
                if (!_viewModel.LocateCommand.IsRunning)
                    await _viewModel.LocateCommand.ExecuteAsync(null);
                return;
            }

            if (uri?.Scheme != "rtr" || uri.Host != "pin")
                return;

            e.Cancel = true;

            const string queryPrefix = "?roomId=";
            if (uri.AbsolutePath is not ("" or "/") || !uri.Query.StartsWith(queryPrefix, StringComparison.Ordinal))
                return;
            var roomIdStr = uri.Query[queryPrefix.Length..];
            if (int.TryParse(roomIdStr, out var roomId))
                await _viewModel.OnPinTappedAsync(roomId);
        }

        private async Task OpenRentalGuideAsync()
        {
            if (_openingGuide || Navigation.ModalStack.Contains(_guidePage)) return;
            _openingGuide = true;
            try
            {
                _guidePage.Prepare();
                await Navigation.PushModalAsync(_guidePage);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[RoomMapPage] Could not open the rental guide: {ex.Message}");
                await DisplayAlertAsync("Cẩm nang thuê nhà", "Chưa mở được cẩm nang. Hãy thử lại.", "Đóng");
            }
            finally { _openingGuide = false; }
        }

        private async Task OpenAccountActionAsync(string action)
        {
            if (_openingAccountAction) return;
            _openingAccountAction = true;
            try
            {
                await _tokens.LoadAsync();
                if (action is "/login" or "/register")
                {
                    var route = action == "/login" ? Constants.Routes.Login : Constants.Routes.Register;
                    await Shell.Current.GoToAsync(route, new ShellNavigationQueryParameters { ["returnToCaller"] = true });
                }
                else if ((action is "/report" or "/notifications") && _viewModel.IsSignedIn)
                {
                    if (action == "/report") await ReportSelectedRoomAsync();
                    else await ShowRentalNoticesAsync();
                }
            }
            catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            {
                await DisplayAlertAsync("Thông báo thuê nhà", "Phiên đăng nhập đã hết hạn. Hãy đăng nhập lại.", "Đóng");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[RoomMapPage] Account action failed: {ex.Message}");
                await DisplayAlertAsync("Thông báo thuê nhà", "Chưa thực hiện được. Hãy thử lại.", "Đóng");
            }
            finally { _openingAccountAction = false; }
        }

        private async Task ReportSelectedRoomAsync()
        {
            if (_viewModel.SelectedRoom is not { } room)
            {
                await DisplayAlertAsync("Báo vấn đề", "Chọn một phòng trên bản đồ hoặc danh sách rồi mở lại mục này.", "Đóng");
                return;
            }
            var reason = (await DisplayPromptAsync("Báo vấn đề về phòng", room.Title,
                accept: "Gửi", cancel: "Hủy", placeholder: "Mô tả vấn đề bạn gặp", maxLength: 500))?.Trim();
            if (reason is null) return;
            if (reason.Length < 5)
            {
                await DisplayAlertAsync("Báo vấn đề", "Nhập ít nhất 5 ký tự mô tả vấn đề.", "Đóng");
                return;
            }
            await _issues.SubmitAsync(room.Id, reason);
            await DisplayAlertAsync("Báo vấn đề", "Đã gửi. Bạn có thể theo dõi trong Thông báo thuê nhà.", "Đóng");
        }

        private async Task ShowRentalNoticesAsync()
        {
            var notices = await _issues.ListAsync();
            var items = new VerticalStackLayout { Spacing = 12 };
            if (notices.Count == 0) items.Add(new Label { Text = "Bạn chưa có thông báo thuê nhà." });
            foreach (var notice in notices)
            {
                items.Add(new Label { Text = $"Phòng #{notice.RoomId} · {notice.StatusLabel}", FontAttributes = FontAttributes.Bold });
                items.Add(new Label { Text = notice.Reason });
            }
            var close = new Button { Text = "Đóng", BackgroundColor = Color.FromArgb("#993300"), TextColor = Colors.White };
            close.Clicked += (_, _) => _ = Navigation.PopModalAsync();
            var layout = new Grid { Padding = 20, RowSpacing = 12 };
            layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            layout.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            layout.Add(new Label { Text = "Thông báo thuê nhà", FontSize = 22, FontAttributes = FontAttributes.Bold });
            layout.Add(new ScrollView { Content = items }, row: 1);
            layout.Add(close, row: 2);
            await Navigation.PushModalAsync(new ContentPage { Content = layout });
        }

        private async Task OpenGoogleMapsAsync(Uri request)
        {
            if (!request.Query.StartsWith("?url=", StringComparison.Ordinal) ||
                !Uri.TryCreate(Uri.UnescapeDataString(request.Query[5..]), UriKind.Absolute, out var url) ||
                url.Scheme != Uri.UriSchemeHttps || url.Host != "www.google.com" || !url.IsDefaultPort ||
                !string.IsNullOrEmpty(url.UserInfo) || url.AbsolutePath is not ("/maps/@" or "/maps/dir/"))
                return;

            try
            {
                if (await GoogleMapsLauncher.OpenAsync(url)) return;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[RoomMapPage] Could not open Google Maps: {ex.Message}");
            }
            await DisplayAlertAsync("Google Maps", "Chưa mở được Google Maps. Hãy thử lại.", "Đóng");
        }

        private async Task OpenManagementPageAsync()
        {
            if (_openingPublish || Navigation.ModalStack.Contains(_managementPage)) return;
            _openingPublish = true;
            try
            {
                await _tokens.LoadAsync();
                if (!_managementPage.CanOpen)
                {
                    await DisplayAlertAsync("Quản lý tin", "Hãy đăng nhập bằng tài khoản chủ trọ hoặc quản trị.", "Đóng");
                    return;
                }
                _viewModel.DismissPreviewCard();
                _managementPage.Prepare();
                _refreshOnReturn = true;
                await Navigation.PushModalAsync(_managementPage);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[RoomMapPage] Could not open listing management: {ex.Message}");
                await DisplayAlertAsync("Quản lý tin", "Chưa mở được danh sách. Hãy thử lại.", "Đóng");
            }
            finally { _openingPublish = false; }
        }

        private async Task OpenPublishPageAsync(Uri uri)
        {
            if (_openingPublish || Navigation.ModalStack.Contains(_publishPage)) return;
            _openingPublish = true;
            try
            {
                if (!PublishLocationMap.TryRead(uri, out var latitude, out var longitude, out _))
                    return;

                await _tokens.LoadAsync();
                if (!_publishPage.CanPublish)
                {
                    if (!_viewModel.IsSignedIn &&
                        await DisplayAlertAsync("Đăng phòng", "Đăng nhập bằng tài khoản chủ trọ để tạo tin.", "Đăng nhập", "Hủy"))
                    {
                        await OpenAccountActionAsync("/login");
                    }
                    else if (_viewModel.IsSignedIn)
                    {
                        await DisplayAlertAsync("Đăng phòng", "Tài khoản này không có quyền đăng phòng.", "Đóng");
                    }
                    return;
                }

                _viewModel.DismissPreviewCard();
                _publishPage.Prepare(latitude, longitude);
                await Navigation.PushModalAsync(_publishPage);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[RoomMapPage] Could not open the listing form: {ex.Message}");
                await DisplayAlertAsync("Đăng phòng", "Chưa mở được biểu mẫu. Hãy thử lại.", "Đóng");
            }
            finally { _openingPublish = false; }
        }

        private async void OnMapWebViewNavigated(object? sender, WebNavigatedEventArgs e)
        {
            await ApplyAccountMenuAsync();
            await ApplyNearbySearchAsync();
        }

        private async Task ApplyAccountMenuAsync()
        {
            await _tokens.LoadAsync();
            var signedIn = _viewModel.IsSignedIn ? "true" : "false";
            await RunMapScriptAsync(
                $"if (typeof rtrSetAccountMenu === 'function') rtrSetAccountMenu({signedIn}); else window.rtrPendingAccountState = {signedIn};",
                "update account menu");
        }

        private async Task ApplyNearbySearchAsync()
        {
            if (_viewModel.UserLocation is not { } location)
                return;

            await RunMapScriptAsync(
                CampusMapService.BuildNearbySearchScript(location.Latitude, location.Longitude),
                "update nearby rooms");
        }

        private async void OnDirectionsRequested(object? sender, EventArgs e)
        {
            if (_viewModel.SelectedRoom is not { } room) return;

            _viewModel.DismissPreviewCard();
            await RunMapScriptAsync(CampusMapService.BuildDirectionsScript(room.Id), "open directions for a room");
        }

        private async void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(RoomMapPageModel.IsPreviewCardVisible) && !_viewModel.IsPreviewCardVisible)
            {
                await RunMapScriptAsync(CampusMapService.BuildClearHighlightScript(), "clear the pin highlight");
            }

            if (e.PropertyName == nameof(RoomMapPageModel.LocationStatus))
            {
                await RunMapScriptAsync(CampusMapService.BuildLocationStatusScript(_viewModel.LocationStatus), "show location status");
                if (_viewModel.LocationStatus.Length == 0)
                    await ApplyNearbySearchAsync();
            }

            if (e.PropertyName == nameof(RoomMapPageModel.LatestReview) && _viewModel.LatestReview is { } rating)
            {
                await RunMapScriptAsync(
                    CampusMapService.BuildRatingUpdateScript(rating.RoomId, rating.Average, rating.Count),
                    "update a room rating");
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
