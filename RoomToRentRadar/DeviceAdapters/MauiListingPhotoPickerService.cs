using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Services.Listings.Core;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// <see cref="IListingPhotoPickerService"/> over the platform file picker (UC-30 step 1). Each picked
/// file is copied into a private cache folder and only its header is read: no bitmap is decoded
/// (BR-MED-02). The user cancel returns an empty list and one bad file is skipped, so the wizard
/// always keeps running.
/// </summary>
public sealed class MauiListingPhotoPickerService : IListingPhotoPickerService
{
    private const string PicksFolder = "listing-picks";

    // JPEG SOI + PNG signature fit in 8 bytes (PhotoFileRules.DetectExtension).
    private const int HeaderLength = 8;

    private static readonly FilePickerFileType PhotoFileTypes = new(
        new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            [DevicePlatform.Android] = ["image/jpeg", "image/png"],
            [DevicePlatform.iOS] = ["public.jpeg", "public.png"],
            [DevicePlatform.MacCatalyst] = ["public.jpeg", "public.png"],
            [DevicePlatform.WinUI] = [".jpg", ".jpeg", ".png"]
        });

    public async Task<IReadOnlyList<PickedPhotoFile>> PickPhotosAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        // The picker is a platform UI call, so it always runs on the main thread.
        var results = await MainThread.InvokeOnMainThreadAsync(
                () => FilePicker.Default.PickMultipleAsync(new PickOptions { FileTypes = PhotoFileTypes }))
            .ConfigureAwait(false);
        if (results is null)
        {
            return []; // The user closed the picker without choosing a photo.
        }

        var folder = Path.Combine(FileSystem.CacheDirectory, PicksFolder);
        Directory.CreateDirectory(folder);

        var picked = new List<PickedPhotoFile>();
        foreach (var result in results)
        {
            ct.ThrowIfCancellationRequested();
            if (result is not null &&
                await TryCopyAsync(result, folder, ct).ConfigureAwait(false) is { } photo)
            {
                picked.Add(photo);
            }
        }

        return picked;
    }

    private static async Task<PickedPhotoFile?> TryCopyAsync(FileResult result, string folder, CancellationToken ct)
    {
        string? path = null;
        try
        {
            await using var source = await result.OpenReadAsync().ConfigureAwait(false);

            // The header decides the type and the name, and it is copied on instead of rewinding the
            // source: a content-provider stream on Android is often not seekable.
            var header = new byte[HeaderLength];
            var read = await ReadUpToAsync(source, header, ct).ConfigureAwait(false);
            var contentType = PhotoClientInspector.DetectContentType(header.AsSpan(0, read));
            var extension = contentType switch
            {
                PhotoClientInspector.JpegContentType => ".jpg",
                PhotoClientInspector.PngContentType => ".png",
                _ => ".bin" // Not JPEG/PNG: kept so the inspector can reject it with a message.
            };
            path = Path.Combine(folder, $"{Guid.NewGuid():N}{extension}");

            await using (var target = new FileStream(
                             path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await target.WriteAsync(header.AsMemory(0, read), ct).ConfigureAwait(false);
                await source.CopyToAsync(target, ct).ConfigureAwait(false);
            }

            var sizeBytes = new FileInfo(path).Length;
            int width = 0;
            int height = 0;
            var sized = false;
            await using (var stored = new FileStream(
                             path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
            {
                sized = ImageHeaderReader.TryReadSize(stored, out width, out height);
            }

            var fileName = string.IsNullOrWhiteSpace(result.FileName)
                ? Path.GetFileName(path)
                : result.FileName;
            return new PickedPhotoFile(
                path,
                fileName,
                contentType ?? string.Empty,
                sizeBytes,
                sized ? width : 0,
                sized ? height : 0);
        }
        catch (OperationCanceledException)
        {
            TryDelete(path);
            throw;
        }
        catch (Exception)
        {
            // An unreadable pick is skipped; the remaining files still arrive (UC-30 edge cases).
            TryDelete(path);
            return null;
        }
    }

    private static async Task<int> ReadUpToAsync(Stream source, byte[] buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await source.ReadAsync(buffer.AsMemory(total), ct).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static void TryDelete(string? path)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A partial cache file the system clears anyway.
        }
    }
}
