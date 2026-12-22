using RoomToRentRadar.Shared.Services;
using RoomToRentRadar.ViewModels.Moderation;

namespace RoomToRentRadar.Views.Moderation;

public partial class AdminModerationPage : ContentPage
{
    private readonly AdminModerationViewModel _viewModel;

    public AdminModerationPage(AdminModerationViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        BottomNavigation.TabCommand = ShellNavigationService.CreateBottomTabCommand();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.ResetIfSessionChanged();
        _ = _viewModel.LoadActiveSectionCommand.ExecuteAsync(null);
    }
}
