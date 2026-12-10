using RoomToRentRadar.ViewModels.RentalConfirmations;

namespace RoomToRentRadar.Views.RentalConfirmations;

public partial class RentalConfirmationHistoryPage : ContentPage
{
    private readonly RentalConfirmationHistoryViewModel viewModel;

    public RentalConfirmationHistoryPage(RentalConfirmationHistoryViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        viewModel.Activate();
        await viewModel.RefreshCommand.ExecuteAsync(null);
    }

    protected override void OnDisappearing()
    {
        viewModel.Deactivate();
        base.OnDisappearing();
    }

    private async void OnSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is not CollectionView list || args.CurrentSelection.FirstOrDefault() is not RentalHistoryItem item)
            return;
        list.SelectedItem = null;
        if (viewModel.OpenCommand.CanExecute(item))
            await viewModel.OpenCommand.ExecuteAsync(item);
    }
}
