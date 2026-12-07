using System.Globalization;
using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Views;
using Fonts;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Views.Authentication;
using RoomToRentRadar.Views.Profile;
using RoomToRentRadar.Views.RoomListings;
using RoomToRentRadar.ViewModels.RoomListings;
using RoomToRentRadar.Services.Notifications;
using RoomToRentRadar.Shared.Services;
using Font = Microsoft.Maui.Font;

namespace RoomToRentRadar
{
    public partial class AppShell : Shell
    {
        private IAuthenticationSessionService? _sessionService;
        private readonly IRouteGuardService? _routeGuardService;
        private readonly IPushNotificationService? _pushNotificationService;
        private bool _isRedirecting;
        private bool _isLogoutInProgress;
        private volatile bool _isSigningOut;

        public AppShell() : this(null, null)
        {
        }

        public AppShell(
            IAuthenticationSessionService? sessionService,
            IRouteGuardService? routeGuardService)
        {
            LocalizationResourceManager.Instance.SetCulture(new CultureInfo("en"));
            InitializeComponent();
            _sessionService = sessionService;
            _routeGuardService = routeGuardService;
            UpdateAuthVisibility();
            Routing.RegisterRoute(AppRoutes.RoomDetail, typeof(RoomToRentRadar.Views.RoomDetails.RoomDetailPage));
            Routing.RegisterRoute(AppRoutes.PhotoViewer, typeof(RoomToRentRadar.Views.RoomGallery.PhotoGalleryViewerPage));
            Routing.RegisterRoute(AppRoutes.PanoramaViewer, typeof(RoomToRentRadar.Views.RoomGallery.Panorama360ViewerPage));
            Routing.RegisterRoute(AppRoutes.RoomComparison, typeof(RoomToRentRadar.Views.RoomDetails.RoomComparisonPage));
            Routing.RegisterRoute(AppRoutes.RoomDetails, typeof(RoomDetailsPage));
            Routing.RegisterRoute(AppRoutes.CreateListing, typeof(CreateListingPage));
            Routing.RegisterRoute(AppRoutes.AlertSettings, typeof(RoomToRentRadar.Views.Notifications.AlertSettingsPage));
            Routing.RegisterRoute(AppRoutes.MyListings, typeof(MyListingsPage));
            Routing.RegisterRoute(AppRoutes.EditListing, typeof(EditListingPage));
            Routing.RegisterRoute(AppRoutes.ListingLocationPicker, typeof(ListingLocationPickerPage));

            if (_sessionService != null)
            {
                _sessionService.CurrentUserChanged += OnCurrentUserChanged;
            }
            UpdateAuthVisibility();
        }

        public AppShell(
            RoomListingsPage roomListingsPage,
            AuthPage authPage,
            ProfilePage profilePage,
            IAuthenticationSessionService sessionService,
            IRouteGuardService routeGuardService,
            IPushNotificationService? pushNotificationService = null)
        {
            LocalizationResourceManager.Instance.SetCulture(new CultureInfo("en"));
            InitializeComponent();
            _sessionService = sessionService;
            _routeGuardService = routeGuardService;
            _pushNotificationService = pushNotificationService;
            UpdateAuthVisibility();

            RoomListingsShellContent.Content = roomListingsPage;
            AuthShellContent.Content = authPage;
            ProfileShellContent.Content = profilePage;

            Routing.RegisterRoute(AppRoutes.RoomDetail, typeof(RoomToRentRadar.Views.RoomDetails.RoomDetailPage));
            Routing.RegisterRoute(AppRoutes.PhotoViewer, typeof(RoomToRentRadar.Views.RoomGallery.PhotoGalleryViewerPage));
            Routing.RegisterRoute(AppRoutes.PanoramaViewer, typeof(RoomToRentRadar.Views.RoomGallery.Panorama360ViewerPage));
            Routing.RegisterRoute(AppRoutes.RoomComparison, typeof(RoomToRentRadar.Views.RoomDetails.RoomComparisonPage));
            Routing.RegisterRoute(AppRoutes.RoomDetails, typeof(RoomDetailsPage));
            Routing.RegisterRoute(AppRoutes.CreateListing, typeof(CreateListingPage));
            Routing.RegisterRoute(AppRoutes.AlertSettings, typeof(RoomToRentRadar.Views.Notifications.AlertSettingsPage));
            Routing.RegisterRoute(AppRoutes.MyListings, typeof(MyListingsPage));
            Routing.RegisterRoute(AppRoutes.EditListing, typeof(EditListingPage));
            Routing.RegisterRoute(AppRoutes.ListingLocationPicker, typeof(ListingLocationPickerPage));

            if (_sessionService != null)
            {
                _sessionService.CurrentUserChanged += OnCurrentUserChanged;
            }
            UpdateAuthVisibility();
        }

