using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class FilterBottomSheet : ContentPage
{
    private readonly SearchFilterViewModel _viewModel;
    private readonly bool _isMobilePlatform =
        DeviceInfo.Current.Platform == DevicePlatform.Android
        || DeviceInfo.Current.Platform == DevicePlatform.iOS
        || DeviceInfo.Current.Idiom == DeviceIdiom.Phone;

    public FilterBottomSheet(SearchFilterViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
        _viewModel.ApplyResponsiveLayout(_isMobilePlatform);
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width > 0)
        {
            _viewModel.ApplyResponsiveLayout(_isMobilePlatform, width);
        }
    }
}
