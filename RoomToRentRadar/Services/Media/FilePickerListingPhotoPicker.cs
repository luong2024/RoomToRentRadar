using RoomToRentRadar.Validations;

namespace RoomToRentRadar.Services.Media;

public sealed class FilePickerListingPhotoPicker : IListingPhotoPicker
{
    public const int MaxNewPhotosPerPick = 10;
    public const int MaxPhotosPerListing = 20;

    public async Task<ListingPhotoPickResult> PickAsync(
        int existingPhotoCount,
        CancellationToken cancellationToken = default)
    {
        var files = await FilePicker.Default.PickMultipleAsync(new PickOptions
        {
            PickerTitle = "Chọn ảnh JPG hoặc PNG",
            FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.Android] = ["image/jpeg", "image/png"],
                [DevicePlatform.iOS] = ["public.jpeg", "public.png"],
                [DevicePlatform.MacCatalyst] = ["public.jpeg", "public.png"],
                [DevicePlatform.WinUI] = [".jpg", ".jpeg", ".png"]
            })
        });
        if (files is null)
        {
            return new ListingPhotoPickResult([], string.Empty);
        }

        var photos = new List<PickedListingPhoto>();
        var error = string.Empty;

        try
        {
            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (file is null)
                {
                    continue;
                }

                if (photos.Count >= MaxNewPhotosPerPick
                    || existingPhotoCount + photos.Count >= MaxPhotosPerListing)
                {
                    error = "Chọn tối đa 10 ảnh mới mỗi lần lưu, tổng cộng tối đa 20 ảnh.";
                    break;
                }

                var fileName = file.FileName ?? string.Empty;
                var extension = Path.GetExtension(fileName);
                var path = Path.Combine(FileSystem.CacheDirectory, $"listing-{Guid.NewGuid():N}{extension}");
                try
                {
                    string contentType;
                    await using (var input = await file.OpenReadAsync())
                    await using (var output = File.Create(path))
                    {
                        contentType = await ListingPhotoSelectionValidator.CopyValidatedAsync(
                            fileName, input, output, cancellationToken);
                    }

                    photos.Add(new PickedListingPhoto(fileName, contentType, path));
                }
                catch (OperationCanceledException)
                {
                    TryDelete(path);
                    throw;
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    TryDelete(path);
                    error = $"{fileName}: {ex.Message}";
                }
            }
        }
        catch (OperationCanceledException)
        {
            foreach (var photo in photos)
            {
                TryDelete(photo.Path);
            }

            throw;
        }

        return new ListingPhotoPickResult(photos, error);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
