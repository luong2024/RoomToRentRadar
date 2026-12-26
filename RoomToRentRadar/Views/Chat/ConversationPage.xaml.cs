using RoomToRentRadar.ViewModels.Chat;

namespace RoomToRentRadar.Views.Chat;

public partial class ConversationPage : ContentPage
{
    private readonly ConversationViewModel _viewModel;

    public ConversationPage(ConversationViewModel viewModel)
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
