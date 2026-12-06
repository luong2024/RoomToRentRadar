using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class ListingEditorPage : ContentPage
{
    private readonly ListingEditorPageModel _viewModel;

    public ListingEditorPage(ListingEditorPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        Unloaded += (_, _) => _viewModel.Dispose();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.ResumeCultureUpdates();
        await _viewModel.InitializeAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.PauseCultureUpdates();
        _ = _viewModel.SaveDraftAsync();
    }
}
