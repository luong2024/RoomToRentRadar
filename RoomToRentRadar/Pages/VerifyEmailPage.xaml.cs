using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class VerifyEmailPage : ContentPage
{
    public VerifyEmailPage(VerifyEmailPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (BindingContext is VerifyEmailPageModel vm)
        {
            vm.CancelCooldown();
        }
    }

    private void OnOtpGridTapped(object? sender, TappedEventArgs e)
    {
        OtpEntry.Focus();
    }
}
