using RoomToRentRadar.ViewModels.RentalConfirmations;
using RoomToRentRadar.ViewModels.Home;

namespace RoomToRentRadar.Views.Home;

public partial class HomePage : ContentPage
{
    private readonly RentalInboxBadge? _inboxBadge;

    public HomePage(HomeViewModel viewModel, RentalInboxBadge? inboxBadge = null)
    {
        InitializeComponent();
        _inboxBadge = inboxBadge;
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_inboxBadge is not null)
            await _inboxBadge.RefreshAsync(visible => NotificationUnreadDot.IsVisible = visible);
    }

    protected override void OnDisappearing()
    {
        _inboxBadge?.Cancel();
        NotificationUnreadDot.IsVisible = false;
        base.OnDisappearing();
    }
}
