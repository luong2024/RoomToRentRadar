using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Services;
using Refit;

namespace RoomToRentRadar.PageModels;

public partial class AuthViewModel(IAuthApiService api, IAuthSessionService session, INavigationService navigation) : ObservableObject
{
    [ObservableProperty] private string _email = string.Empty;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private string _role = "Student";
    [ObservableProperty] private string _message = string.Empty;
    [ObservableProperty] private bool _isBusy;
    public IReadOnlyList<string> Roles { get; } = ["Student", "Landlord"];

    [RelayCommand] private Task LoginAsync() => AuthenticateAsync(false);
    [RelayCommand] private Task RegisterAsync() => AuthenticateAsync(true);
    [RelayCommand] private Task OpenRegisterAsync() => navigation.GoToAsync("register");

    private async Task AuthenticateAsync(bool register)
    {
        if (IsBusy) return;
        if (string.IsNullOrWhiteSpace(Email) || string.IsNullOrWhiteSpace(Password) || (register && string.IsNullOrWhiteSpace(DisplayName)))
        {
            Message = "Vui lòng nhập đầy đủ thông tin.";
            return;
        }
        IsBusy = true;
        Message = string.Empty;
        try
        {
            var result = register
                ? await api.RegisterAsync(new RegisterRequest(Email.Trim(), Password, DisplayName.Trim(), Role))
                : await api.LoginAsync(new LoginRequest(Email.Trim(), Password));
            await session.SetTokenAsync(result.AccessToken ?? result.Token ?? throw new FormatException());
            Password = string.Empty;
            await navigation.GoToAsync("//main/explore-tab/rooms");
        }
        catch (ApiException ex)
        {
            Message = (int)ex.StatusCode switch
            {
                401 => "Thông tin đăng nhập không chính xác.",
                409 => "Tài khoản đã tồn tại.",
                400 => "Thông tin tài khoản không hợp lệ.",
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
