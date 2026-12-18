using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class AdminDashboardPage : ContentPage
{
    private readonly AdminDashboardPageModel _viewModel;
    private bool _loaded;

    public AdminDashboardPage(AdminDashboardPageModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (_loaded)
        {
            return;
        }

        _loaded = true;
        try
        {
            await _viewModel.InitializeAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[AdminDashboardPage] InitializeAsync failed: {ex.Message}");
        }
    }
}
