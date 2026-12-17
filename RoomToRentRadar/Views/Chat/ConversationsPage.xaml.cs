using RoomToRentRadar.ViewModels.Chat;

namespace RoomToRentRadar.Views.Chat;

public partial class ConversationsPage : ContentPage
{
    private readonly ConversationsViewModel _viewModel;

    public ConversationsPage(ConversationsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.ActivateAsync();
    }

    protected override async void OnDisappearing()
    {
        await _viewModel.DeactivateAsync();
        base.OnDisappearing();
    }
}
