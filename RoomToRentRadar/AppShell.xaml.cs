using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;
using Font = Microsoft.Maui.Font;

namespace RoomToRentRadar
{
    public partial class AppShell : Shell
    {
        private readonly ISessionStore? _sessionStore;
        private readonly IAppSession? _appSession;
        private readonly IPushRegistrationCoordinator? _pushRegistrationCoordinator;
        private readonly INotificationBadgeService? _notificationBadgeService;
        private readonly IPendingOperationReplayer? _pendingOperationReplayer;
        private static readonly object PendingDeepLinkLock = new();
        private static string? _pendingDeepLinkRoute;

        public static void SetPendingDeepLink(string? route)
        {
            if (string.IsNullOrWhiteSpace(route))
            {
                return;
            }

            lock (PendingDeepLinkLock)
            {
                _pendingDeepLinkRoute = route.Trim();
            }
        }

        private static string? TakePendingDeepLink()
        {
            lock (PendingDeepLinkLock)
            {
                var route = _pendingDeepLinkRoute;
                _pendingDeepLinkRoute = null;
                return route;
            }
        }

        public AppShell(
            ISessionStore? sessionStore = null,
            IAppSession? appSession = null,
            IPushRegistrationCoordinator? pushRegistrationCoordinator = null,
            INotificationBadgeService? notificationBadgeService = null,
            IFavouriteCoordinator? favouriteCoordinator = null,
            IPendingOperationReplayer? pendingOperationReplayer = null)
        {
            _sessionStore = sessionStore;
            // AppShell is created manually by App.CreateWindow, so fall back to platform DI (T00.15).
            var services = IPlatformApplication.Current?.Services;
            _appSession = appSession ?? services?.GetService<IAppSession>();
            _pushRegistrationCoordinator = pushRegistrationCoordinator ?? services?.GetService<IPushRegistrationCoordinator>();
            _notificationBadgeService = notificationBadgeService ?? services?.GetService<INotificationBadgeService>();
            // Ensure FavouriteCoordinator subscribes to AppSession.RoleChanged before initial session refresh.
            _ = favouriteCoordinator ?? services?.GetService<IFavouriteCoordinator>();
            _pendingOperationReplayer = pendingOperationReplayer ?? services?.GetService<IPendingOperationReplayer>();
            InitializeComponent();

            // Register modal/push routes
            Routing.RegisterRoute(AppRoutes.Register, typeof(Pages.RegisterPage));
            Routing.RegisterRoute(AppRoutes.VerifyEmail, typeof(Pages.VerifyEmailPage));
            Routing.RegisterRoute(AppRoutes.RoleSelection, typeof(Pages.RoleSelectionPage));
            Routing.RegisterRoute(AppRoutes.GoogleCompleteRegistration, typeof(Pages.CompleteGoogleRegistrationPage));
            Routing.RegisterRoute(AppRoutes.TermsAndPrivacy, typeof(Pages.TermsAndPrivacyPage));

            // Register the 12 shared placeholder detail routes (T00.15 P4).
            AppRoutes.RegisterAll();

            // Register real FiltersPage (US04 / T04.2); RegisterAll() skips its placeholder route.
            Routing.RegisterRoute(AppRoutes.SearchFilters, typeof(Pages.FiltersPage));

            // Register real CampusPickerPage (US01 / T13.4, SCR-ACC-02)
            Routing.RegisterRoute(AppRoutes.AccountCampus, typeof(Pages.CampusPickerPage));

            // Register real RoomDetailPage (US02 / T02.2)
            Routing.RegisterRoute(AppRoutes.RoomDetail, typeof(Pages.RoomDetailPage));
            Routing.RegisterRoute("roomdetail", typeof(Pages.RoomDetailPage));

            // Register real SavedSearchesPage (US07 / T07.1, SCR-SAVED-01)
            Routing.RegisterRoute(AppRoutes.SavedSearches, typeof(Pages.SavedSearchesPage));

            // Register real NotificationsPage (US07 / T07.3, SCR-NOTI-01)
            Routing.RegisterRoute(AppRoutes.Notifications, typeof(Pages.NotificationsPage));

            // Register real RoomGalleryPage (US03 / T03.2)
            Routing.RegisterRoute(AppRoutes.RoomGallery, typeof(Pages.RoomGalleryPage));

            // Register real ReportListingPage (US12 / T12.2, SCR-ROOM-04; US18 / T18.2 user mode)
            Routing.RegisterRoute(AppRoutes.RoomReport, typeof(Pages.ReportListingPage));
            Routing.RegisterRoute(AppRoutes.UserReport, typeof(Pages.ReportListingPage));

            // Register real MyReportsPage (US18 / T18.3, SCR-ACC-04)
            Routing.RegisterRoute(AppRoutes.MyReports, typeof(Pages.MyReportsPage));

            // Register real AdminReportDetailPage (US12 / T12.3, SCR-ADM-03)
            Routing.RegisterRoute(AppRoutes.AdminReport, typeof(Pages.AdminReportDetailPage));

            // Register real AdminUserDetailPage (US19 / T19.2, UC-45)
            Routing.RegisterRoute(AppRoutes.AdminUser, typeof(Pages.AdminUserDetailPage));

            // Register US21 / T21.2 Admin Dashboard, Campus Editor & Audit Logs Viewer
            Routing.RegisterRoute(AppRoutes.AdminDashboard, typeof(Pages.AdminDashboardPage));
            Routing.RegisterRoute(AppRoutes.AdminCampuses, typeof(Pages.AdminCampusEditorPage));
            Routing.RegisterRoute(AppRoutes.AdminAuditLogs, typeof(Pages.AdminAuditLogsPage));

            // Register real ComparePage (US10 / T10.1, SCR-CMP-01)
            Routing.RegisterRoute(AppRoutes.Compare, typeof(Pages.ComparePage));

            // Register real ChatConversationPage (US14 / T14.2, SCR-CHAT-02)
            Routing.RegisterRoute(AppRoutes.ChatConversation, typeof(Pages.ChatConversationPage));

            // Register real ListingEditorPage (US08 / T08.1, SCR-LL-02)
            Routing.RegisterRoute(AppRoutes.ListingEditor, typeof(Pages.ListingEditorPage));

            // Register real HouseRulesEditorPage (US11 / T11.2, SCR-LL-03)
            Routing.RegisterRoute(AppRoutes.HouseRulesEditor, typeof(Pages.HouseRulesEditorPage));

            if (_appSession != null)
            {
                _appSession.SessionEnded += OnSessionEnded;
            }

#if !DEBUG
            // Hide UI Design System Catalog in production Release builds (M5)
            if (UiCatalogContent != null && Items.Contains(UiCatalogContent))
            {
                Items.Remove(UiCatalogContent);
            }
#endif

            Loaded += OnAppShellLoaded;
        }

