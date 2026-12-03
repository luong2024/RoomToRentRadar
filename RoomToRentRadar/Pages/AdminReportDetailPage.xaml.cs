using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class AdminReportDetailPage : ContentPage
{
    private readonly AdminReportDetailPageModel _viewModel;
    private bool _initialized;

    public AdminReportDetailPage(AdminReportDetailPageModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (_initialized)
        {
            return;
        }

        _initialized = true;
        try
        {
            await _viewModel.InitializeAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[AdminReportDetailPage] InitializeAsync failed: {ex.Message}");
        }
    }
}
