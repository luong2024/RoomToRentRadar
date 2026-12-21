using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Shared.Services;
using RoomToRentRadar.ViewModels.RoomListings;

namespace RoomToRentRadar.Views.RoomListings;

public partial class MyListingsPage : ContentPage
{
    private readonly MyListingsViewModel _viewModel;

    public MyListingsPage(MyListingsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        _viewModel.ConfirmUnpublishHandler = ConfirmUnpublishAsync;
        _viewModel.ConfirmPublishHandler = ConfirmPublishAsync;
        BottomNavigation.TabCommand = ShellNavigationService.CreateBottomTabCommand();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.ResetIfSessionChanged();
        _ = _viewModel.LoadCommand.ExecuteAsync(null);
    }

    private Task<bool> ConfirmUnpublishAsync(LandlordListingSummaryModel listing) =>
        DisplayAlertAsync(
            "Unpublish Listing",
            $"Hide \"{listing.Title}\" from student search? Your photos and details will be preserved.",
            "Unpublish",
            "Cancel");

    private Task<bool> ConfirmPublishAsync(LandlordListingSummaryModel listing) =>
        DisplayAlertAsync(
            "Publish Listing",
            $"Publish \"{listing.Title}\" so students can discover it on Explore?",
            "Publish",
            "Cancel");
}
