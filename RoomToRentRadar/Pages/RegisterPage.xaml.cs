using System;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

namespace RoomToRentRadar.Pages
{
    public partial class RegisterPage : ContentPage
    {
        public RegisterPage()
        {
            InitializeComponent();
        }

        private async void OnRegisterClicked(object? sender, EventArgs e)
        {
            ErrorLabel.IsVisible = false;

            string fullName = FullNameEntry.Text?.Trim() ?? string.Empty;
            string account = EmailOrPhoneEntry.Text?.Trim() ?? string.Empty;
            string password = PasswordEntry.Text ?? string.Empty;
            string confirmPassword = ConfirmPasswordEntry.Text ?? string.Empty;

            if (string.IsNullOrWhiteSpace(fullName))
            {
                ShowError("Vui lòng nhập họ và tên.");
                return;
            }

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

            if (password != confirmPassword)
            {
                ShowError("Mật khẩu nhập lại không khớp.");
                return;
            }

            RegisterButton.IsEnabled = false;
            try
            {
                string rawPayload = $"{account}|{fullName}|{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}|{Guid.NewGuid():N}";
                string token = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(rawPayload));

                await SecureStorage.Default.SetAsync(LoginPage.AuthTokenKey, token);
                await SecureStorage.Default.SetAsync(LoginPage.AuthUserKey, string.IsNullOrWhiteSpace(fullName) ? account : fullName);

                PasswordEntry.Text = string.Empty;
                ConfirmPasswordEntry.Text = string.Empty;

                await DisplayAlertAsync("Thành công", "Đăng ký tài khoản thành công và đã lưu token.", "OK");

                if (Navigation?.NavigationStack?.Count > 1)
                {
                    await Navigation.PopToRootAsync();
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
                RegisterButton.IsEnabled = true;
            }
        }

        private async void OnGoToLoginClicked(object? sender, EventArgs e)
        {
            if (Navigation?.NavigationStack?.Count > 1)
            {
                await Navigation.PopAsync();
            }
            else if (Navigation != null)
            {
                await Navigation.PushAsync(new LoginPage());
            }
        }

        private void ShowError(string message)
        {
            ErrorLabel.Text = message;
            ErrorLabel.IsVisible = true;
        }
    }
}