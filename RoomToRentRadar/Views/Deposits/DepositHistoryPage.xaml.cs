using RoomToRentRadar.ViewModels.Deposits;

namespace RoomToRentRadar.Views.Deposits;

public partial class DepositHistoryPage : ContentPage
{
    private readonly DepositHistoryViewModel _viewModel;

    public DepositHistoryPage(DepositHistoryViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.Activate();
        await _viewModel.RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        _viewModel.Deactivate();
        base.OnDisappearing();
    }

    private async void OnSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is CollectionView view && args.CurrentSelection.FirstOrDefault() is DepositHistoryItem item)
        {
            view.SelectedItem = null;
            if (_viewModel.OpenCommand.CanExecute(item))
            {
                await _viewModel.OpenCommand.ExecuteAsync(item);
            }
        }
    }
}
