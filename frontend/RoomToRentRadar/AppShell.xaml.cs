using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using Font = Microsoft.Maui.Font;

namespace RoomToRentRadar
{
    public partial class AppShell : Shell
    {
        public AppShell()
        {
            InitializeComponent();
            var currentTheme = Application.Current!.RequestedTheme;
            ThemeSegmentedControl.SelectedIndex = currentTheme == AppTheme.Light ? 0 : 1;

            // --- [ROUTE ZONE 1: LEAD DEV NGUYEN DANG QUANG] ---

            // --- [ROUTE ZONE 2: DEV LAM MINH HIEU] ---

            // --- [ROUTE ZONE 3: DEV PHAM THI THUY] ---

            // --- [ROUTE ZONE 4: DEV LIEU HAI NAM] ---
            // T08.2 (US08 AC2): refresh the unread badge on the menu item each time the flyout opens.
            PropertyChanged += async (_, e) =>
            {
                if (e.PropertyName == nameof(FlyoutIsPresented) && FlyoutIsPresented)
                    await RefreshAlertBadgeAsync();
            };
        }

        private async Task RefreshAlertBadgeAsync()
        {
            var alerts = Handler?.MauiContext?.Services.GetService<RoomToRentRadar.Services.Api.ApiSavedSearchAlertRepository>();
            if (alerts is null)
                return;

            try
            {
                var unread = (await alerts.GetInboxAsync()).UnreadCount;
                AlertsMenuItem.Title = unread > 0 ? $"Cảnh báo tin mới ({unread})" : "Cảnh báo tin mới";
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                AlertsMenuItem.Title = "Cảnh báo tin mới"; // signed out or offline: no badge
            }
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

        private void SfSegmentedControl_SelectionChanged(object? sender, Syncfusion.Maui.Toolkit.SegmentedControl.SelectionChangedEventArgs e)
        {
            Application.Current!.UserAppTheme = e.NewIndex == 0 ? AppTheme.Light : AppTheme.Dark;
        }
    }
}
