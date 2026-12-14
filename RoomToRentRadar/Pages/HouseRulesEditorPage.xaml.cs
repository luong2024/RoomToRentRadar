using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class HouseRulesEditorPage : ContentPage
{
    public HouseRulesEditorPage(HouseRulesEditorPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
