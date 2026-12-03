using RoomToRentRadar.Services.Compare.Core;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// Saves rendered comparison PNG bytes to a temporary shareable cache directory and cleans up older exports
/// (US10 AC3, UC-14, BR-CPR-03).
/// </summary>
public sealed class MauiComparisonExportFileService : IComparisonExportFileService
{
    private const string ExportSubfolder = "compare-exports";

    public async Task<string> SavePngAsync(byte[] pngBytes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pngBytes);
        if (pngBytes.Length == 0)
        {
            throw new ArgumentException("PNG payload cannot be empty.", nameof(pngBytes));
        }

        var folder = Path.Combine(FileSystem.CacheDirectory, ExportSubfolder);
        Directory.CreateDirectory(folder);
        CleanupStaleExports(folder);

        var fileName = $"room-comparison-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.png";
        var fullPath = Path.Combine(folder, fileName);
        await File.WriteAllBytesAsync(fullPath, pngBytes, ct).ConfigureAwait(false);
        return fullPath;
    }

    private static void CleanupStaleExports(string folder)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "room-comparison-*.png"))
            {
                try
                {
                    File.Delete(file);
                }
                catch
                {
                    // Best-effort cleanup of prior cached exports.
                }
            }
        }
        catch
        {
            // Ignore directory enumeration failures on transient cache folders.
        }
    }
}
