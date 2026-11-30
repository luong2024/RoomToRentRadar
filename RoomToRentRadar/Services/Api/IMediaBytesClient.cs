namespace RoomToRentRadar.Services.Api;

public interface IMediaBytesClient
{
    /// <summary>
    /// Downloads the raw bytes of a media file. Returns null when the file is gone.
    /// </summary>
    Task<byte[]?> GetMediaBytesAsync(
        string absoluteUrl,
        CancellationToken cancellationToken = default);
}