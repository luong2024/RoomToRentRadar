using RoomToRentRadar.Adapters.Outbound.Storage;
using RoomToRentRadar.Application.Exceptions;
using SkiaSharp;

namespace RoomToRentRadar.Adapters.Tests.Storage;

[TestFixture]
public sealed class InMemoryListingImageStorageServiceTests
{
    [Test]
    public async Task StoreAsync_ValidPngImage_StoresValidatedBytesAndReturnsOwnedUrl()
    {
        var service = new InMemoryListingImageStorageService();
        var ownerId = Guid.NewGuid();
        var pngBytes = CreateImage(SKEncodedImageFormat.Png);

        var url = await service.StoreAsync(
            ownerId,
            "listing-001",
            new MemoryStream(pngBytes),
            "room.png",
            "image/png",
            pngBytes.Length,
            CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(url, Does.StartWith($"https://in-memory.roomtorentradar.local/listing-images/{ownerId:D}/listing-001/"));
            Assert.That(url, Does.EndWith(".png"));
            Assert.That(service.Images, Has.Count.EqualTo(1));
            Assert.That(service.Images.Values.Single().ContentType, Is.EqualTo("image/png"));
            Assert.That(service.Images.Values.Single().Bytes, Is.EqualTo(pngBytes));
        });
    }

    [TestCase(true, "listing-001")]
    [TestCase(false, "")]
    [TestCase(false, "   ")]
    public void StoreAsync_InvalidOwnerOrListingId_ThrowsRequestValidationException(bool emptyOwner, string listingId)
    {
        var service = new InMemoryListingImageStorageService();
        var ownerId = emptyOwner ? Guid.Empty : Guid.NewGuid();
        var bytes = CreateImage(SKEncodedImageFormat.Jpeg);

        Assert.ThrowsAsync<RequestValidationException>(async () =>
            await service.StoreAsync(
                ownerId,
                listingId,
                new MemoryStream(bytes),
                "room.jpg",
                "image/jpeg",
                bytes.Length));

        Assert.That(service.Images, Is.Empty);
    }

    [Test]
    public void StoreAsync_CorruptImage_RejectsAndDoesNotStore()
    {
        var service = new InMemoryListingImageStorageService();
        var corrupt = new byte[] { 0xFF, 0xD8, 0xFF, 0x00, 0x00 };

        Assert.ThrowsAsync<RequestValidationException>(async () =>
            await service.StoreAsync(
                Guid.NewGuid(),
                "listing-002",
                new MemoryStream(corrupt),
                "broken.jpg",
                "image/jpeg",
                corrupt.Length));

        Assert.That(service.Images, Is.Empty);
    }

    [Test]
    public async Task DeleteAsync_OwnedUrl_RemovesStoredImage()
    {
        var service = new InMemoryListingImageStorageService();
        var bytes = CreateImage(SKEncodedImageFormat.Jpeg);
        var url = await service.StoreAsync(
            Guid.NewGuid(),
            "listing-003",
            new MemoryStream(bytes),
            "room.jpg",
            "image/jpeg",
            bytes.Length);

        await service.DeleteAsync(url);

        Assert.That(service.Images, Is.Empty);
    }

    [Test]
    public void DeleteAsync_ForeignUrl_ThrowsRequestValidationException()
    {
        var service = new InMemoryListingImageStorageService();

        Assert.ThrowsAsync<RequestValidationException>(async () =>
            await service.DeleteAsync("https://example.com/other/image.jpg"));
    }

    private static byte[] CreateImage(SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(2, 2);
        bitmap.Erase(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }
}
