using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class VerifyEmailPage : ContentPage
{
    public VerifyEmailPage(VerifyEmailPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is VerifyEmailPageModel vm)
        {
            vm.ResumeCooldownIfNeeded();
        }

        try
        {
            await Task.Delay(120);
            if (IsLoaded)
            {
                OtpEntry.Focus();
            }
        }
        catch (ObjectDisposedException)
        {
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (BindingContext is VerifyEmailPageModel vm)
        {
            vm.IsOtpFocused = false;
            vm.CancelCooldown();
        }
    }

    private void OnOtpEntryFocused(object? sender, FocusEventArgs e)
    {
        if (BindingContext is VerifyEmailPageModel vm)
        {
            vm.IsOtpFocused = true;
        }
    }

    private void OnOtpEntryUnfocused(object? sender, FocusEventArgs e)
    {
        if (BindingContext is VerifyEmailPageModel vm)
        {
            vm.IsOtpFocused = false;
        }
    }
}
