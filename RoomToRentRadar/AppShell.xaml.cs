using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Services.Device.Core;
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
        private static int _routesRegistered;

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
            RegisterRoutesOnce();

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

        // MAUI Shell route table is process-global; re-registering on Android warm relaunch throws Duplicated Route.
        private static void RegisterRoutesOnce()
        {
            if (Interlocked.Exchange(ref _routesRegistered, 1) != 0)
            {
                return;
            }

            Routing.RegisterRoute(AppRoutes.Register, typeof(Pages.RegisterPage));
            Routing.RegisterRoute(AppRoutes.VerifyEmail, typeof(Pages.VerifyEmailPage));
            Routing.RegisterRoute(AppRoutes.RoleSelection, typeof(Pages.RoleSelectionPage));
            Routing.RegisterRoute(AppRoutes.GoogleCompleteRegistration, typeof(Pages.CompleteGoogleRegistrationPage));
            Routing.RegisterRoute(AppRoutes.TermsAndPrivacy, typeof(Pages.TermsAndPrivacyPage));

            AppRoutes.RegisterAll();

            Routing.RegisterRoute(AppRoutes.SearchFilters, typeof(Pages.FiltersPage));
            Routing.RegisterRoute(AppRoutes.AccountCampus, typeof(Pages.CampusPickerPage));
            Routing.RegisterRoute(AppRoutes.RoomDetail, typeof(Pages.RoomDetailPage));
            Routing.RegisterRoute("roomdetail", typeof(Pages.RoomDetailPage));
            Routing.RegisterRoute(AppRoutes.SavedSearches, typeof(Pages.SavedSearchesPage));
            Routing.RegisterRoute(AppRoutes.Notifications, typeof(Pages.NotificationsPage));
            Routing.RegisterRoute(AppRoutes.RoomGallery, typeof(Pages.RoomGalleryPage));
            Routing.RegisterRoute(AppRoutes.RoomReport, typeof(Pages.ReportListingPage));
            Routing.RegisterRoute(AppRoutes.UserReport, typeof(Pages.ReportListingPage));
            Routing.RegisterRoute(AppRoutes.MyReports, typeof(Pages.MyReportsPage));
            Routing.RegisterRoute(AppRoutes.AdminReport, typeof(Pages.AdminReportDetailPage));
            Routing.RegisterRoute(AppRoutes.AdminUser, typeof(Pages.AdminUserDetailPage));
            Routing.RegisterRoute(AppRoutes.AdminDashboard, typeof(Pages.AdminDashboardPage));
            Routing.RegisterRoute(AppRoutes.AdminCampuses, typeof(Pages.AdminCampusEditorPage));
            Routing.RegisterRoute(AppRoutes.AdminAuditLogs, typeof(Pages.AdminAuditLogsPage));
            Routing.RegisterRoute(AppRoutes.Compare, typeof(Pages.ComparePage));
            Routing.RegisterRoute(AppRoutes.ChatConversation, typeof(Pages.ChatConversationPage));
            Routing.RegisterRoute(AppRoutes.ListingEditor, typeof(Pages.ListingEditorPage));
            Routing.RegisterRoute(AppRoutes.HouseRulesEditor, typeof(Pages.HouseRulesEditorPage));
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
            var isDark = Microsoft.Maui.Controls.Application.Current?.RequestedTheme == AppTheme.Dark;
            var visual = SnackbarVisualConfig.Resolve(isDark, LookupResourceHex);

            var snackbarOptions = new SnackbarOptions
            {
                BackgroundColor = Color.FromArgb(visual.BackgroundHex),
                TextColor = Color.FromArgb(visual.TextHex),
                ActionButtonTextColor = Color.FromArgb(visual.ActionTextHex),
                CornerRadius = new CornerRadius(visual.CornerRadius),
                Font = Font.SystemFontOfSize(15),
                ActionButtonFont = Font.SystemFontOfSize(14)
            };

            var snackbar = Snackbar.Make(message, visualOptions: snackbarOptions);
            await snackbar.Show(cancellationTokenSource.Token);
        }

        private static string? LookupResourceHex(string key)
        {
            var resources = Microsoft.Maui.Controls.Application.Current?.Resources;
            if (resources is not null && resources.TryGetValue(key, out var value) && value is Color color)
            {
                return color.ToHex();
            }

            return null;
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
