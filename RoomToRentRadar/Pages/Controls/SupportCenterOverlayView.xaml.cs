using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.Pages.Controls;

public partial class SupportCenterOverlayView : ContentView
{
    public SupportCenterOverlayView()
    {
        InitializeComponent();

        var services = Application.Current?.Handler?.MauiContext?.Services;
        BindingContext = services?.GetService<SupportCenterViewModel>()
            ?? new SupportCenterViewModel(new MockSupportCenterService());
    }
}

