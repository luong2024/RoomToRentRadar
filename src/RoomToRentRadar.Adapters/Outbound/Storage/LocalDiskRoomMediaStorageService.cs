using System.Text;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Outbound.Storage;

/// <summary>
/// Local disk storage adapter for Development environments when Cloudflare R2 is not configured.
/// Persists real photo and 3D (.glb) files under wwwroot/uploads/room-media so WebGL 360° and 3D viewers
/// load real landlord-uploaded media over HTTP with CORS headers.
/// </summary>
public sealed class LocalDiskRoomMediaStorageService : IRoomPhotoStorageService
{
    public const string RequestPathPrefix = "/uploads/room-media";

    private readonly string _rootDirectory;
    private readonly string _publicBaseUrl;

    public LocalDiskRoomMediaStorageService(string rootDirectory, string? publicBaseUrl = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        _rootDirectory = Path.GetFullPath(rootDirectory);
        _publicBaseUrl = string.IsNullOrWhiteSpace(publicBaseUrl)
            ? "http://localhost:49966"
            : publicBaseUrl.Trim().TrimEnd('/');
    }

    public async Task<StoredPhotoResult> UploadAsync(
        string roomId,
        string photoId,
        ProcessedImageResult processedImage,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentException.ThrowIfNullOrWhiteSpace(photoId);
        ArgumentNullException.ThrowIfNull(processedImage);

        var safeRoom = SanitizeSegment(roomId);
        var safePhoto = SanitizeSegment(photoId);
        var extension = processedImage.FileExtension.StartsWith('.')
            ? processedImage.FileExtension
            : "." + processedImage.FileExtension;

        var objectKey = $"rooms/{safeRoom}/{safePhoto}{extension}";
        var thumbnailKey = $"rooms/{safeRoom}/{safePhoto}_thumb{extension}";

        await WriteFileAsync(objectKey, processedImage.CompressedBytes, cancellationToken);
        await WriteFileAsync(thumbnailKey, processedImage.ThumbnailBytes, cancellationToken);

        return new StoredPhotoResult(
            Url: BuildPublicUrl(objectKey),
            ThumbnailUrl: BuildPublicUrl(thumbnailKey),
            ObjectKey: objectKey,
            ThumbnailObjectKey: thumbnailKey);
    }

    public Task DeleteAsync(
        string objectKey,
        string thumbnailObjectKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TryDeleteFile(objectKey);
        TryDeleteFile(thumbnailObjectKey);
        return Task.CompletedTask;
    }

    private string BuildPublicUrl(string objectKey) =>
        $"{_publicBaseUrl}{RequestPathPrefix}/{objectKey.TrimStart('/')}";

    private async Task WriteFileAsync(string objectKey, byte[] bytes, CancellationToken cancellationToken)
    {
        var fullPath = ResolveSafePath(objectKey);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllBytesAsync(fullPath, bytes, cancellationToken);
    }

    private void TryDeleteFile(string? objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey))
        {
            return;
        }

        var fullPath = ResolveSafePath(objectKey);
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }
    }

    private string ResolveSafePath(string objectKey)
    {
        var relative = objectKey.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(_rootDirectory, relative));
        if (!fullPath.StartsWith(_rootDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(fullPath, _rootDirectory, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Resolved media path escapes the configured storage root.");
        }

        return fullPath;
    }

    private static string SanitizeSegment(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            builder.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        }

        return builder.Length == 0 ? "item" : builder.ToString();
    }
}
