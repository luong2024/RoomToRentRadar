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
using RoomToRentRadar.Views.Deposits;
using RoomToRentRadar.Views.Moderation;
using RoomToRentRadar.Views.Profile;
using RoomToRentRadar.Views.Chat;
using RoomToRentRadar.Views.RentalConfirmations;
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
        private Task? _activeSignInPushRegistrationTask;
        private bool _isRedirecting;
        private bool _isLogoutInProgress;
        private volatile bool _isSigningOut;
        private readonly ChatBubble? _chatBubble;
        private Grid? _chatBubbleHost;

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
            Routing.RegisterRoute(AppRoutes.ManageRoomMedia, typeof(RoomToRentRadar.Views.RoomGallery.ManageRoomMediaPage));
            Routing.RegisterRoute(AppRoutes.RoomComparison, typeof(RoomToRentRadar.Views.RoomDetails.RoomComparisonPage));
            Routing.RegisterRoute(AppRoutes.RoomDetails, typeof(RoomDetailsPage));
            Routing.RegisterRoute(AppRoutes.InspectionChecklist, typeof(Views.InspectionChecklists.InspectionChecklistPage));
            RegisterRentalConfirmationRoutes();
            RegisterDepositPaymentRoutes();
            Routing.RegisterRoute(AppRoutes.CreateListing, typeof(CreateListingPage));
            Routing.RegisterRoute(AppRoutes.AlertSettings, typeof(RoomToRentRadar.Views.Notifications.AlertSettingsPage));
            Routing.RegisterRoute(AppRoutes.MyListings, typeof(MyListingsPage));
            Routing.RegisterRoute(AppRoutes.EditListing, typeof(EditListingPage));
            Routing.RegisterRoute(AppRoutes.ListingLocationPicker, typeof(ListingLocationPickerPage));
            Routing.RegisterRoute(AppRoutes.AdminModeration, typeof(AdminModerationPage));
            Routing.RegisterRoute(AppRoutes.Conversation, typeof(ConversationPage));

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
            ChatBubble chatBubble,
            IPushNotificationService? pushNotificationService = null)
        {
            LocalizationResourceManager.Instance.SetCulture(new CultureInfo("en"));
            InitializeComponent();
            _sessionService = sessionService;
            _routeGuardService = routeGuardService;
            _pushNotificationService = pushNotificationService;
            UpdateAuthVisibility();

            _chatBubble = chatBubble;
            RoomListingsShellContent.Content = roomListingsPage;
            AuthShellContent.Content = authPage;
            ProfileShellContent.Content = profilePage;

            Routing.RegisterRoute(AppRoutes.RoomDetail, typeof(RoomToRentRadar.Views.RoomDetails.RoomDetailPage));
            Routing.RegisterRoute(AppRoutes.PhotoViewer, typeof(RoomToRentRadar.Views.RoomGallery.PhotoGalleryViewerPage));
            Routing.RegisterRoute(AppRoutes.PanoramaViewer, typeof(RoomToRentRadar.Views.RoomGallery.Panorama360ViewerPage));
            Routing.RegisterRoute(AppRoutes.ManageRoomMedia, typeof(RoomToRentRadar.Views.RoomGallery.ManageRoomMediaPage));
            Routing.RegisterRoute(AppRoutes.RoomComparison, typeof(RoomToRentRadar.Views.RoomDetails.RoomComparisonPage));
            Routing.RegisterRoute(AppRoutes.RoomDetails, typeof(RoomDetailsPage));
            Routing.RegisterRoute(AppRoutes.InspectionChecklist, typeof(Views.InspectionChecklists.InspectionChecklistPage));
            RegisterRentalConfirmationRoutes();
            RegisterDepositPaymentRoutes();
            Routing.RegisterRoute(AppRoutes.CreateListing, typeof(CreateListingPage));
            Routing.RegisterRoute(AppRoutes.AlertSettings, typeof(RoomToRentRadar.Views.Notifications.AlertSettingsPage));
            Routing.RegisterRoute(AppRoutes.MyListings, typeof(MyListingsPage));
            Routing.RegisterRoute(AppRoutes.EditListing, typeof(EditListingPage));
            Routing.RegisterRoute(AppRoutes.ListingLocationPicker, typeof(ListingLocationPickerPage));
            Routing.RegisterRoute(AppRoutes.AdminModeration, typeof(AdminModerationPage));
            Routing.RegisterRoute(AppRoutes.Conversation, typeof(ConversationPage));

            if (_sessionService != null)
            {
                _sessionService.CurrentUserChanged += OnCurrentUserChanged;
            }
            UpdateAuthVisibility();
        }

        protected override void OnNavigated(ShellNavigatedEventArgs args)
        {
            base.OnNavigated(args);
            UpdateChatBubble();
        }

        protected override bool OnBackButtonPressed()
        {
            if (Navigation.ModalStack.Count == 0 && _chatBubble?.IsOpen == true)
            {
                _ = _chatBubble.CloseAsync();
                return true;
            }

            return base.OnBackButtonPressed();
        }

        internal async Task<bool> TryOpenChatAsync(string? conversationId)
        {
            UpdateChatBubble();
            if (_chatBubble is null || _chatBubbleHost is null)
            {
                return false;
            }

            FlyoutIsPresented = false;
            await _chatBubble.ShowAsync(conversationId);
            return true;
        }

        private async void OnOpenMessagesClicked(object? sender, EventArgs args) =>
            await TryOpenChatAsync(null);

        private void UpdateChatBubble()
        {
            var user = _sessionService?.CurrentUser;
            var canUseChat = user?.CanUseChat == true;
            Shell.SetFlyoutItemIsVisible(OpenMessagesMenuItem, canUseChat);
            if (_chatBubble is null)
            {
                return;
            }

            _chatBubble.SetUser(canUseChat ? user!.Id : null);
            if (canUseChat && !_isLogoutInProgress && Navigation.ModalStack.Count == 0 &&
                CurrentPage is ContentPage page && page is not ConversationPage &&
                page is not ConversationsPage && page.Content is { } content)
            {
                if (ReferenceEquals(page.Content, _chatBubbleHost))
                {
                    return;
                }

                _chatBubbleHost?.Remove(_chatBubble);
                if (content is not ChatBubbleHost host)
                {
                    page.Content = null;
                    host = new ChatBubbleHost();
                    host.Add(content);
                    page.Content = host;
                }

                _chatBubbleHost = host;
                host.Add(_chatBubble);
                return;
            }

            _chatBubbleHost?.Remove(_chatBubble);
            _chatBubbleHost = null;
            _ = _chatBubble.CloseAsync();
        }

        private sealed class ChatBubbleHost : Grid
        {
        }

        private static void RegisterRentalConfirmationRoutes()
        {
            Routing.RegisterRoute(AppRoutes.RentalInbox, typeof(RentalInboxPage));
            Routing.RegisterRoute(AppRoutes.RentalReviewDetail, typeof(RentalReviewDetailPage));
            Routing.RegisterRoute(AppRoutes.RentalConfirmationForm, typeof(RentalConfirmationFormPage));
            Routing.RegisterRoute(AppRoutes.RentalConfirmationHistory, typeof(RentalConfirmationHistoryPage));
            Routing.RegisterRoute(AppRoutes.RentalConfirmationDetail, typeof(RentalConfirmationDetailPage));
        }

        private void RegisterDepositPaymentRoutes()
        {
            Routing.RegisterRoute(AppRoutes.DepositCheckout, typeof(DepositCheckoutPage));
            Routing.RegisterRoute(AppRoutes.DepositPaymentResult, typeof(DepositPaymentResultPage));
            Routing.RegisterRoute(AppRoutes.DepositHistory, typeof(DepositHistoryPage));
            Routing.RegisterRoute(AppRoutes.DepositNotifications, typeof(DepositNotificationsPage));

            var notificationsMenu = new MenuItem();
            notificationsMenu.SetBinding(MenuItem.TextProperty, new Binding(
                "[Deposit_NotificationsTitle]", source: LocalizationResourceManager.Instance));
            ShellItem notificationsItem = notificationsMenu;

            var historyMenu = new MenuItem();
            historyMenu.SetBinding(MenuItem.TextProperty, new Binding(
                "[Deposit_HistoryTitle]", source: LocalizationResourceManager.Instance));
            ShellItem historyItem = historyMenu;

            void UpdateVisibility()
            {
                var visible = _sessionService?.IsAuthenticated == true &&
                    _routeGuardService?.EvaluateRouteAccess(AppRoutes.DepositHistory, _sessionService.CurrentUser)
                        == RouteAccessStatus.Allowed;
                Shell.SetFlyoutItemIsVisible(historyItem, visible);
                Shell.SetFlyoutItemIsVisible(notificationsItem, _sessionService?.IsAuthenticated == true &&
                    _routeGuardService?.EvaluateRouteAccess(AppRoutes.DepositNotifications, _sessionService.CurrentUser)
                        == RouteAccessStatus.Allowed);
            }

            UpdateVisibility();
            Items.Add(historyItem);
            Items.Add(notificationsItem);
            notificationsMenu.Clicked += async (_, _) =>
            {
                FlyoutIsPresented = false;
                if (CurrentPage is not DepositNotificationsPage)
                {
                    await NavigateProtectedTabAsync(AppRoutes.DepositNotifications);
                }
            };
            if (_sessionService is { } session)
            {
                session.CurrentUserChanged += (_, _) => Dispatcher.Dispatch(UpdateVisibility);
            }

            historyMenu.Clicked += async (_, _) =>
            {
                if (CurrentPage is not DepositHistoryPage)
                {
                    FlyoutIsPresented = false;
                    await NavigateProtectedTabAsync(AppRoutes.DepositHistory);
                }
            };
        }

        protected override async void OnNavigating(ShellNavigatingEventArgs args)
        {
            base.OnNavigating(args);

            var targetUri = args.Target?.Location?.OriginalString;
            if (ShouldCancelNavigationForActiveSubmission(
                CurrentPage,
                _isRedirecting,
                _sessionService?.IsAuthenticated ?? true,
                targetUri))
            {
                args.Cancel();
                return;
            }

            if (_isRedirecting || _routeGuardService == null || _sessionService == null
                || args.Source == ShellNavigationSource.Pop || args.Source == ShellNavigationSource.PopToRoot)
            {
                return;
            }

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
            if (MainThread.IsMainThread)
            {
                UpdateAuthVisibility();
            }

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                UpdateAuthVisibility();

                if (user != null)
                {
                    if (!wasSigningOut && !_isSigningOut && !_isLogoutInProgress && _pushNotificationService is not null)
                    {
                        _activeSignInPushRegistrationTask = Task.Run(async () =>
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

        internal static bool ShouldRedirectRestoredAdminOnStartup(AuthUser? user) =>
            user is not null &&
            string.Equals(user.Role, UserRoleConstants.Admin, StringComparison.OrdinalIgnoreCase);

        internal static bool ShouldRedirectRestoredAdminFromRoute(AuthUser? user, string? currentLocation) =>
            ShouldRedirectRestoredAdminOnStartup(user) && IsInitialDefaultRoute(currentLocation);

        internal static bool IsInitialDefaultRoute(string? currentLocation)
        {
            if (string.IsNullOrWhiteSpace(currentLocation))
            {
                return false;
            }

            var trimmed = currentLocation.Trim();
            var queryIndex = trimmed.IndexOf('?');
            var queryPart = queryIndex >= 0 ? trimmed[(queryIndex + 1)..] : string.Empty;
            var pathPart = queryIndex >= 0 ? trimmed[..queryIndex] : trimmed;

            var hashIndex = pathPart.IndexOf('#');
            if (hashIndex >= 0)
            {
                pathPart = pathPart[..hashIndex];
            }

            if (!string.IsNullOrEmpty(queryPart))
            {
                var queryHashIndex = queryPart.IndexOf('#');
                if (queryHashIndex >= 0)
                {
                    queryPart = queryPart[..queryHashIndex];
                }

                if (queryPart.Contains($"{AppRoutes.RoomListingsTabQueryKey}={AppRoutes.FavoritesTab}", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            var segments = pathPart.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0 ||
                !string.Equals(segments[^1], AppRoutes.RoomListings, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            for (var i = 0; i < segments.Length - 1; i++)
            {
                if (!segments[i].StartsWith("IMPL_", StringComparison.OrdinalIgnoreCase) &&
                    !segments[i].StartsWith("D_FAULT_", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        internal async Task RedirectRestoredAdminFromDefaultRouteAsync(AuthUser? user)
        {
            UpdateAuthVisibility();

            if (_isRedirecting ||
                Shell.Current is null ||
                Navigation?.NavigationStack is { Count: > 1 } ||
                !ShouldRedirectRestoredAdminFromRoute(user, CurrentState?.Location?.OriginalString))
            {
                return;
            }

            try
            {
                _isRedirecting = true;
                await ShellNavigationService.NavigateAsync(this, $"//{AppRoutes.AdminModerationShell}");
            }
            catch
            {
                // Suppress navigation transition race errors during cold start
            }
            finally
            {
                _isRedirecting = false;
            }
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
            bool isAuthenticated,
            string? targetRoute = null)
        {
            var guard = currentPage?.BindingContext as ISubmissionNavigationGuard;
            return ShouldCancelNavigationForActiveSubmission(guard, isRedirecting, isAuthenticated, targetRoute);
        }

        internal static bool ShouldCancelNavigationForActiveSubmission(
            ISubmissionNavigationGuard? guard,
            bool isRedirecting,
            bool isAuthenticated,
            string? targetRoute = null)
        {
            if (isRedirecting || !isAuthenticated || guard is null)
            {
                return false;
            }

            return guard.ShouldBlockNavigation(targetRoute);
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
            UpdateChatBubble();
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

            if (ViewingAppointmentsShellContent != null)
            {
                var role = _sessionService?.CurrentUser?.Role;
                var canAccessViewings = _sessionService?.IsAuthenticated == true &&
                    (string.Equals(role, "STUDENT", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(role, "LANDLORD", StringComparison.OrdinalIgnoreCase));
                ViewingAppointmentsShellContent.IsVisible = canAccessViewings;
                Shell.SetFlyoutItemIsVisible(ViewingAppointmentsShellContent, canAccessViewings);
            }

            if (AdminModerationShellContent != null)
            {
                var canAccessAdminModeration = _routeGuardService != null &&
                    _routeGuardService.EvaluateRouteAccess(AppRoutes.AdminModeration, _sessionService?.CurrentUser) == RouteAccessStatus.Allowed;
                AdminModerationShellContent.IsVisible = canAccessAdminModeration;
                Shell.SetFlyoutItemIsVisible(AdminModerationShellContent, canAccessAdminModeration);
            }
        }

        internal Task OpenAccountAsync() =>
            NavigateProtectedTabAsync($"//{AppRoutes.Profile}");

        internal Task OpenManageRoomsAsync() =>
            NavigateProtectedTabAsync("//my-listings");

        internal Task OpenAdminModerationAsync() =>
            NavigateProtectedTabAsync($"//{AppRoutes.AdminModerationShell}");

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
            UpdateChatBubble();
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

                if (_activeSignInPushRegistrationTask is { } signInPushTask)
                {
                    try
                    {
                        await signInPushTask;
                    }
                    catch
                    {
                        // Sign-in registration was cancelled or failed; continue logout cleanly.
                    }
                    finally
                    {
                        _activeSignInPushRegistrationTask = null;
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
                UpdateChatBubble();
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