        private async void OnAppShellLoaded(object? sender, EventArgs e)
        {
            Loaded -= OnAppShellLoaded;
            await CheckInitialSessionAsync();
        }

        private void OnSessionEnded(object? sender, EventArgs e)
        {
            // SessionExpired fires from the thread pool; UI state updates and navigation must run on the UI thread (T00.15 AC-2).
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                _notificationBadgeService?.Clear();
                await GoToAsync("//" + AppRoutes.Explore);
            });
        }

        private async Task CheckInitialSessionAsync()
        {
            if (_sessionStore == null) return;

            try
            {
                if (_appSession != null)
                {
                    await _appSession.RefreshAsync();
                }

                // App starts at //explore (Explore) by default to support Guest Browsing (docs/ui-ux-spec.md §1 Principle 7).
                // If the user already has a valid token, we stay on //explore.
                // If on login route with a valid token, redirect to //explore.
                bool hasValid = await _sessionStore.HasValidTokenAsync();
                if (hasValid)
                {
                    if (_pushRegistrationCoordinator != null)
                    {
                        _ = _pushRegistrationCoordinator.SyncOnSignedInAsync();
                    }

                    if (_notificationBadgeService != null)
                    {
                        _ = _notificationBadgeService.RefreshUnreadCountAsync();
                    }

                    if (_pendingOperationReplayer != null)
                    {
                        _ = _pendingOperationReplayer.ReplayPendingAsync();
                    }

                    if (CurrentState?.Location?.ToString()?.Contains("login") == true)
                    {
                        await GoToAsync("//" + AppRoutes.Explore);
                    }
                }

                var pendingDeepLink = TakePendingDeepLink();
                var resolvedDeepLink = PushDeepLinkMapper.ResolvePendingRouteForSession(pendingDeepLink, hasValid);
                if (!string.IsNullOrWhiteSpace(resolvedDeepLink))
                {
                    await GoToAsync(resolvedDeepLink);
                }
            }
            catch
            {
                // Silently keep current route
            }
        }

        public static async Task DisplaySnackbarAsync(string message)
        {
            var cancellationTokenSource = new CancellationTokenSource();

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
            if (OperatingSystem.IsWindows())
                return;

            var toast = Toast.Make(message, textSize: 18);
            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await toast.Show(cts.Token);
        }
    }
}
