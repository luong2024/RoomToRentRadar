using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class AdminAuditLogsPage : ContentPage
{
    private readonly AdminAuditLogsPageModel _viewModel;
    private bool _loaded;

    public AdminAuditLogsPage(AdminAuditLogsPageModel viewModel)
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
            System.Diagnostics.Debug.WriteLine($"[AdminAuditLogsPage] InitializeAsync failed: {ex.Message}");
        }
    }
}
