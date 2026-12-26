using RoomToRentRadar.Core.Constants;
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

    private async void OnAlertSettingsClicked(object? sender, EventArgs e)
    {
        if (Shell.Current is not null)
        {
            await ShellNavigationService.NavigateAsync(Shell.Current, AppRoutes.AlertSettings);
        }
    }

    private async void OnOpenMessagesClicked(object? sender, EventArgs e)
    {
        if (Shell.Current is AppShell shell)
        {
            await shell.TryOpenChatAsync(null);
        }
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
        FileResult? capturedFile = null;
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
            capturedFile = capture ? file : null;
            if (file is null || viewModel.ActiveProfileUserId != userId)
                return;

            viewModel.IsProcessingIdentityImage = true;
            var imageContent = await ReadImageAsync(file);
            if (viewModel.ActiveProfileUserId != userId)
                return;

            await using var stream = new MemoryStream(imageContent.Content, writable: false);
            var results = await BarcodeReader.DecodeAsync(stream, new BarcodeReaderOptions
            {
                Formats = BarcodeFormats.TwoDimensional,
                AutoRotate = true,
                TryHarder = true
            });
            viewModel.IsProcessingIdentityImage = false;
            if (viewModel.ActiveProfileUserId != userId)
                return;
            CitizenIdQrParser.CitizenIdData? qrData = null;
            if (results is null || !results.Any(result => CitizenIdQrParser.TryParse(result.Value, out qrData)))
            {
                await DisplayAlertAsync("Không đọc được", "Không tìm thấy mã QR căn cước được hỗ trợ. Hãy chụp rõ mã QR hoặc nhập họ tên thủ công.", "OK");
                return;
            }

            var accepted = await DisplayAlertAsync("Kiểm tra thông tin căn cước",
                $"Họ tên: {qrData!.Name}\nSố CCCD: {qrData.Number}\nNgày sinh: {qrData.DateOfBirth:dd/MM/yyyy}\nĐịa chỉ: {qrData.Address}\nNgày cấp: {qrData.IssueDate:dd/MM/yyyy}\n\nÁp dụng thông tin này?", "Áp dụng", "Hủy");
            if (accepted && viewModel.ActiveProfileUserId == userId)
            {
                viewModel.FullName = qrData.Name;
                if (viewModel.IsStudent) viewModel.DateOfBirth = qrData.DateOfBirth.ToDateTime(TimeOnly.MinValue);
                if (viewModel.IsLandlord)
                {
                    viewModel.DateOfBirth = qrData.DateOfBirth.ToDateTime(TimeOnly.MinValue);
                    viewModel.CitizenIdNumber = qrData.Number;
                    viewModel.CitizenIdIssueDate = qrData.IssueDate.ToDateTime(TimeOnly.MinValue);
                    viewModel.Address = qrData.Address;
                }
                if (viewModel.IsLandlord && await DisplayAlertAsync("Ảnh căn cước", "Dùng ảnh này làm mặt trước căn cước trong hồ sơ?", "Dùng ảnh", "Không"))
                {
                    if (viewModel.ActiveProfileUserId == userId)
                        viewModel.SetKycDocument(isFront: true, imageContent.Content, imageContent.ContentType);
                }
            }
        }
        catch (InvalidDataException)
        {
            viewModel.IsProcessingIdentityImage = false;
            await DisplayAlertAsync("Image too large", "Each ID image must be no larger than 5 MiB.", "OK");
        }
        catch (PermissionException)
        {
            viewModel.IsProcessingIdentityImage = false;
            await DisplayAlertAsync("Không có quyền camera", "Hãy cấp quyền camera hoặc chọn ảnh có mã QR.", "OK");
        }
        catch (Exception)
        {
            viewModel.IsProcessingIdentityImage = false;
            await DisplayAlertAsync("Không đọc được ảnh", "Hãy thử ảnh khác hoặc nhập họ tên thủ công.", "OK");
        }
        finally
        {
            viewModel.IsProcessingIdentityImage = false;
            _readingCitizenId = false;
            DeleteCapturedPhoto(capturedFile);
        }
    }

    private async void OnSelectCitizenIdSideClicked(object? sender, EventArgs e)
    {
        if (_readingCitizenId || sender is not Button { CommandParameter: string side })
            return;

        _readingCitizenId = true;
        try
        {
            var isFront = string.Equals(side, "front", StringComparison.OrdinalIgnoreCase);
            var option = await DisplayActionSheetAsync(
            isFront ? "ID card - front" : "ID card - back",
            "Cancel",
            null,
            "Take photo",
            "Choose photo");
            if (option is null or "Cancel")
                return;

            await SelectCitizenIdSideAsync(isFront, option == "Take photo");
        }
        finally
        {
            _readingCitizenId = false;
        }
    }

    private async Task SelectCitizenIdSideAsync(bool isFront, bool capture)
    {
        if (BindingContext is not ProfileViewModel viewModel || viewModel.ActiveProfileUserId is not Guid userId)
            return;

        FileResult? capturedFile = null;
        try
        {
            if (capture && !MediaPicker.Default.IsCaptureSupported)
            {
                await DisplayAlertAsync("Not supported", "This device cannot take photos. Choose an existing image instead.", "OK");
                return;
            }

            var file = capture
                ? await MediaPicker.Default.CapturePhotoAsync()
                : await FilePicker.Default.PickAsync(new PickOptions { FileTypes = FilePickerFileType.Images });
            capturedFile = capture ? file : null;
            if (file is null || viewModel.ActiveProfileUserId != userId)
                return;

            viewModel.IsProcessingIdentityImage = true;
            var imageContent = await ReadImageAsync(file);
            if (viewModel.ActiveProfileUserId != userId)
                return;
            viewModel.SetKycDocument(isFront, imageContent.Content, imageContent.ContentType);
        }
        catch (InvalidDataException)
        {
            viewModel.IsProcessingIdentityImage = false;
            await DisplayAlertAsync("Image too large", "Each ID image must be no larger than 5 MiB.", "OK");
        }
        catch (PermissionException)
        {
            viewModel.IsProcessingIdentityImage = false;
            await DisplayAlertAsync("Camera permission", "Allow camera access or choose an existing image.", "OK");
        }
        catch (Exception)
        {
            viewModel.IsProcessingIdentityImage = false;
            await DisplayAlertAsync("Unable to use image", "Choose a JPEG or PNG image of the ID card.", "OK");
        }
        finally
        {
            viewModel.IsProcessingIdentityImage = false;
            DeleteCapturedPhoto(capturedFile);
        }
    }

    private static async Task<(byte[] Content, string ContentType)> ReadImageAsync(FileResult file)
    {
        var contentType = NormalizeImageContentType(file.ContentType, file.FileName);
        await using var stream = await file.OpenReadAsync();
        var content = await ProfileInputHelpers.ReadKycImageAsync(stream);
        return (content ?? throw new InvalidDataException("The image exceeds 5 MiB."), contentType);
    }

    private static string NormalizeImageContentType(string? contentType, string? fileName) =>
        contentType?.ToLowerInvariant() switch
        {
            "image/jpeg" or "image/jpg" => "image/jpeg",
            "image/png" => "image/png",
            _ when string.Equals(Path.GetExtension(fileName), ".jpg", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(Path.GetExtension(fileName), ".jpeg", StringComparison.OrdinalIgnoreCase) => "image/jpeg",
            _ when string.Equals(Path.GetExtension(fileName), ".png", StringComparison.OrdinalIgnoreCase) => "image/png",
            _ => throw new ArgumentException("Only JPEG and PNG images are supported.", nameof(contentType))
        };

    private static void DeleteCapturedPhoto(FileResult? file)
    {
        if (file?.FullPath is not { Length: > 0 } fullPath)
            return;

        try
        {
            var cacheDirectory = Path.GetFullPath(FileSystem.CacheDirectory);
            var photoPath = Path.GetFullPath(fullPath);
            var relativePath = Path.GetRelativePath(cacheDirectory, photoPath);
            if (relativePath is not ("." or "..") &&
                !relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                !Path.IsPathRooted(relativePath) &&
                File.Exists(photoPath))
            {
                File.Delete(photoPath);
            }
        }
        catch (IOException)
        {
            // Cleanup is best-effort: the cache is still owned and eventually pruned by the platform.
        }
        catch (UnauthorizedAccessException)
        {
            // A provider can expose a read-only path; never delete a photo outside the app cache.
        }
        catch (ArgumentException)
        {
            // Ignore malformed provider paths rather than failing the completed capture flow.
        }
    }

    private async void OnLogoutClicked(object? sender, EventArgs e)
    {
        if (Shell.Current is AppShell shell)
        {
            await shell.RequestLogoutAsync();
        }
    }

    private async void OnRentalHistoryClicked(object? sender, EventArgs e)
    {
        if (Shell.Current is { } shell)
            await ShellNavigationService.NavigateAsync(shell, AppRoutes.RentalConfirmationHistory);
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
