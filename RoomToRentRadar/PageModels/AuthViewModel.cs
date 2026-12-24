using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Services;
using Refit;

namespace RoomToRentRadar.PageModels;

public partial class AuthViewModel(IAuthApiService api, IAuthSessionService session, INavigationService navigation) : ObservableObject
{
    [ObservableProperty] private string _email = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _fullName = string.Empty;
    [ObservableProperty] private string _phone = string.Empty;
    [ObservableProperty] private string _confirmPassword = string.Empty;
    [ObservableProperty] private string _role = "Student";
    [ObservableProperty] private string _message = string.Empty;
    [ObservableProperty] private bool _isBusy;
    public IReadOnlyList<string> Roles { get; } = ["Student", "Landlord"];

    [RelayCommand] private Task LoginAsync() => AuthenticateAsync(false);
    [RelayCommand] private Task RegisterAsync() => AuthenticateAsync(true);
    [RelayCommand] private Task OpenRegisterAsync() => NavigateAsync(() => navigation.GoToAsync("register"));
    [RelayCommand] private Task BackToLoginAsync() => NavigateAsync(navigation.GoBackAsync);
    [RelayCommand] private Task ContinueAsGuestAsync() => NavigateAsync(() => navigation.GoToAsync("//main/explore-tab/rooms"));

    private async Task NavigateAsync(Func<Task> navigate)
    {
        if (IsBusy) return;
        try { await navigate(); }
        catch (Exception) { Message = "Không thể chuyển màn hình. Vui lòng thử lại."; }
    }

    private async Task AuthenticateAsync(bool register)
    {
        if (IsBusy) return;
        if (string.IsNullOrWhiteSpace(Email) || string.IsNullOrWhiteSpace(Password) || (register && string.IsNullOrWhiteSpace(FullName)))
        {
            Message = "Vui lòng nhập đầy đủ thông tin.";
            return;
        }
        if (register && Password != ConfirmPassword)
        {
            Message = "Mật khẩu xác nhận không trùng khớp.";
            return;
        }
        if (register && (FullName.Trim().Length is < 2 or > 100 || Password.Length is < 6 or > 128 || Phone.Trim().Length > 20))
        {
            Message = "Họ tên phải từ 2–100 ký tự, mật khẩu từ 6–128 ký tự và số điện thoại tối đa 20 ký tự.";
            return;
        }
        IsBusy = true;
        Message = string.Empty;
        try
        {
            var result = register
                ? await api.RegisterAsync(new RegisterRequest(Email.Trim(), Password, FullName.Trim(), Phone.Trim(), Role))
                : await api.LoginAsync(new LoginRequest(Email.Trim(), Password));
            await session.SetTokenAsync(result.AccessToken ?? result.Token ?? throw new FormatException());
            Password = string.Empty;
            ConfirmPassword = string.Empty;
            await navigation.GoToAsync("//main/explore-tab/rooms");
        }
        catch (ApiException ex)
        {
            Message = (int)ex.StatusCode switch
            {
                401 => "Thông tin đăng nhập không chính xác.",
                409 => "Tài khoản đã tồn tại.",
                400 => "Thông tin tài khoản không hợp lệ.",
                429 => "Bạn đã thử quá nhiều lần. Vui lòng thử lại sau.",
                _ => "Không thể xác thực tài khoản. Vui lòng thử lại."
            };
        }
        catch (Exception)
        {
            Message = "Không thể xác thực tài khoản. Vui lòng thử lại.";
        }
        finally { IsBusy = false; }
    }
}
