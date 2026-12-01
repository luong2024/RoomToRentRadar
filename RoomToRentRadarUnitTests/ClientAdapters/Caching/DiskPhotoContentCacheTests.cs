using System.Net;
using System.Net.Http.Headers;
using System.Text;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadarUnitTests.ClientAdapters;

namespace RoomToRentRadarUnitTests.ClientAdapters.Caching;

[TestFixture]
public class DiskPhotoContentCacheTests
{
    private string _cacheDirectory = null!;

    [SetUp]
    public void SetUp()
    {
        _cacheDirectory = Path.Combine(Path.GetTempPath(), "t032-cache-" + Guid.NewGuid().ToString("N"));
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
    public async Task GetAsync_WhenUrlNotCached_DownloadsAndStoresFile()
    {
        // Arrange
        var bytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x02, 0x03 };
        int requestCount = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            return ImageResponse(bytes, "image/jpeg");
        });
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);

        // Act
        var result = await cache.GetAsync("https://media.test/rooms/room-1/photo-1.jpg");

        // Assert
        Assert.That(requestCount, Is.EqualTo(1));
        Assert.That(result.CacheKey, Has.Length.EqualTo(64));
        Assert.That(result.CacheKey, Does.Match("^[0-9a-f]{64}$"));
        Assert.That(result.ContentType, Is.EqualTo("image/jpeg"));
        Assert.That(result.FilePath, Is.EqualTo(Path.Combine(_cacheDirectory, result.CacheKey + ".jpg")));
        Assert.That(File.Exists(result.FilePath), Is.True);
        Assert.That(await File.ReadAllBytesAsync(result.FilePath), Is.EqualTo(bytes));
    }

    [Test]
    public async Task GetAsync_WhenUrlAlreadyCached_ReturnsFileWithoutNewRequest()
    {
        // Arrange
        var bytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 };
        int requestCount = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            return ImageResponse(bytes, "image/jpeg");
        });
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);

        // Act
        var first = await cache.GetAsync("https://media.test/rooms/room-1/photo-1.jpg");
        var second = await cache.GetAsync("https://media.test/rooms/room-1/photo-1.jpg");

        // Assert
        Assert.That(requestCount, Is.EqualTo(1));
        Assert.That(second.FilePath, Is.EqualTo(first.FilePath));
        Assert.That(second.CacheKey, Is.EqualTo(first.CacheKey));
        Assert.That(second.ContentType, Is.EqualTo("image/jpeg"));
    }

    [Test]
    public async Task GetAsync_WhenResponseHasNoUrlExtension_UsesContentTypeExtension()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(_ => ImageResponse(PngBytes(), "image/png"));
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);

        // Act
        var result = await cache.GetAsync("https://media.test/media/download?id=photo-1");

        // Assert
        Assert.That(result.FilePath, Is.EqualTo(Path.Combine(_cacheDirectory, result.CacheKey + ".png")));
        Assert.That(result.ContentType, Is.EqualTo("image/png"));
    }

    [Test]
    public async Task GetAsync_WhenResponseIsHtml_CachesNothingAndThrowsInvalidDataException()
    {
        // Arrange
        var html = Encoding.UTF8.GetBytes("<!doctype html><html><body>Wi-Fi sign-in</body></html>");
        var handler = new StubHttpMessageHandler(_ => ImageResponse(html, "text/html"));
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);

        // Act & Assert
        await Assert.ThatAsync(
            async () => await cache.GetAsync("https://media.test/rooms/photo-1.jpg"),
            Throws.TypeOf<InvalidDataException>());
        Assert.That(Directory.GetFiles(_cacheDirectory), Is.Empty, "A captive-portal page must never be cached.");
    }

    [Test]
    public async Task GetAsync_WhenImageBytesAreTruncated_StillCachesOnlyWhatTheServerSent()
    {
        // Arrange
        var truncatedJpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00 };
        var handler = new StubHttpMessageHandler(_ => ImageResponse(truncatedJpeg, "image/jpeg"));
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);

        // Act - the signature is valid, so the bytes are cached; the viewer invalidates on a decode failure.
        var result = await cache.GetAsync("https://media.test/rooms/photo-1.jpg");

        // Assert
        Assert.That(File.Exists(result.FilePath), Is.True);
    }

    [Test]
    public async Task Invalidate_WhenPhotoIsCached_DeletesItAndNextGetDownloadsAgain()
    {
        // Arrange
        int requestCount = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            return ImageResponse(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x01 }, "image/jpeg");
        });
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);
        var first = await cache.GetAsync("https://media.test/rooms/photo-1.jpg");
        Assert.That(File.Exists(first.FilePath), Is.True);

        // Act
        cache.Invalidate("https://media.test/rooms/photo-1.jpg");

        // Assert
        Assert.That(File.Exists(first.FilePath), Is.False);
        Assert.That(requestCount, Is.EqualTo(1));

        // Act - a new request must download again
        var second = await cache.GetAsync("https://media.test/rooms/photo-1.jpg");

        // Assert
        Assert.That(requestCount, Is.EqualTo(2));
        Assert.That(File.Exists(second.FilePath), Is.True);
    }

    [Test]
    public void Invalidate_WhenPhotoIsNotCached_DoesNotThrow()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(_ => ImageResponse([0xFF, 0xD8, 0xFF], "image/jpeg"));
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);

        // Act & Assert
        Assert.DoesNotThrow(() => cache.Invalidate("https://media.test/rooms/missing.jpg"));
    }

    [Test]
    public async Task GetAsync_WhenServerReturns404_Throws()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);

        // Act & Assert
        await Assert.ThatAsync(
            async () => await cache.GetAsync("https://media.test/rooms/missing.jpg"),
            Throws.TypeOf<HttpRequestException>());
    }

    [Test]
    public async Task GetAsync_WhenResponseBodyIsEmpty_ThrowsInvalidDataException()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(_ => ImageResponse([], "image/jpeg"));
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);

        // Act & Assert
        await Assert.ThatAsync(
            async () => await cache.GetAsync("https://media.test/rooms/empty.jpg"),
            Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public async Task GetAsync_WhenFileUrl_ReturnsLocalPathWithoutDownloading()
    {
        // Arrange
        int requestCount = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            return ImageResponse([1, 2, 3], "image/jpeg");
        });
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory, allowLocalFiles: true);
        var localPath = Path.Combine(_cacheDirectory, "local-panorama.jpg");
        await File.WriteAllBytesAsync(localPath, [0xFF, 0xD8, 0xFF]);
        var fileUrl = new Uri(localPath).AbsoluteUri;

        // Act
        var result = await cache.GetAsync(fileUrl);

        // Assert
        Assert.That(requestCount, Is.Zero);
        Assert.That(result.FilePath, Is.EqualTo(localPath));
        Assert.That(result.ContentType, Is.EqualTo("image/jpeg"));
    }

    [Test]
    public async Task GetAsync_WhenFileUrlIsMissing_ThrowsFileNotFoundException()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(_ => ImageResponse([1], "image/jpeg"));
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory, allowLocalFiles: true);
        var fileUrl = new Uri(Path.Combine(_cacheDirectory, "does-not-exist.jpg")).AbsoluteUri;

        // Act & Assert
        await Assert.ThatAsync(
            async () => await cache.GetAsync(fileUrl),
            Throws.TypeOf<FileNotFoundException>());
    }

    [Test]
    public async Task GetAsync_WhenFileUrlAndLocalFilesDisabled_ThrowsArgumentException()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(_ => ImageResponse([1], "image/jpeg"));
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);
        var fileUrl = new Uri(Path.Combine(_cacheDirectory, "local.jpg")).AbsoluteUri;

        // Act & Assert
        await Assert.ThatAsync(
            async () => await cache.GetAsync(fileUrl),
            Throws.TypeOf<ArgumentException>());
    }

    [Test]
    public async Task GetAsync_WhenUrlIsRelative_ThrowsArgumentException()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(_ => ImageResponse([1], "image/jpeg"));
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);

        // Act & Assert
        await Assert.ThatAsync(
            async () => await cache.GetAsync("rooms/photo-1.jpg"),
            Throws.TypeOf<ArgumentException>());
    }

    [Test]
    public async Task GetAsync_WhenSchemeIsUnsupported_ThrowsArgumentException()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(_ => ImageResponse([1], "image/jpeg"));
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);

        // Act & Assert
        await Assert.ThatAsync(
            async () => await cache.GetAsync("ftp://media.test/photo-1.jpg"),
            Throws.TypeOf<ArgumentException>());
    }

    [Test]
    public async Task GetAsync_WhenSameUrlRequested_ProducesStableKeyPerUrl()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(_ => ImageResponse([0xFF, 0xD8, 0xFF], "image/jpeg"));
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);

        // Act
        var first = await cache.GetAsync("https://media.test/rooms/photo-a.jpg");
        var second = await cache.GetAsync("https://media.test/rooms/photo-b.jpg");
        var firstAgain = await cache.GetAsync("https://media.test/rooms/photo-a.jpg");

        // Assert
        Assert.That(firstAgain.CacheKey, Is.EqualTo(first.CacheKey));
        Assert.That(second.CacheKey, Is.Not.EqualTo(first.CacheKey));
    }

    [Test]
    public async Task GetAsync_WhenSameUrlRequestedConcurrently_DownloadsOnceAndSharesTheFile()
    {
        // Arrange - the first download is held open so the second caller must wait on the gate
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int requestCount = 0;
        var handler = new StubHttpMessageHandler(async (_, _) =>
        {
            Interlocked.Increment(ref requestCount);
            await hold.Task;
            return ImageResponse([0xFF, 0xD8, 0xFF, 0xE0], "image/jpeg");
        });
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory);

        // Act
        var first = cache.GetAsync("https://media.test/rooms/photo-1.jpg");
        var second = cache.GetAsync("https://media.test/rooms/photo-1.jpg");
        hold.SetResult();
        var results = await Task.WhenAll(first, second);

        // Assert
        Assert.That(requestCount, Is.EqualTo(1));
        Assert.That(results[0].FilePath, Is.EqualTo(results[1].FilePath));
        Assert.That(File.Exists(results[0].FilePath), Is.True);
    }

    [Test]
    public async Task GetAsync_WhenCacheExceedsByteBudget_DeletesOldestFilesButKeepsTheNewest()
    {
        // Arrange - 4-byte responses with a 6-byte budget admit exactly one cached file
        var handler = new StubHttpMessageHandler(_ => ImageResponse([0xFF, 0xD8, 0xFF, 0xE0], "image/jpeg"));
        var cache = new DiskPhotoContentCache(new HttpClient(handler), _cacheDirectory, maxCacheBytes: 6);

        // Act
        var first = await cache.GetAsync("https://media.test/rooms/photo-a.jpg");
        var second = await cache.GetAsync("https://media.test/rooms/photo-b.jpg");

        // Assert
        Assert.That(File.Exists(first.FilePath), Is.False, "The oldest cached file is pruned first.");
        Assert.That(File.Exists(second.FilePath), Is.True, "The file just written is never pruned.");
    }

    private static byte[] PngBytes() =>
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];

    private static HttpResponseMessage ImageResponse(byte[] bytes, string mediaType)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes)
        };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return response;
    }
}
