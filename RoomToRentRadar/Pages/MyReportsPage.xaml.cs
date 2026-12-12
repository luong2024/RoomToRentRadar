using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class MyReportsPage : ContentPage
{
    private readonly MyReportsPageModel _viewModel;

    public MyReportsPage(MyReportsPageModel viewModel)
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
