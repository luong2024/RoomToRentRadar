using RoomToRentRadar.ViewModels.RentalConfirmations;

namespace RoomToRentRadar.Views.RentalConfirmations;

public partial class RentalInboxPage : ContentPage
{
    private readonly RentalInboxViewModel _viewModel;

    public RentalInboxPage(RentalInboxViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.Activate();
        await _viewModel.RefreshCommand.ExecuteAsync(null);
    }

    protected override void OnDisappearing()
    {
        _viewModel.Deactivate();
        base.OnDisappearing();
    }

    private async void OnSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (sender is CollectionView list && args.CurrentSelection.FirstOrDefault() is RentalInboxRow row)
        {
            list.SelectedItem = null;
            await _viewModel.OpenCommand.ExecuteAsync(row);
        }
    }
}
