using System;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

namespace RoomToRentRadar.Pages
{
    public partial class LoginPage : ContentPage
    {
        public const string AuthTokenKey = "auth_token";
        public const string AuthUserKey = "auth_user";

        public LoginPage()
        {
            InitializeComponent();
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await RefreshTokenStatusAsync();
        }

        private async Task RefreshTokenStatusAsync()
        {
            try
            {
                string? existingToken = await SecureStorage.Default.GetAsync(AuthTokenKey);
                string? existingUser = await SecureStorage.Default.GetAsync(AuthUserKey);

                if (!string.IsNullOrWhiteSpace(existingToken))
                {
                    TokenStatusLabel.Text = $"Đang có phiên đăng nhập ({existingUser ?? "người dùng"}) • Token đã lưu an toàn.";
                    TokenStatusLabel.IsVisible = true;
                }
                else
                {
                    TokenStatusLabel.Text = string.Empty;
                    TokenStatusLabel.IsVisible = false;
                }
            }
            catch
            {
                TokenStatusLabel.IsVisible = false;
            }
        }

        private async void OnLoginClicked(object? sender, EventArgs e)
        {
            ErrorLabel.IsVisible = false;
            string account = EmailOrPhoneEntry.Text?.Trim() ?? string.Empty;
            string password = PasswordEntry.Text ?? string.Empty;

            if (string.IsNullOrWhiteSpace(account))
            {
                ShowError("Vui lòng nhập email hoặc số điện thoại.");
                return;
            }

            if (password.Length < 6)
            {
                ShowError("Mật khẩu phải có ít nhất 6 ký tự.");
                return;
            }

            LoginButton.IsEnabled = false;
            try
            {
                // Tạo token phiên đăng nhập và lưu vào SecureStorage
                string rawPayload = $"{account}|{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}|{Guid.NewGuid():N}";
                string token = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(rawPayload));

                await SecureStorage.Default.SetAsync(AuthTokenKey, token);
                await SecureStorage.Default.SetAsync(AuthUserKey, account);

                PasswordEntry.Text = string.Empty;
                await RefreshTokenStatusAsync();

                await DisplayAlertAsync("Thành công", "Đăng nhập thành công và đã lưu token bảo mật.", "OK");

                if (Navigation?.NavigationStack?.Count > 1)
                {
                    await Navigation.PopAsync();
                }
                else if (Navigation?.ModalStack?.Count > 0)
                {
                    await Navigation.PopModalAsync();
                }
            }
            catch (Exception ex)
            {
                ShowError($"Không thể lưu token vào SecureStorage: {ex.Message}");
            }
            finally
            {
                LoginButton.IsEnabled = true;
            }
        }

        private async void OnClearTokenClicked(object? sender, EventArgs e)
        {
            try
            {
                SecureStorage.Default.Remove(AuthTokenKey);
                SecureStorage.Default.Remove(AuthUserKey);
                await RefreshTokenStatusAsync();
                await DisplayAlertAsync("Thông báo", "Đã xóa token đăng nhập.", "OK");
            }
            catch (Exception ex)
            {
                ShowError($"Không thể xóa token: {ex.Message}");
            }
        }

        private async void OnGoToRegisterClicked(object? sender, EventArgs e)
        {
            var registerPage = new RegisterPage();
            if (Navigation != null)
            {
                await Navigation.PushAsync(registerPage);
            }
        }

        private void ShowError(string message)
        {
            ErrorLabel.Text = message;
            ErrorLabel.IsVisible = true;
        }
    }
}