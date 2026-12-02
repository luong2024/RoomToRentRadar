using RoomToRentRadar.Infrastructure.Adapters.Media;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// BR-MED-03 / ADR-008: the media inventory lists files under the media root with normalized,
/// relative slash-separated keys and never exposes absolute filesystem paths.
/// </summary>
[TestFixture]
public class LocalDiskMediaInventoryAdapterTests
{
    private string _rootPath = null!;

    [SetUp]
    public void SetUp()
    {
        _rootPath = Path.Combine(Path.GetTempPath(), "rtrr-media-inventory-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_rootPath);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_rootPath))
        {
            Directory.Delete(_rootPath, recursive: true);
        }
    }

    private LocalDiskMediaInventoryAdapter CreateAdapter(string? rootPath = null) =>
        new(new MediaSettings { RootPath = rootPath ?? _rootPath });

    private void WriteFile(string relativePath, byte[] content, DateTime lastWriteUtc)
    {
        var path = Path.Combine(_rootPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
    }

    [Test]
    public async Task ListAsync_EnumeratesRecursively_WithRelativeSlashSeparatedKeys()
    {
        var aTime = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var bTime = new DateTime(2026, 12, 1, 11, 30, 0, DateTimeKind.Utc);
        var seedTime = new DateTime(2026, 12, 1, 9, 15, 0, DateTimeKind.Utc);
        WriteFile("rooms/a.jpg", [0x01, 0x02, 0x03], aTime);
        WriteFile("rooms/2026/12/b.png", [0x04, 0x05], bTime);
        WriteFile("seed.txt", [0x06], seedTime);

        var adapter = CreateAdapter();
        var files = new Dictionary<string, MediaFileInfo>();
        await foreach (var file in adapter.ListAsync())
        {
            files[file.StorageKey] = file;
        }

        Assert.Multiple(() =>
        {
            Assert.That(files.Keys, Is.EquivalentTo(new[] { "rooms/a.jpg", "rooms/2026/12/b.png", "seed.txt" }));
            Assert.That(files["rooms/a.jpg"].LengthBytes, Is.EqualTo(3));
            Assert.That(files["rooms/a.jpg"].LastWriteTimeUtc, Is.EqualTo(aTime).Within(TimeSpan.FromSeconds(2)));
            Assert.That(files["rooms/2026/12/b.png"].LengthBytes, Is.EqualTo(2));
            Assert.That(files["rooms/2026/12/b.png"].LastWriteTimeUtc, Is.EqualTo(bTime).Within(TimeSpan.FromSeconds(2)));
            Assert.That(files["seed.txt"].LengthBytes, Is.EqualTo(1));
            Assert.That(files.Values.All(file => !Path.IsPathRooted(file.StorageKey)), Is.True);
            Assert.That(files.Keys.All(key => !key.Contains('\\')), Is.True);
        });
    }

    [Test]
    public async Task ListAsync_MissingRoot_ReturnsEmptySequence()
    {
        var adapter = CreateAdapter(Path.Combine(_rootPath, "does-not-exist"));

        var files = new List<MediaFileInfo>();
        await foreach (var file in adapter.ListAsync())
        {
            files.Add(file);
        }

        Assert.That(files, Is.Empty);
    }

    [Test]
    public async Task ListAsync_DoesNotFollowReparsePoints()
    {
        var targetPath = Path.Combine(
            Path.GetTempPath(),
            "rtrr-media-inventory-target",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(targetPath);
        File.WriteAllBytes(Path.Combine(targetPath, "secret.jpg"), [0x01]);
        var linkPath = Path.Combine(_rootPath, "linked");

        try
        {
            try
            {
                Directory.CreateSymbolicLink(linkPath, targetPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                Assert.Ignore($"This OS does not permit creating a directory symlink: {ex.GetType().Name}");
            }

            var adapter = CreateAdapter();
            var files = new List<MediaFileInfo>();
            await foreach (var file in adapter.ListAsync())
            {
                files.Add(file);
            }

            Assert.That(
                files.Any(file => file.StorageKey.StartsWith("linked/", StringComparison.Ordinal)),
                Is.False,
                "Files behind a reparse point must not be inventoried.");
        }
        finally
        {
            if (Directory.Exists(linkPath))
            {
                Directory.Delete(linkPath); // removes the link itself, not the target
            }

            if (Directory.Exists(targetPath))
            {
                Directory.Delete(targetPath, recursive: true);
            }
        }
    }
}
