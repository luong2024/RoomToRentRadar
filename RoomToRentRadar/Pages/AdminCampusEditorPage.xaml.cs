using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class AdminCampusEditorPage : ContentPage
{
    private readonly AdminCampusEditorPageModel _viewModel;
    private bool _loaded;

    public AdminCampusEditorPage(AdminCampusEditorPageModel viewModel)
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
            System.Diagnostics.Debug.WriteLine($"[AdminCampusEditorPage] InitializeAsync failed: {ex.Message}");
        }
    }
}
