using RoomToRentRadar.Shared.Services;
using RoomToRentRadar.ViewModels.Profile;
using RoomToRentRadar.Services.Profile;
using ZXing.Net.Maui;

namespace RoomToRentRadar.Views.Profile;

public partial class ProfilePage : ContentPage
{
    private bool _readingCitizenId;
    public ProfilePage(ProfileViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        BottomNavigation.TabCommand = ShellNavigationService.CreateBottomTabCommand();
    }

    private void OnToggleQrMenuClicked(object? sender, EventArgs e) => QrMenu.IsVisible = !QrMenu.IsVisible;

    private async void OnCaptureCitizenIdClicked(object? sender, EventArgs e)
    {
        QrMenu.IsVisible = false;
        await ReadCitizenIdAsync(true);
    }

    private async void OnChooseCitizenIdClicked(object? sender, EventArgs e)
    {
        QrMenu.IsVisible = false;
        await ReadCitizenIdAsync(false);
    }

    private async Task ReadCitizenIdAsync(bool capture)
    {
        if (_readingCitizenId || BindingContext is not ProfileViewModel viewModel || viewModel.ActiveProfileUserId is not Guid userId)
            return;

        _readingCitizenId = true;
        try
        {
            if (capture && !MediaPicker.Default.IsCaptureSupported)
            {
                await DisplayAlertAsync("Không hỗ trợ", "Thiết bị không hỗ trợ chụp ảnh. Hãy chọn ảnh có mã QR.", "OK");
                return;
            }

            var file = capture
                ? await MediaPicker.Default.CapturePhotoAsync()
                : await FilePicker.Default.PickAsync(new PickOptions { FileTypes = FilePickerFileType.Images });
            if (file is null || viewModel.ActiveProfileUserId != userId)
                return;

            await using var stream = await file.OpenReadAsync();
            var results = await BarcodeReader.DecodeAsync(stream, new BarcodeReaderOptions
            {
                Formats = BarcodeFormats.TwoDimensional,
                AutoRotate = true,
                TryHarder = true
            });
            var name = string.Empty;
            if (results is null || !results.Any(result => CitizenIdQrParser.TryGetName(result.Value, out name)))
            {
                await DisplayAlertAsync("Không đọc được", "Không tìm thấy mã QR căn cước được hỗ trợ. Hãy chụp rõ mã QR hoặc nhập họ tên thủ công.", "OK");
                return;
            }

            var confirmedName = await DisplayPromptAsync("Kiểm tra họ tên", "Kiểm tra và sửa họ tên trước khi áp dụng:", "Áp dụng", "Hủy", initialValue: name, maxLength: 120);
            if (!string.IsNullOrWhiteSpace(confirmedName) && viewModel.ActiveProfileUserId == userId)
                viewModel.FullName = confirmedName.Trim();
        }
        catch (PermissionException)
        {
            await DisplayAlertAsync("Không có quyền camera", "Hãy cấp quyền camera hoặc chọn ảnh có mã QR.", "OK");
        }
        catch (Exception)
        {
            await DisplayAlertAsync("Không đọc được ảnh", "Hãy thử ảnh khác hoặc nhập họ tên thủ công.", "OK");
        }
        finally
        {
            _readingCitizenId = false;
        }
    }

    private async void OnLogoutClicked(object? sender, EventArgs e)
    {
        if (Shell.Current is AppShell shell)
        {
            await shell.RequestLogoutAsync();
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is ProfileViewModel viewModel && viewModel.ShouldLoadOnAppearing)
        {
            await viewModel.LoadCommand.ExecuteAsync(null);
        }
    }
}
