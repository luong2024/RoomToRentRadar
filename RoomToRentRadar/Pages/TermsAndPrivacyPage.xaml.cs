using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class TermsAndPrivacyPage : ContentPage
{
    private readonly TermsAndPrivacyPageModel _viewModel;

    public TermsAndPrivacyPage(TermsAndPrivacyPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _viewModel.OnDisappearing();
    }
}
