using System.Runtime.CompilerServices;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Media;

/// <summary>
/// Read-only inventory of the files under <see cref="MediaSettings.RootPath"/> (BR-MED-03). Keys are
/// relative and slash-separated so absolute filesystem paths never leave Infrastructure (ADR-008).
/// </summary>
public sealed class LocalDiskMediaInventoryAdapter : IMediaInventoryPort
{
    private readonly string _rootPath;

    public LocalDiskMediaInventoryAdapter(MediaSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var rootPath = string.IsNullOrWhiteSpace(settings.RootPath) ? "media" : settings.RootPath;
        _rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
    }

    public async IAsyncEnumerable<MediaFileInfo> ListAsync(
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        // A missing root means nothing has been uploaded yet: an empty inventory, not an error.
        if (!Directory.Exists(_rootPath))
        {
            yield break;
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = true
        };

        foreach (var path in Directory.EnumerateFiles(_rootPath, "*", options))
        {
            ct.ThrowIfCancellationRequested();

            var info = new FileInfo(path);
            if (!info.Exists)
            {
                continue; // removed between enumeration and stat
            }

            var storageKey = Path.GetRelativePath(_rootPath, path)
                .Replace(Path.DirectorySeparatorChar, '/')
                .Replace(Path.AltDirectorySeparatorChar, '/');

            yield return new MediaFileInfo(storageKey, info.Length, info.LastWriteTimeUtc);
        }
    }
}
