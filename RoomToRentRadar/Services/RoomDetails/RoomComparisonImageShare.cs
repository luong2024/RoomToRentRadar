using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;

namespace RoomToRentRadar.Services.RoomDetails;

public sealed class RoomComparisonImageShare(IShare share, IFileSystem fileSystem)
{
    private const string PngContentType = "image/png";
    private const string FilePattern = "room-comparison-*.png";

    internal async Task ShareAsync(
        Func<Stream, CancellationToken, Task> writePngAsync, string title,
        Rect sourceBounds, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.Combine(fileSystem.CacheDirectory, "sharing-root", "room-comparisons");
        Directory.CreateDirectory(directory);
        RemoveExpiredImages(directory);
        var path = Path.Combine(directory, $"room-comparison-{Guid.NewGuid():N}.png");

        try
        {
            await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await writePngAsync(stream, cancellationToken);
                if (stream.Length == 0)
                {
                    throw new InvalidDataException("The comparison image is empty.");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            await share.RequestAsync(new ShareFileRequest
            {
                Title = title,
                File = new ShareFile(path, PngContentType),
                PresentationSourceBounds = sourceBounds
            });
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    // A receiving app may open the shared URI after the share dialog closes.
    private static void RemoveExpiredImages(string directory)
    {
        var cutoff = DateTime.UtcNow.AddDays(-1);
        foreach (var path in Directory.EnumerateFiles(directory, FilePattern))
        {
            if (File.GetLastWriteTimeUtc(path) < cutoff)
            {
                TryDelete(path);
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The OS can evict the cache, or a receiving app may still be reading the image.
        }
    }
}
