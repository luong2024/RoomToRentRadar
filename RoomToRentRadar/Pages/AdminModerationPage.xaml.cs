using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class AdminModerationPage : ContentPage
{
    private readonly AdminModerationPageModel _viewModel;
    private bool _initialized;

    public AdminModerationPage(AdminModerationPageModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        try
        {
            if (!_initialized)
            {
                _initialized = true;
                await _viewModel.InitializeAsync();
            }
            else
            {
                await _viewModel.RefreshCommand.ExecuteAsync(null);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[AdminModerationPage] OnAppearing failed: {ex.Message}");
        }
    }
}
