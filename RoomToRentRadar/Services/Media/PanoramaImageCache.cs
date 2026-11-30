using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Services.Media;

public sealed class PanoramaImageCache(
    IMediaBytesClient mediaBytesClient,
    string cacheDirectory) : IPanoramaImageCache
{
    public async Task<byte[]?> GetBytesAsync(
        Guid photoId,
        string absoluteUrl,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(cacheDirectory);
        var cachePath = Path.Combine(cacheDirectory, $"{photoId:N}.jpg");

        if (File.Exists(cachePath))
        {
            var cached = await File.ReadAllBytesAsync(cachePath, cancellationToken);
            if (cached.Length > 0)
            {
                return cached;
            }
        }

        var bytes = await mediaBytesClient.GetMediaBytesAsync(absoluteUrl, cancellationToken);
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            await File.WriteAllBytesAsync(cachePath, bytes, cancellationToken);
        }
        catch (Exception)
        {
            // Caching is best effort; the downloaded bytes are still usable.
        }

        return bytes;
    }
}