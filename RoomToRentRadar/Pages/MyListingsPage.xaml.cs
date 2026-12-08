using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class MyListingsPage : ContentPage
{
    private readonly MyListingsPageModel _viewModel;

    public MyListingsPage(MyListingsPageModel viewModel)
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
