using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;
using Moq;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using RoomToRentRadar.Services.RoomDetails;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public sealed class RoomComparisonImageShareTests
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");

    private DirectoryInfo _cache = null!;
    private Mock<IShare> _share = null!;
    private ServiceProvider _provider = null!;
    private RoomComparisonImageShare _service = null!;

    [SetUp]
    public void SetUp()
    {
        _cache = Directory.CreateTempSubdirectory("rtr-comparison-share-");
        _share = new Mock<IShare>();
        var fileSystem = new Mock<IFileSystem>();
        fileSystem.SetupGet(service => service.CacheDirectory).Returns(_cache.FullName);
        var services = new ServiceCollection().AddMobileFeatures();
        services.AddSingleton<IShare>(_share.Object);
        services.AddSingleton<IFileSystem>(fileSystem.Object);
        _provider = services.BuildServiceProvider();
        _service = _provider.GetRequiredService<RoomComparisonImageShare>();
    }

    [TearDown]
    public void TearDown()
    {
        _provider.Dispose();
        _cache.Delete(recursive: true);
    }

    [Test]
    public async Task ShareAsync_WhenPngIsReady_HandsReadableFileToNativeShareAndRetainsIt()
    {
        var bounds = new Rect(10, 20, 120, 40);
        _share.Setup(service => service.RequestAsync(It.IsAny<ShareFileRequest>()))
            .Returns(async (ShareFileRequest request) =>
            {
                var file = request.File ?? throw new AssertionException("The share request has no file.");
                Assert.That(request.Title, Is.EqualTo("So sánh phòng"));
                Assert.That(request.PresentationSourceBounds, Is.EqualTo(bounds));
                Assert.That(file.ContentType, Is.EqualTo("image/png"));
                Assert.That(await File.ReadAllBytesAsync(file.FullPath), Is.EqualTo(Png));
            });

        await _service.ShareAsync(WritePng, "So sánh phòng", bounds, CancellationToken.None);

        _share.Verify(service => service.RequestAsync(It.IsAny<ShareFileRequest>()), Times.Once);
        Assert.That(Directory.GetFiles(ShareDirectory, "*.png"), Has.Length.EqualTo(1));
    }

    [Test]
    public void ShareAsync_WhenWriterReturnsAnEmptyImage_SkipsNativeShareAndDeletesFile()
    {
        Assert.ThrowsAsync<InvalidDataException>(() =>
            _service.ShareAsync((_, _) => Task.CompletedTask, "Compare", Rect.Zero, CancellationToken.None));

        _share.Verify(service => service.RequestAsync(It.IsAny<ShareFileRequest>()), Times.Never);
        Assert.That(Directory.GetFiles(ShareDirectory), Is.Empty);
    }

    [Test]
    public void ShareAsync_WhenCancelledDuringExport_SkipsNativeShareAndDeletesFile()
    {
        using var cancellation = new CancellationTokenSource();
        Assert.ThrowsAsync<OperationCanceledException>(() => _service.ShareAsync(async (stream, token) =>
        {
            await WritePng(stream, token);
            cancellation.Cancel();
        }, "Compare", Rect.Zero, cancellation.Token));

        _share.Verify(service => service.RequestAsync(It.IsAny<ShareFileRequest>()), Times.Never);
        Assert.That(Directory.GetFiles(ShareDirectory), Is.Empty);
    }

    [Test]
    public void ShareAsync_WhenNativeShareFails_DeletesImageAndPropagatesFailureForRetry()
    {
        _share.Setup(service => service.RequestAsync(It.IsAny<ShareFileRequest>()))
            .ThrowsAsync(new InvalidOperationException("Native share failed."));

        Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ShareAsync(WritePng, "Compare", Rect.Zero, CancellationToken.None));
        Assert.That(Directory.GetFiles(ShareDirectory), Is.Empty);
    }

    [Test]
    public async Task ShareAsync_WhenCacheContainsOlderFiles_RemovesOnlyExpiredComparisonPngs()
    {
        Directory.CreateDirectory(ShareDirectory);
        var expired = Path.Combine(ShareDirectory, "room-comparison-expired.png");
        var recent = Path.Combine(ShareDirectory, "room-comparison-recent.png");
        var unrelated = Path.Combine(ShareDirectory, "other.png");
        foreach (var path in new[] { expired, recent, unrelated })
        {
            await File.WriteAllBytesAsync(path, Png);
        }
        File.SetLastWriteTimeUtc(expired, DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(unrelated, DateTime.UtcNow.AddDays(-2));

        await _service.ShareAsync(WritePng, "Compare", Rect.Zero, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(expired), Is.False);
            Assert.That(File.Exists(recent), Is.True);
            Assert.That(File.Exists(unrelated), Is.True);
        });
    }

    private string ShareDirectory => Path.Combine(_cache.FullName, "sharing-root", "room-comparisons");

    private static Task WritePng(Stream stream, CancellationToken token) => stream.WriteAsync(Png.AsMemory(), token).AsTask();
}
