using RoomToRentRadar.ViewModels;

namespace RoomToRentRadar.Views;

public partial class ChatInboxPage : ContentPage
{
    private readonly ChatInboxViewModel _viewModel;

    public ChatInboxPage(ChatInboxViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_viewModel.LoadCommand.CanExecute(null))
        {
            _viewModel.LoadCommand.Execute(null);
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.OnDisappearing();
    }
}
