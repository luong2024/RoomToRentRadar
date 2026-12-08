namespace RoomToRentRadar.Services.RoomGallery;

public sealed record PickedRoomMediaFile(
    string FileName,
    string ContentType,
    long SizeBytes,
    Func<Task<Stream>> OpenReadStreamAsync);

public interface IRoomMediaFilePicker
{
    Task<PickedRoomMediaFile?> PickPanoramaImageAsync(CancellationToken cancellationToken = default);
}

public sealed class MauiRoomMediaFilePicker : IRoomMediaFilePicker
{
    public async Task<PickedRoomMediaFile?> PickPanoramaImageAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        FileResult? result;
        try
        {
            var picked = await MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions
            {
                Title = "Select a 360° panorama photo (JPG/PNG)",
                SelectionLimit = 1
            });
            result = picked?.FirstOrDefault();
        }
        catch (FeatureNotSupportedException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Select a 360° panorama photo (JPG/PNG)",
                FileTypes = FilePickerFileType.Images
            });
        }

        return await ToPickedFileAsync(result, defaultContentType: "image/jpeg", cancellationToken);
    }

    private static async Task<PickedRoomMediaFile?> ToPickedFileAsync(
        FileResult? result,
        string defaultContentType,
        CancellationToken cancellationToken)
    {
        if (result is null)
        {
            return null;
        }

        var contentType = string.IsNullOrWhiteSpace(result.ContentType)
            ? InferContentType(result.FileName, defaultContentType)
            : result.ContentType;
        var fileName = NormalizeFileName(result.FileName, contentType);

        if (!string.IsNullOrWhiteSpace(result.FullPath) && File.Exists(result.FullPath))
        {
            var sizeBytes = new FileInfo(result.FullPath).Length;
            return new PickedRoomMediaFile(
                FileName: fileName,
                ContentType: contentType,
                SizeBytes: sizeBytes,
                OpenReadStreamAsync: () => Task.FromResult<Stream>(File.OpenRead(result.FullPath)));
        }

        var cacheDir = Path.Combine(FileSystem.CacheDirectory, "picked-room-media");
        Directory.CreateDirectory(cacheDir);
        var cachedPath = Path.Combine(cacheDir, $"{Guid.NewGuid():N}{Path.GetExtension(fileName)}");

        await using (var source = await result.OpenReadAsync())
        await using (var destination = File.Create(cachedPath))
        {
            await source.CopyToAsync(destination, cancellationToken);
        }

        var cachedLength = new FileInfo(cachedPath).Length;
        return new PickedRoomMediaFile(
            FileName: fileName,
            ContentType: contentType,
            SizeBytes: cachedLength,
            OpenReadStreamAsync: () => Task.FromResult<Stream>(File.OpenRead(cachedPath)));
    }

    private static string NormalizeFileName(string? rawFileName, string contentType)
    {
        var name = string.IsNullOrWhiteSpace(rawFileName) ? "panorama" : Path.GetFileName(rawFileName.Trim());
        if (!string.IsNullOrWhiteSpace(Path.GetExtension(name)))
        {
            return name;
        }

        var ext = contentType.Trim().ToLowerInvariant() switch
        {
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => ".jpg"
        };
        return name + ext;
    }

    private static string InferContentType(string fileName, string fallback)
    {
        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return ext switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".glb" => "model/gltf-binary",
            _ => fallback
        };
    }
}
