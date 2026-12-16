using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

[TestFixture]
public class BoundedFileTileCacheTests
{
    private string _directory = null!;
    private AdjustableClock _clock = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "rtr-tile-tests-" + Guid.NewGuid().ToString("N"));
        _clock = new AdjustableClock();
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private BoundedFileTileCache Cache(long maxBytes = 1_000_000) =>
        new(_directory, TimeSpan.FromDays(7), maxBytes, _clock);

    private string TilePath(int zoom, int col, int row) =>
        Path.Combine(_directory, zoom.ToString(), col.ToString(), row + ".png");

    // A file that starts and ends like a PNG, which is what the cache checks.
    private static byte[] Png(int length, byte fill = 7)
    {
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        byte[] end = [0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82];
        var bytes = Enumerable.Repeat(fill, length).ToArray();
        signature.CopyTo(bytes, 0);
        end.CopyTo(bytes, length - end.Length);
        return bytes;
    }

    [Test]
    public void AddAndFind_ValidTile_ReturnsSameBytesAndIncrementsHitCount()
    {
        var cache = Cache();
        var tile = Png(64);

        cache.Add(15, 1, 2, tile);
        var found = cache.Find(15, 1, 2);

        Assert.Multiple(() =>
        {
            Assert.That(found, Is.EqualTo(tile));
            Assert.That(File.Exists(TilePath(15, 1, 2)), Is.True);
            Assert.That(cache.GetStats().Hits, Is.EqualTo(1));
            Assert.That(cache.GetStats().Misses, Is.Zero);
            Assert.That(cache.GetCurrentSizeBytes(), Is.EqualTo(64));
        });
    }

    [Test]
    public void Find_UnknownTile_ReturnsNullAndCountsMiss()
    {
        var cache = Cache();

        Assert.That(cache.Find(1, 1, 1), Is.Null);
        Assert.That(cache.GetStats().Misses, Is.EqualTo(1));
    }

    [Test]
    public void Find_ExpiredTileOlderThan7Days_ReturnsNullAndDeletesFile()
    {
        var cache = Cache();
        cache.Add(15, 1, 2, Png(64));

        _clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));

        Assert.Multiple(() =>
        {
            Assert.That(cache.Find(15, 1, 2), Is.Null);
            Assert.That(File.Exists(TilePath(15, 1, 2)), Is.False);
            Assert.That(cache.GetCurrentSizeBytes(), Is.Zero);
        });
    }

    [Test]
    public void Find_TileUsedEveryDay_StillExpiresSevenDaysAfterDownload()
    {
        var cache = Cache();
        cache.Add(15, 1, 2, Png(64));

        for (var day = 0; day < 6; day++)
        {
            _clock.Advance(TimeSpan.FromDays(1));
            Assert.That(cache.Find(15, 1, 2), Is.Not.Null);
        }

        _clock.Advance(TimeSpan.FromDays(2));

        Assert.That(cache.Find(15, 1, 2), Is.Null);
    }

    [Test]
    public void Find_ZeroByteCorruptFile_ReturnsNullAndDeletesFile()
    {
        var cache = Cache();
        Directory.CreateDirectory(Path.GetDirectoryName(TilePath(15, 1, 2))!);
        File.WriteAllBytes(TilePath(15, 1, 2), []);

        Assert.Multiple(() =>
        {
            Assert.That(cache.Find(15, 1, 2), Is.Null);
            Assert.That(File.Exists(TilePath(15, 1, 2)), Is.False);
        });
    }

    [Test]
    public void Find_HalfDownloadedPng_ReturnsNullAndDeletesFile()
    {
        var cache = Cache();
        Directory.CreateDirectory(Path.GetDirectoryName(TilePath(15, 1, 2))!);
        File.WriteAllBytes(TilePath(15, 1, 2), Png(64)[..40]);

        Assert.Multiple(() =>
        {
            Assert.That(cache.Find(15, 1, 2), Is.Null);
            Assert.That(File.Exists(TilePath(15, 1, 2)), Is.False);
        });
    }

    [Test]
    public void Add_EmptyOrNotAnImage_IsNotStored()
    {
        var cache = Cache();

        cache.Add(15, 1, 2, []);
        cache.Add(15, 1, 3, "<html>blocked</html>"u8.ToArray());

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(TilePath(15, 1, 2)), Is.False);
            Assert.That(File.Exists(TilePath(15, 1, 3)), Is.False);
            Assert.That(cache.GetCurrentSizeBytes(), Is.Zero);
        });
    }

    [Test]
    public void Add_ExceedingMaxCacheBytes_EvictsOldestAccessedTilesUntilUnderQuota()
    {
        var cache = Cache(maxBytes: 1000);
        foreach (var row in new[] { 1, 2, 3 })
        {
            cache.Add(15, 0, row, Png(300));
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        // The oldest download is the one looked at last, so it stays.
        cache.Find(15, 0, 1);
        _clock.Advance(TimeSpan.FromMinutes(1));
        cache.Add(15, 0, 4, Png(300));

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(TilePath(15, 0, 1)), Is.True);
            Assert.That(File.Exists(TilePath(15, 0, 2)), Is.False);
            Assert.That(File.Exists(TilePath(15, 0, 3)), Is.False);
            Assert.That(File.Exists(TilePath(15, 0, 4)), Is.True);
            Assert.That(cache.GetCurrentSizeBytes(), Is.EqualTo(600));
        });
    }

    [Test]
    public void GetCurrentSizeBytes_NewInstanceOnAnExistingFolder_CountsWhatIsThere()
    {
        Cache().Add(15, 1, 2, Png(120));

        Assert.That(Cache().GetCurrentSizeBytes(), Is.EqualTo(120));
    }

    [Test]
    public void PruneExpiredAndOversized_ExpiredTiles_RemovesThemAndReportsHowMany()
    {
        var cache = Cache();
        cache.Add(15, 0, 1, Png(64));
        cache.Add(15, 0, 2, Png(64));
        _clock.Advance(TimeSpan.FromDays(8));
        cache.Add(15, 0, 3, Png(64));

        var removed = cache.PruneExpiredAndOversized();

        Assert.Multiple(() =>
        {
            Assert.That(removed, Is.EqualTo(2));
            Assert.That(cache.GetCurrentSizeBytes(), Is.EqualTo(64));
        });
    }

    [Test]
    public void Remove_CachedTile_DeletesItAndItsSize()
    {
        var cache = Cache();
        cache.Add(15, 1, 2, Png(64));

        cache.Remove(15, 1, 2);
        cache.Remove(15, 9, 9);

        Assert.Multiple(() =>
        {
            Assert.That(cache.Find(15, 1, 2), Is.Null);
            Assert.That(cache.GetCurrentSizeBytes(), Is.Zero);
        });
    }

    [Test]
    public async Task AddAndFind_ConcurrentReadersAndWriters_DoesNotThrowIOException()
    {
        var cache = Cache();
        var tile = Png(4096);

        var tasks = Enumerable.Range(0, 16).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 50; i++)
            {
                if (worker % 2 == 0)
                {
                    cache.Add(15, 1, 2, tile);
                }
                else if (cache.Find(15, 1, 2) is { } found)
                {
                    Assert.That(found, Is.EqualTo(tile));
                }
            }
        }));

        await Task.WhenAll(tasks);

        Assert.Multiple(() =>
        {
            Assert.That(cache.Find(15, 1, 2), Is.EqualTo(tile));
            Assert.That(cache.GetCurrentSizeBytes(), Is.EqualTo(4096));
            Assert.That(Directory.GetFiles(_directory, "*", SearchOption.AllDirectories), Has.Length.EqualTo(1));
        });
    }

    [Test]
    public async Task Add_ConcurrentWritersPastTheQuota_StaysUnderIt()
    {
        var cache = Cache(maxBytes: 5000);

        var tasks = Enumerable.Range(0, 16).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 20; i++)
            {
                cache.Add(15, worker, i, Png(300));
                cache.Find(15, worker, i);
            }
        }));

        await Task.WhenAll(tasks);

        var onDisk = Directory.GetFiles(_directory, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        Assert.Multiple(() =>
        {
            Assert.That(onDisk, Is.LessThanOrEqualTo(5000));
            Assert.That(cache.GetCurrentSizeBytes(), Is.EqualTo(onDisk));
        });
    }

    [Test]
    public void AddAndFind_FolderCannotBeCreated_DoesNotThrow()
    {
        File.WriteAllText(_directory, "a file where the folder should be");
        var cache = Cache();

        Assert.That(() => cache.Add(15, 1, 2, Png(64)), Throws.Nothing);
        Assert.That(cache.Find(15, 1, 2), Is.Null);

        File.Delete(_directory);
    }

    private sealed class AdjustableClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
