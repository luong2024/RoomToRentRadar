using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RoomToRentRadar.Features.Auth;

public partial class AuthPageModel
{
    [ObservableProperty]
    public partial string? GoogleFeedback { get; set; }

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task ContinueWithGoogleAsync()
    {
        GoogleFeedback = null;
#if ANDROID
        var linking = _authService.IsSignedIn;
        IsBusy = true;
        try
        {
            if (linking && !await Shell.Current.DisplayAlertAsync(
                "Liên kết tài khoản Google",
                "Dùng tài khoản Google bạn chọn để đăng nhập RoomToRentRadar ở những lần sau?",
                "Liên kết", "Hủy"))
                return;

            var challenge = await _googleAuth.StartGoogleAsync(linking);
            if (challenge is null)
            {
                GoogleFeedback = _authFeedback.LastErrorMessage ?? Copy.GoogleUnavailable;
                return;
            }

            var token = await GoogleCredentialPicker.PickAsync(challenge.ClientId, challenge.Nonce);
            if (string.IsNullOrWhiteSpace(token))
                return;

            if (!await _googleAuth.CompleteGoogleAsync(token, linking))
            {
                GoogleFeedback = _authFeedback.LastErrorMessage ?? Copy.GoogleUnavailable;
                return;
            }

            if (linking)
                GoogleFeedback = "Đã liên kết tài khoản Google.";
            else
                await Shell.Current.GoToAsync(AuthNavigation.MapRoute);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or Java.Lang.Exception)
        {
            GoogleFeedback = "Chưa lấy được tài khoản Google. Hãy thử lại.";
        }
        finally
        {
            IsBusy = false;
        }
#else
        await Task.CompletedTask;
        GoogleFeedback = Copy.Pick("Đăng nhập Google đang hỗ trợ bản Android.",
            "Google sign-in is currently available on Android.");
#endif
    }
}
