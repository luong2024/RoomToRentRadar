using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Media;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class PanoramaImageCacheTests
{
    private static readonly Guid PhotoId = Guid.Parse("0b0f5f18-1e73-4f63-9a1c-2c4f0b7d0001");
    private const string PhotoUrl = "http://localhost:5080/media/room-panorama.jpg";

    private string _cacheDirectory = null!;
    private FakeMediaBytesClient _mediaClient = null!;

    [SetUp]
    public void SetUp()
    {
        _cacheDirectory = Path.Combine(
            Path.GetTempPath(),
            $"panorama-cache-tests-{Guid.NewGuid():N}");
        _mediaClient = new FakeMediaBytesClient();
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_cacheDirectory))
        {
            Directory.Delete(_cacheDirectory, recursive: true);
        }
    }

    [Test]
    public async Task GetBytesAsync_WhenThePhotoIsNotCached_DownloadsAndWritesItToTheCache()
    {
        byte[] bytes = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];
        _mediaClient.Bytes = bytes;

        var result = await CreateCache().GetBytesAsync(PhotoId, PhotoUrl);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(bytes));
            Assert.That(_mediaClient.RequestedUrls, Is.EqualTo(new[] { PhotoUrl }));
            Assert.That(File.ReadAllBytes(CachePath(PhotoId)), Is.EqualTo(bytes));
        });
    }

    [Test]
    public async Task GetBytesAsync_WhenThePhotoIsCached_DoesNotCallTheMediaClient()
    {
        byte[] cachedBytes = [1, 2, 3, 4];

        var result = await CreateCacheWithCachedFile(PhotoId, cachedBytes).GetBytesAsync(PhotoId, PhotoUrl);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(cachedBytes));
            Assert.That(_mediaClient.RequestedUrls, Is.Empty);
        });
    }

    [Test]
    public async Task GetBytesAsync_WhenTheCachedFileIsEmpty_DownloadsThePhotoAgain()
    {
        byte[] bytes = [9, 8, 7];
        _mediaClient.Bytes = bytes;
        var cache = CreateCacheWithCachedFile(PhotoId, []);

        var result = await cache.GetBytesAsync(PhotoId, PhotoUrl);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(bytes));
            Assert.That(_mediaClient.RequestedUrls, Has.Count.EqualTo(1));
            Assert.That(File.ReadAllBytes(CachePath(PhotoId)), Is.EqualTo(bytes));
        });
    }

    [Test]
    public async Task GetBytesAsync_WhenTheMediaClientReturnsNoBytes_ReturnsNullWithoutWritingACacheFile()
    {
        _mediaClient.Bytes = null;

        var result = await CreateCache().GetBytesAsync(PhotoId, PhotoUrl);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That(File.Exists(CachePath(PhotoId)), Is.False);
        });
    }

    [Test]
    public async Task GetBytesAsync_WhenTheMediaClientReturnsEmptyBytes_ReturnsNullWithoutWritingACacheFile()
    {
        _mediaClient.Bytes = [];

        var result = await CreateCache().GetBytesAsync(PhotoId, PhotoUrl);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That(File.Exists(CachePath(PhotoId)), Is.False);
        });
    }

    private PanoramaImageCache CreateCache() => new(_mediaClient, _cacheDirectory);

    private PanoramaImageCache CreateCacheWithCachedFile(Guid photoId, byte[] bytes)
    {
        Directory.CreateDirectory(_cacheDirectory);
        File.WriteAllBytes(CachePath(photoId), bytes);
        return CreateCache();
    }

    private string CachePath(Guid photoId) => Path.Combine(_cacheDirectory, $"{photoId:N}.jpg");

    private sealed class FakeMediaBytesClient : IMediaBytesClient
    {
        public byte[]? Bytes { get; set; }

        public List<string> RequestedUrls { get; } = [];

        public Task<byte[]?> GetMediaBytesAsync(
            string absoluteUrl,
            CancellationToken cancellationToken = default)
        {
            RequestedUrls.Add(absoluteUrl);
            return Task.FromResult(Bytes);
        }
    }
}