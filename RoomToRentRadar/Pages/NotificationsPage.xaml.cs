using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class NotificationsPage : ContentPage
{
    private readonly NotificationsPageModel _viewModel;

    public NotificationsPage(NotificationsPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.AppearAsync();
    }
}
