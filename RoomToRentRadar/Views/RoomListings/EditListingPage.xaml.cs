using RoomToRentRadar.ViewModels.RoomListings;

namespace RoomToRentRadar.Views.RoomListings;

public partial class EditListingPage : ContentPage
{
    private readonly EditListingViewModel _viewModel;

    public EditListingPage(EditListingViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        _viewModel.LocationPickerHandler = initialLocation => ListingPageUiHelper.OpenLocationPickerAsync(this, initialLocation);
        _viewModel.ResultPopupHandler = (title, message, isSuccess) => ListingPageUiHelper.ShowResultPopupAsync(this, title, message, isSuccess);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = _viewModel.InitializeIfNeededAsync();
    }
}
