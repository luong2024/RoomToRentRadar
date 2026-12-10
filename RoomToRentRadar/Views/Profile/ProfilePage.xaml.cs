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

    private async void OnLogoutClicked(object? sender, EventArgs e)
    {
        if (Shell.Current is AppShell shell)
        {
            await shell.RequestLogoutAsync();
        }
    }

    private async void OnRentalHistoryClicked(object? sender, EventArgs e)
    {
        if (Shell.Current is { } shell)
            await ShellNavigationService.NavigateAsync(shell, AppRoutes.RentalConfirmationHistory);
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
