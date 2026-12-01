using Microsoft.Maui.Controls;
using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class FilterBottomSheet : ContentPage
{
    public FilterBottomSheet(SearchFilterViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