        protected override async void OnNavigating(ShellNavigatingEventArgs args)
        {
            base.OnNavigating(args);

            if (ShouldCancelNavigationForActiveSubmission(
                CurrentPage,
                _isRedirecting,
                _sessionService?.IsAuthenticated ?? true))
            {
                args.Cancel();
                return;
            }

            if (_isRedirecting || _routeGuardService == null || _sessionService == null
                || args.Source == ShellNavigationSource.Pop || args.Source == ShellNavigationSource.PopToRoot)
            {
                return;
            }

            var targetUri = args.Target?.Location?.OriginalString;
            if (string.IsNullOrWhiteSpace(targetUri) || targetUri == "..")
            {
                return;
            }

            var deferral = args.GetDeferral();
            RouteGuardDecision decision;
            try
            {
                decision = await _routeGuardService.InterceptNavigationAsync(targetUri);
            }
            catch
            {
                // Fail-closed: cancel navigation and redirect to a safe fallback route when guard check throws
                decision = new RouteGuardDecision(
                    RouteAccessStatus.RequiresAuthentication,
                    IsAllowed: false,
                    RedirectRoute: AppRoutes.Explore);
            }

            if (decision.IsAllowed)
            {
                deferral.Complete();
                return;
            }

            args.Cancel();
            deferral.Complete();

            var redirectRoute = decision.RedirectRoute ?? AppRoutes.Explore;
            var alertMessage = decision.AlertMessage;
            var isRoleMismatch = decision.Status == RouteAccessStatus.AccessDeniedRoleMismatch;

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                if (_isRedirecting)
                {
                    return;
                }

                try
                {
                    _isRedirecting = true;
                    if (Current != null)
                    {
                        await ShellNavigationService.NavigateAsync(Current, redirectRoute);
                    }

                    if (isRoleMismatch && !string.IsNullOrWhiteSpace(alertMessage))
                    {
                        if (Current?.CurrentPage != null)
                        {
                            await Current.CurrentPage.DisplayAlertAsync("Access Denied", alertMessage, "OK");
                        }
                        else
                        {
                            await DisplaySnackbarAsync(alertMessage);
                        }
                    }
                }
                catch
                {
                    // Suppress navigation transition race errors
                }
                finally
                {
                    _isRedirecting = false;
                }
            });
        }

        private void OnCurrentUserChanged(object? sender, AuthUser? user)
        {
            // Capture the owner of the redirect before dispatching the session notification to the UI.
            var wasSigningOut = _isSigningOut;
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                UpdateAuthVisibility();

                if (user != null)
                {
                    if (_pushNotificationService is not null)
                    {
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                await _pushNotificationService.RegisterIfPermissionGrantedAsync();
                            }
                            catch
                            {
                                // Best-effort silent token ownership sync on sign-in / account switch.
                            }
                        });
                    }

                    return;
                }

                if (_isRedirecting || Current is not { } shell)
                {
                    return;
                }

                var loginRedirect = GetSessionLossRedirect(
                    _routeGuardService, shell.CurrentState?.Location?.OriginalString, wasSigningOut || _isSigningOut);
                if (loginRedirect is null)
                {
                    return;
                }

                try
                {
                    _isRedirecting = true;
                    await shell.GoToAsync(loginRedirect);
                }
                catch
                {
                    // Suppress navigation exceptions on background session teardown
                }
                finally
                {
                    _isRedirecting = false;
                }
            });
        }

        internal static string? GetSessionLossRedirect(IRouteGuardService? guard, string? currentUri, bool isSigningOut)
        {
            if (isSigningOut || guard is null || string.IsNullOrWhiteSpace(currentUri))
            {
                return null;
            }

            return guard.EvaluateRouteAccess(currentUri, null) == RouteAccessStatus.RequiresAuthentication
                ? guard.BuildLoginRedirectRoute(currentUri)
                : null;
        }

        internal static bool ShouldCancelNavigationForActiveSubmission(
            Page? currentPage,
            bool isRedirecting,
            bool isAuthenticated)
        {
            var guard = currentPage?.BindingContext as ISubmissionNavigationGuard;
            return ShouldCancelNavigationForActiveSubmission(guard, isRedirecting, isAuthenticated);
        }

        internal static bool ShouldCancelNavigationForActiveSubmission(
            ISubmissionNavigationGuard? guard,
            bool isRedirecting,
            bool isAuthenticated)
        {
            if (isRedirecting || !isAuthenticated || guard is null)
            {
                return false;
            }

            return guard.ShouldBlockNavigation();
        }

        public void ConfigureSession(IAuthenticationSessionService sessionService)
        {
            if (ReferenceEquals(_sessionService, sessionService)) return;

            if (_sessionService is not null)
            {
                _sessionService.CurrentUserChanged -= OnCurrentUserChanged;
            }

            _sessionService = sessionService;
            _sessionService.CurrentUserChanged += OnCurrentUserChanged;
            UpdateAuthVisibility();
        }

        private void UpdateAuthVisibility()
        {
            var isAuthenticated = _sessionService?.IsAuthenticated == true;
            if (ProfileShellContent != null)
            {
                Shell.SetFlyoutItemIsVisible(ProfileShellContent, false);
            }

            if (AuthFlyoutItem != null)
            {
                AuthFlyoutItem.IsVisible = !isAuthenticated;
                Shell.SetFlyoutItemIsVisible(AuthFlyoutItem, !isAuthenticated);
            }

            if (AuthShellContent != null)
            {
                AuthShellContent.IsVisible = !isAuthenticated;
                Shell.SetFlyoutItemIsVisible(AuthShellContent, !isAuthenticated);
            }

            if (LogoutMenuItem != null)
            {
                Shell.SetFlyoutItemIsVisible(LogoutMenuItem, isAuthenticated);
            }

            if (AlertSettingsShellContent != null)
            {
                AlertSettingsShellContent.IsVisible = isAuthenticated;
                Shell.SetFlyoutItemIsVisible(AlertSettingsShellContent, isAuthenticated);
            }

            if (CreateListingShellContent != null)
            {
                var canAccessCreateListing = _routeGuardService != null &&
                    _routeGuardService.EvaluateRouteAccess(AppRoutes.CreateListing, _sessionService?.CurrentUser) == RouteAccessStatus.Allowed;
                CreateListingShellContent.IsVisible = canAccessCreateListing;
                Shell.SetFlyoutItemIsVisible(CreateListingShellContent, canAccessCreateListing);
            }

            if (MyListingsShellContent != null)
            {
                var canAccessMyListings = _routeGuardService != null &&
                    _routeGuardService.EvaluateRouteAccess(AppRoutes.MyListings, _sessionService?.CurrentUser) == RouteAccessStatus.Allowed;
                MyListingsShellContent.IsVisible = canAccessMyListings;
                Shell.SetFlyoutItemIsVisible(MyListingsShellContent, canAccessMyListings);
            }
        }

        internal Task OpenAccountAsync() =>
            NavigateProtectedTabAsync($"//{AppRoutes.Profile}");

        internal Task OpenManageRoomsAsync() =>
            NavigateProtectedTabAsync("//my-listings");

        private async Task NavigateProtectedTabAsync(string route)
        {
            if (_routeGuardService is null)
            {
                return;
            }

            // Guard protected top-level routes through RouteGuardService so unauthenticated taps redirect to login cleanly.
            var decision = await _routeGuardService.InterceptNavigationAsync(route);
            var target = decision.IsAllowed ? route : decision.RedirectRoute;
            if (target is not null)
            {
                await ShellNavigationService.NavigateAsync(this, target);
            }
        }

        private async void OnLogoutMenuItemClicked(object? sender, EventArgs e) => await RequestLogoutAsync();

        internal async Task RequestLogoutAsync()
        {
            if (ShouldCancelNavigationForActiveSubmission(
                CurrentPage,
                _isRedirecting,
                _sessionService?.IsAuthenticated ?? true))
            {
                FlyoutIsPresented = false;
                return;
            }

            if (_isLogoutInProgress || _sessionService is not { IsAuthenticated: true } session)
            {
                return;
            }

            _isLogoutInProgress = true;
            try
            {
                FlyoutIsPresented = false;
                if (!await ConfirmLogoutAsync(CurrentPage ?? this) || !session.IsAuthenticated)
                {
                    return;
                }

                _isSigningOut = true;
                if (_pushNotificationService is not null)
                {
                    try
                    {
                        // Best-effort device unregistration before clearing auth credentials so the previous account
                        // stops receiving push notifications on this device (P1).
                        await _pushNotificationService.UnregisterCurrentDeviceAsync();
                    }
                    catch
                    {
                        // Never block user logout if offline or server unreachable; Backend also enforces single-owner on next login.
                    }
                }

                await session.LogoutAsync();
                await ShellNavigationService.NavigateAsync(this, AppRoutes.Explore);

                var successMsg = LocalizationResourceManager.Instance["Logout_Success"];
                await DisplayToastAsync(successMsg);
            }
            finally
            {
                _isSigningOut = false;
                _isLogoutInProgress = false;
            }
        }

        private static async Task<bool> ConfirmLogoutAsync(Page page)
        {
            try
            {
                var popup = new LogoutConfirmationPopup();
                await page.ShowPopupAsync(popup);
                return await popup.WaitForDecisionAsync();
            }
            catch
            {
                var strings = LocalizationResourceManager.Instance;
                return await page.DisplayAlertAsync(strings["Logout_Confirm_Title"], strings["Logout_Confirm_Message"],
                    strings["Logout_Confirm_Yes"], strings["Logout_Confirm_No"]);
            }
        }

        public void UpdateDesktopPaneCompactState(bool isCompact)
        {
            FlyoutHeaderExpandedPanel.IsVisible = !isCompact;
            FlyoutFooterExpandedPanel.IsVisible = !isCompact;
        }

        public static async Task DisplaySnackbarAsync(string message)
        {
            CancellationTokenSource cancellationTokenSource = new CancellationTokenSource();

            var snackbarOptions = new SnackbarOptions
            {
                BackgroundColor = Color.FromArgb("#FF3300"),
                TextColor = Colors.White,
                ActionButtonTextColor = Colors.Yellow,
                CornerRadius = new CornerRadius(0),
                Font = Font.SystemFontOfSize(18),
                ActionButtonFont = Font.SystemFontOfSize(14)
            };

            var snackbar = Snackbar.Make(message, visualOptions: snackbarOptions);

            await snackbar.Show(cancellationTokenSource.Token);
        }

        public static async Task DisplayToastAsync(string message)
        {
            // Toast is currently not working in MCT on Windows
            if (OperatingSystem.IsWindows())
                return;

            var toast = Toast.Make(message, textSize: 18);

            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await toast.Show(cts.Token);
        }
    }
}
