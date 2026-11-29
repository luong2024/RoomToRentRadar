namespace RoomToRentRadar.Pages;

public partial class MapPage : ContentPage
{
    private readonly PageModels.MapPageModel _viewModel;

    public MapPage(PageModels.MapPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.InitializeAsync();
    }
}
