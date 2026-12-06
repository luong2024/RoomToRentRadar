using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Shared.Services;
using RoomToRentRadar.ViewModels.Profile;

namespace RoomToRentRadar.Views.Profile;

public partial class ProfilePage : ContentPage
{
    public ProfilePage(ProfileViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        BottomNavigation.TabCommand = ShellNavigationService.CreateBottomTabCommand();
    }

    private async void OnAlertSettingsClicked(object? sender, EventArgs e)
    {
        if (Shell.Current is not null)
        {
            await ShellNavigationService.NavigateAsync(Shell.Current, AppRoutes.AlertSettings);
        }
    }

    private async void OnLogoutClicked(object? sender, EventArgs e)
    {
        if (Shell.Current is AppShell shell)
        {
            await shell.RequestLogoutAsync();
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is ProfileViewModel viewModel && viewModel.ShouldLoadOnAppearing)
        {
            await viewModel.LoadCommand.ExecuteAsync(null);
        }
    }
}
