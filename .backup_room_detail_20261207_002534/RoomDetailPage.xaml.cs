using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.Communication;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;
using RoomToRentRadar.Models;
using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class RoomDetailPage : ContentPage
{
    private const string AuthTokenKey = "auth_token";

    public RoomDetailPage()
        : this(new RoomDetailPageModel())
    {
    }

    public RoomDetailPage(RoomDetailItem room)
        : this(new RoomDetailPageModel(room))
    {
    }

    public RoomDetailPage(RoomDetailPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        UpdateStatusBanner(viewModel.StatusBannerText);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RoomDetailPageModel.StatusBannerText) && sender is RoomDetailPageModel vm)
        {
            UpdateStatusBanner(vm.StatusBannerText);
        }
    }

    private void UpdateStatusBanner(string? text)
    {
        StatusBannerBorder.IsVisible = !string.IsNullOrWhiteSpace(text);
    }

    private async Task<bool> IsAuthenticatedAsync()
    {
        try
        {
            string? token = await SecureStorage.Default.GetAsync(AuthTokenKey);
            return !string.IsNullOrWhiteSpace(token);
        }
        catch
        {
            return false;
        }
    }

    private string MaskPhoneNumber(string? rawPhone, bool isAuthenticated)
    {
        if (string.IsNullOrWhiteSpace(rawPhone))
        {
            return "Chưa cập nhật số điện thoại";
        }

        if (isAuthenticated)
        {
            return rawPhone.Trim();
        }

        string digits = new string(rawPhone.Where(char.IsDigit).ToArray());
        if (digits.Length <= 4)
        {
            return "****";
        }

        string prefix = digits.Substring(0, Math.Min(3, digits.Length - 2));
        string suffix = digits.Substring(digits.Length - 2);
        return $"{prefix}****{suffix} (Đăng nhập để xem đầy đủ)";
    }

    private async Task CallOwnerPhoneAsync(string? rawPhone)
    {
        if (string.IsNullOrWhiteSpace(rawPhone))
        {
            await DisplayAlertAsync("Thông báo", "Không có số điện thoại chủ trọ.", "OK");
            return;
        }

        if (!await IsAuthenticatedAsync())
        {
            await DisplayAlertAsync("Yêu cầu đăng nhập", "Vui lòng đăng nhập để gọi cho chủ trọ.", "OK");
            return;
        }

        string cleanPhone = new string(rawPhone.Where(c => char.IsDigit(c) || c == '+').ToArray());
        if (!string.IsNullOrWhiteSpace(cleanPhone) && PhoneDialer.Default.IsSupported)
        {
            PhoneDialer.Default.Open(cleanPhone);
        }
    }

    private async Task CopyOwnerPhoneAsync(string? rawPhone)
    {
        if (string.IsNullOrWhiteSpace(rawPhone))
        {
            await DisplayAlertAsync("Thông báo", "Không có số điện thoại để sao chép.", "OK");
            return;
        }

        if (!await IsAuthenticatedAsync())
        {
            await DisplayAlertAsync("Yêu cầu đăng nhập", "Vui lòng đăng nhập để sao chép số điện thoại chủ trọ.", "OK");
            return;
        }

        await Clipboard.Default.SetTextAsync(rawPhone.Trim());
        await DisplayAlertAsync("Đã sao chép", "Đã sao chép số điện thoại chủ trọ vào bộ nhớ tạm.", "OK");
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RefreshContactAccessAsync();
    }

    private async Task RefreshContactAccessAsync()
    {
        bool authenticated = await IsAuthenticatedAsync();
        string? rawPhone = GetBoundOwnerPhone();
        string displayPhone = MaskPhoneNumber(rawPhone, authenticated);

        if (this.FindByName("OwnerPhoneLabel") is Label phoneLabel)
        {
            phoneLabel.Text = displayPhone;
        }
        else if (this.FindByName("PhoneLabel") is Label altPhoneLabel)
        {
            altPhoneLabel.Text = displayPhone;
        }

        if (this.FindByName("CallOwnerButton") is VisualElement callBtn)
        {
            callBtn.IsEnabled = authenticated && !string.IsNullOrWhiteSpace(rawPhone);
        }
        else if (this.FindByName("CallButton") is VisualElement altCallBtn)
        {
            altCallBtn.IsEnabled = authenticated && !string.IsNullOrWhiteSpace(rawPhone);
        }
    }

    private string? GetBoundOwnerPhone()
    {
        if (BindingContext == null)
        {
            return null;
        }

        var prop = BindingContext.GetType().GetProperty("OwnerPhone")
            ?? BindingContext.GetType().GetProperty("PhoneNumber")
            ?? BindingContext.GetType().GetProperty("Phone");

        return prop?.GetValue(BindingContext)?.ToString();
    }

    private async void OnCallOwnerClicked(object? sender, EventArgs e)
    {
        await CallOwnerPhoneAsync(GetBoundOwnerPhone());
    }

    private async void OnCopyOwnerPhoneClicked(object? sender, EventArgs e)
    {
        await CopyOwnerPhoneAsync(GetBoundOwnerPhone());
    }

}