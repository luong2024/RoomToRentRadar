using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class AccountPlaceholderPage : ContentPage
{
    private readonly AccountPageModel _viewModel;

    public AccountPlaceholderPage(AccountPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.InitializeAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        if (_viewModel.IsThemeSheetOpen)
        {
            _viewModel.CloseThemeSheetCommand.Execute(null);
            return true;
        }

        if (_viewModel.IsLanguageSheetOpen)
        {
            _viewModel.CloseLanguageSheetCommand.Execute(null);
            return true;
        }

        return base.OnBackButtonPressed();
    }
}
