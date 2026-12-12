using System.Diagnostics;

namespace RoomToRentRadar.Features.Auth;

public partial class WelcomePage : ContentPage
{
    public const string MenuRoute = "welcome-menu";
    private const string CompletedKey = "auth_welcome_completed";

    public WelcomePage()
    {
        InitializeComponent();
        BindingContext = AuthCopy.Current;
    }

    internal static void ShowOnFirstLaunch(Shell shell)
    {
        if (!Preferences.Default.Get(CompletedKey, false))
            shell.Loaded += OnShellLoaded;

        async void OnShellLoaded(object? sender, EventArgs e)
        {
            shell.Loaded -= OnShellLoaded;
            if (shell.CurrentItem?.CurrentItem?.CurrentItem?.Route != Constants.Routes.Home)
                return;

            try
            {
                await shell.GoToAsync($"//{MenuRoute}", animate: false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                Debug.WriteLine($"[WelcomePage] Startup navigation failed: {ex.Message}");
            }
        }
    }

    private async void OnStartClicked(object? sender, EventArgs e) =>
        await ContinueAsync(AuthNavigation.MapRoute);

    private async void OnLoginClicked(object? sender, EventArgs e) =>
        await ContinueAsync("//login-menu", askAboutRent: true);

    private async Task ContinueAsync(string route, bool askAboutRent = false)
    {
        if (!StartButton.IsEnabled)
            return;

        StartButton.IsEnabled = LoginButton.IsEnabled = false;
        NavigationError.IsVisible = false;
        try
        {
            if (askAboutRent)
            {
                var needs = await RentalQuestionsPage.AskAsync(Navigation);
                if (needs is null) return;
                await Shell.Current.GoToAsync(route, new ShellNavigationQueryParameters { ["rentalNeeds"] = needs });
            }
            else
            {
                await Shell.Current.GoToAsync(route);
            }
            Preferences.Default.Set(CompletedKey, true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Debug.WriteLine($"[WelcomePage] Navigation failed: {ex.Message}");
            NavigationError.IsVisible = true;
        }
        finally
        {
            StartButton.IsEnabled = LoginButton.IsEnabled = true;
        }
    }
}
