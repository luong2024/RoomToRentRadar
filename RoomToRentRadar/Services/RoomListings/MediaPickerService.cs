using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Default implementation of IMediaPickerService using .NET MAUI MediaPicker (with FilePicker fallback).
/// </summary>
public class MediaPickerService : IMediaPickerService
{
    public async Task<IReadOnlyList<ListingPhotoItem>> PickPhotosAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            IReadOnlyList<FileResult>? results = await PickRawPhotosAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (results == null || results.Count == 0)
            {
                return [];
            }

            var photos = new List<ListingPhotoItem>();
            foreach (var file in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var resolved = await ResolvePickedFileAsync(file, cancellationToken);
                if (resolved is null)
                {
                    continue;
                }

                photos.Add(new ListingPhotoItem
                {
                    FilePath = resolved.Value.FilePath,
                    FileName = resolved.Value.FileName,
                    FileSizeBytes = resolved.Value.SizeBytes,
                    ContentType = ListingPhotoItem.ResolveContentType(file.ContentType, resolved.Value.FileName),
                    StreamOpener = resolved.Value.StreamOpener
                });
            }

            return photos;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static async Task<IReadOnlyList<FileResult>?> PickRawPhotosAsync(CancellationToken cancellationToken)
    {
        try
        {
            var picked = await MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions
            {
                Title = "Chọn hình ảnh phòng (tối thiểu 3 ảnh)",
                SelectionLimit = ListingFormValidator.MaxPhotosCount
            });

            return picked is null ? null : picked.Where(f => f is not null).ToList();
        }
        catch (FeatureNotSupportedException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var customFileType = new FilePickerFileType(
                new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    { DevicePlatform.iOS, new[] { "public.jpeg", "public.png" } },
                    { DevicePlatform.Android, new[] { "image/jpeg", "image/png" } },
                    { DevicePlatform.WinUI, new[] { ".jpg", ".jpeg", ".png" } },
                    { DevicePlatform.MacCatalyst, new[] { "public.jpeg", "public.png" } }
                });

            var options = new PickOptions
            {
                PickerTitle = "Chọn hình ảnh phòng (tối thiểu 3 ảnh)",
                FileTypes = customFileType
            };

            var fallback = await FilePicker.Default.PickMultipleAsync(options);
            return fallback?.ToList();
        }
    }

    private static async Task<(string FilePath, string FileName, long SizeBytes, Func<Task<Stream>> StreamOpener)?> ResolvePickedFileAsync(
        FileResult file,
        CancellationToken cancellationToken)
    {
        var fileName = NormalizeFileName(file.FileName, file.ContentType);

        try
        {
            if (!string.IsNullOrWhiteSpace(file.FullPath) && File.Exists(file.FullPath))
            {
                var fileInfo = new FileInfo(file.FullPath);
                if (fileInfo.Length > 0)
                {
                    return (file.FullPath, fileName, fileInfo.Length, () => Task.FromResult<Stream>(File.OpenRead(file.FullPath)));
                }
            }

            await using var sourceStream = await file.OpenReadAsync();
            if (sourceStream is null)
            {
                return null;
            }

            // Copy Android content:// or non-seekable streams into local cache so size is known,
            // Image preview works reliably, and upload streams do not expire.
            var cacheDir = Path.Combine(FileSystem.CacheDirectory, "picked-listing-photos");
            Directory.CreateDirectory(cacheDir);
            var safeExt = Path.GetExtension(fileName);
            var cachedPath = Path.Combine(cacheDir, $"{Guid.NewGuid():N}{safeExt}");

            await using (var destination = File.Create(cachedPath))
            {
                await sourceStream.CopyToAsync(destination, cancellationToken);
            }

            var cachedInfo = new FileInfo(cachedPath);
            if (!cachedInfo.Exists || cachedInfo.Length <= 0)
            {
                return null;
            }

            return (cachedPath, fileName, cachedInfo.Length, () => Task.FromResult<Stream>(File.OpenRead(cachedPath)));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeFileName(string? rawFileName, string? contentType)
    {
        var name = string.IsNullOrWhiteSpace(rawFileName) ? "photo" : Path.GetFileName(rawFileName.Trim());
        if (!string.IsNullOrWhiteSpace(Path.GetExtension(name)))
        {
            return name;
        }

        var ext = contentType?.Trim().ToLowerInvariant() switch
        {
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => ".jpg"
        };
        return name + ext;
    }
}
