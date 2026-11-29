using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class SavedSearchesPage : ContentPage
{
    private readonly SavedSearchesPageModel _viewModel;

    public SavedSearchesPage(SavedSearchesPageModel viewModel)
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
