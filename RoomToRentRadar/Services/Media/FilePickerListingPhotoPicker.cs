using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Validations;

namespace RoomToRentRadar.Services.Media;

public sealed class FilePickerListingPhotoPicker : IListingPhotoPicker
{
    public async Task<ListingPhotoPickResult> PickAsync(
        int existingPhotoCount,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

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
        cancellationToken.ThrowIfCancellationRequested();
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

                if (photos.Count >= ListingPhotoRules.MaxNewPhotosPerPick
                    || existingPhotoCount + photos.Count >= ListingPhotoRules.MaxPhotosPerListing)
                {
                    error = $"Chọn tối đa {ListingPhotoRules.MaxNewPhotosPerPick} ảnh mới mỗi lần lưu, "
                        + $"tổng cộng tối đa {ListingPhotoRules.MaxPhotosPerListing} ảnh.";
                    break;
                }

                var fileName = file.FileName ?? string.Empty;
                var extension = Path.GetExtension(fileName);
                var path = Path.Combine(FileSystem.CacheDirectory, $"listing-{Guid.NewGuid():N}{extension}");
                try
                {
                    string contentType;
                    await using (var input = await file.OpenReadAsync().ConfigureAwait(false))
                    await using (var output = File.Create(path))
                    {
                        contentType = await ListingPhotoSelectionValidator.CopyValidatedAsync(
                            fileName, input, output, cancellationToken).ConfigureAwait(false);
                    }

                    photos.Add(new PickedListingPhoto(fileName, contentType, path));
                }
                catch (OperationCanceledException)
                {
                    TemporaryFile.TryDelete(path);
                    throw;
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    TemporaryFile.TryDelete(path);
                    error = $"{fileName}: {ex.Message}";
                }
            }
        }
        catch (OperationCanceledException)
        {
            foreach (var photo in photos)
            {
                TemporaryFile.TryDelete(photo.Path);
            }

            throw;
        }

        return new ListingPhotoPickResult(photos, error);
    }
}
