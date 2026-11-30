namespace RoomToRentRadar.Services.Media;

public interface IPanoramaImageCache
{
    /// <summary>
    /// Returns the panorama bytes from the on-disk cache, downloading them on first
    /// use. Returns null when the image is unavailable.
    /// </summary>
    Task<byte[]?> GetBytesAsync(
        Guid photoId,
        string absoluteUrl,
        CancellationToken cancellationToken = default);
}