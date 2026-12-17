using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;
using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class CreateListingPage : ContentPage
{
    private readonly CreateListingViewModel _viewModel;

    public CreateListingPage(CreateListingViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.PickPhotosRequested += OnPickPhotosRequestedAsync;
        _viewModel.PickPanoramaRequested += OnPickPanoramaRequestedAsync;
    }

    private Task OnPickPhotosRequestedAsync() => PickPhotosAsync(false);

    private Task OnPickPanoramaRequestedAsync() => PickPhotosAsync(true);

    private async Task PickPhotosAsync(bool isPanorama)
    {
        try
        {
            var imageFileType = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                { DevicePlatform.Android, new[] { "image/jpeg", "image/png" } },
                { DevicePlatform.WinUI, new[] { ".jpg", ".jpeg", ".png" } },
                { DevicePlatform.iOS, new[] { "public.jpeg", "public.png" } },
                { DevicePlatform.MacCatalyst, new[] { "public.jpeg", "public.png" } }
            });

            var options = new PickOptions
            {
                PickerTitle = isPanorama ? "Chọn ảnh toàn cảnh 360°" : "Chọn ảnh phòng trọ (JPG/PNG ≤ 10MB)",
                FileTypes = imageFileType
            };

            var pickedFiles = isPanorama
                ? new[] { await FilePicker.Default.PickAsync(options) }.Where(file => file is not null).Cast<FileResult>()
                : await FilePicker.Default.PickMultipleAsync(options);

            if (pickedFiles is null)
                return;

            foreach (var file in pickedFiles)
            {
                await using var stream = await file.OpenReadAsync();
                using var bytes = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(buffer)) > 0 && bytes.Length <= CreateListingViewModel.MaxPhotoSizeBytes)
                    await bytes.WriteAsync(buffer.AsMemory(0, read));
                var sizeBytes = bytes.Length;

                var validation = RoomToRentRadar.Utilities.CreateListingValidator.ValidatePhotoFile(file.FileName, file.ContentType, sizeBytes);
                if (!validation.IsValid)
                {
                    await DisplayAlertAsync("Ảnh không hợp lệ", validation.ErrorMessage ?? "Không thể chọn ảnh.", "Đã hiểu");
                    continue;
                }

                var cachedPath = Path.Combine(FileSystem.CacheDirectory, $"listing-{Guid.NewGuid():N}{Path.GetExtension(file.FileName)}");
                await File.WriteAllBytesAsync(cachedPath, bytes.ToArray());

                var (success, error) = _viewModel.TryAddPhoto(
                    file.FileName,
                    file.ContentType ?? string.Empty,
                    sizeBytes,
                    cachedPath,
                    isPanorama);

                if (!success && !string.IsNullOrWhiteSpace(error))
                {
                    await DisplayAlertAsync("Ảnh không hợp lệ", error, "Đã hiểu");
                }
            }
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Không thể chọn ảnh", ex.Message, "Đóng");
        }
    }
}
