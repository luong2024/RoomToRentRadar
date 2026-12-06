using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class MessagesPage : ContentPage
{
    private readonly MessagesPageModel _viewModel;

    public MessagesPage(MessagesPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.AppearAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.Disappear();
    }
}
