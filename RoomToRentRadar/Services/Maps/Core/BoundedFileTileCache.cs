using System.Globalization;

namespace RoomToRentRadar.Services.Maps.Core;

public sealed record TileCacheStats(long Hits, long Misses, long Evictions);

/// <summary>
/// ADR-014: the one disk cache every map shares. A tile is kept for a set time after it was downloaded;
/// above the size limit the least recently used ones go. A broken file counts as a miss, and no disk
/// problem ever reaches the caller: the map then simply downloads the tile.
/// </summary>
public sealed class BoundedFileTileCache(string directory, TimeSpan maxAge, long maxBytes, TimeProvider? clock = null)
{
    // Pruning goes a bit below the limit, so that not every new tile prunes again.
    private const double PrunedShare = 0.85;

    private const string Extension = ".png";
    private const string TemporaryExtension = ".tmp";

    private static readonly byte[] PngStart = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // The closing chunk of every PNG: a file without it was not written to the end.
    private static readonly byte[] PngEnd = [0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82];

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    // Null until the folder has been measured.
    private long? _size;
    private long _hits;
    private long _misses;
    private long _evictions;

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    public byte[]? Find(int zoom, int col, int row)
    {
        lock (_gate)
        {
            try
            {
                var file = new FileInfo(PathOf(zoom, col, row));
                if (file.Exists)
                {
                    var bytes = IsExpired(file) ? null : File.ReadAllBytes(file.FullName);
                    if (bytes is not null && IsWholePng(bytes))
                    {
                        _hits++;
                        MarkUsed(file.FullName);
                        return bytes;
                    }

                    Delete(file);
                }
            }
            catch (Exception ex) when (IsDiskProblem(ex))
            {
                _size = null;
            }

            _misses++;
            return null;
        }
    }

    public void Add(int zoom, int col, int row, byte[] tile)
    {
        // Anything else (an empty answer, an error page) would be thrown away again when read.
        if (tile is null || !IsWholePng(tile))
        {
            return;
        }

        lock (_gate)
        {
            try
            {
                var file = new FileInfo(PathOf(zoom, col, row));
                var size = Size();
                var replaced = file.Exists ? file.Length : 0;
                file.Directory!.Create();
                // Written aside and then moved, so that a half written tile is never under its own name.
                var temporary = file.FullName + TemporaryExtension;
                File.WriteAllBytes(temporary, tile);
                File.Move(temporary, file.FullName, overwrite: true);
                File.SetLastWriteTimeUtc(file.FullName, Now);
                MarkUsed(file.FullName);
                _size = size - replaced + tile.Length;

                if (_size > maxBytes)
                {
                    Prune();
                }
            }
            catch (Exception ex) when (IsDiskProblem(ex))
            {
                _size = null;
            }
        }
    }

    public void Remove(int zoom, int col, int row)
    {
        lock (_gate)
        {
            try
            {
                var file = new FileInfo(PathOf(zoom, col, row));
                if (file.Exists)
                {
                    Delete(file);
                }
            }
            catch (Exception ex) when (IsDiskProblem(ex))
            {
                _size = null;
            }
        }
    }

    public long GetCurrentSizeBytes()
    {
        lock (_gate)
        {
            try
            {
                return Size();
            }
            catch (Exception ex) when (IsDiskProblem(ex))
            {
                return 0;
            }
        }
    }

    public TileCacheStats GetStats()
    {
        lock (_gate)
        {
            return new TileCacheStats(_hits, _misses, _evictions);
        }
    }

    /// <returns>How many tiles were removed.</returns>
    public int PruneExpiredAndOversized()
    {
        lock (_gate)
        {
            try
            {
                return Prune();
            }
            catch (Exception ex) when (IsDiskProblem(ex))
            {
                _size = null;
                return 0;
            }
        }
    }

    // Expired tiles first; then, if still over the limit, the least recently used.
    private int Prune()
    {
        var folder = new DirectoryInfo(directory);
        if (!folder.Exists)
        {
            _size = 0;
            return 0;
        }

        var removed = 0;
        var kept = new List<FileInfo>();
        long total = 0;
        foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories).ToList())
        {
            if (file.Extension == TemporaryExtension)
            {
                // Left behind by a write that never finished.
                file.Delete();
            }
            else if (IsExpired(file))
            {
                file.Delete();
                removed++;
            }
            else
            {
                kept.Add(file);
                total += file.Length;
            }
        }

        if (total > maxBytes)
        {
            foreach (var file in kept.OrderBy(f => f.LastAccessTimeUtc))
            {
                if (total <= maxBytes * PrunedShare)
                {
                    break;
                }

                total -= file.Length;
                file.Delete();
                removed++;
            }
        }

        _size = total;
        _evictions += removed;
        return removed;
    }

    private long Size()
    {
        if (_size is { } known)
        {
            return known;
        }

        var folder = new DirectoryInfo(directory);
        var measured = folder.Exists
            ? folder.EnumerateFiles("*" + Extension, SearchOption.AllDirectories).Sum(f => f.Length)
            : 0;
        _size = measured;
        return measured;
    }

    private void Delete(FileInfo file)
    {
        var length = file.Length;
        file.Delete();
        _size -= length;
    }

    // The access time orders eviction. Losing it only changes which tile goes first.
    private void MarkUsed(string path)
    {
        try
        {
            File.SetLastAccessTimeUtc(path, Now);
        }
        catch (Exception ex) when (IsDiskProblem(ex))
        {
        }
    }

    private bool IsExpired(FileInfo file) => Now - file.LastWriteTimeUtc > maxAge;

    private string PathOf(int zoom, int col, int row) => Path.Combine(
        directory,
        zoom.ToString(CultureInfo.InvariantCulture),
        col.ToString(CultureInfo.InvariantCulture),
        row.ToString(CultureInfo.InvariantCulture) + Extension);

    private static bool IsWholePng(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= PngStart.Length + PngEnd.Length && bytes.StartsWith(PngStart) && bytes.EndsWith(PngEnd);

    private static bool IsDiskProblem(Exception ex) => ex is IOException or UnauthorizedAccessException;
}
