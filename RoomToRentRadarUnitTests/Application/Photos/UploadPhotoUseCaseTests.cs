using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RoomToRentRadar.Application.UseCases.Photos;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Infrastructure.Adapters.Media;
using RoomToRentRadar.Ports.Contracts.Requests.Photos;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.Fixtures.Images;

namespace RoomToRentRadarUnitTests.Application.Photos;

/// <summary>
/// US08 AC4 / BR-MED-01..04: <c>uploadPhoto</c> validates the declared length, real JPEG/PNG magic
/// bytes, full structure, dimensions, pixel caps and the panorama ratio, strips metadata through the
/// real byte-level adapter, validates its output, and rolls the stored file back when the row cannot
/// be persisted.
/// </summary>
[TestFixture]
public class UploadPhotoUseCaseTests
{
    private IRoomPhotoRepository _photoRepository = null!;
    private FakePhotoStorage _storage = null!;
    private UploadPhotoUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _photoRepository = NewRepository();
        _storage = new FakePhotoStorage();
        _useCase = NewUseCase(_photoRepository, _storage, new ByteLevelImageProcessorAdapter());
    }

    [Test]
    public async Task ExecuteAsync_ValidJpeg_StoresFileAndUnattachedRow()
    {
        var bytes = AppTestData.Jpeg(width: 1600, height: 900);

        var result = await _useCase.ExecuteAsync(StandardRequest(bytes));

        Assert.Multiple(() =>
        {
            Assert.That(result.Id, Is.Not.Empty);
            Assert.That(result.Kind, Is.EqualTo(PhotoKind.Standard));
            Assert.That(result.Width, Is.EqualTo(1600));
            Assert.That(result.Height, Is.EqualTo(900));
            Assert.That(result.SizeBytes, Is.EqualTo(bytes.Length));
            Assert.That(result.ThumbUrl, Does.StartWith("https://media.test/rooms/"));
            Assert.That(result.ThumbUrl, Does.EndWith("/original.jpg"));
            Assert.That(result.MediumUrl, Is.EqualTo(result.ThumbUrl),
                "Zero-NuGet: thumb/medium trỏ về đúng file gốc đã strip.");
        });

        Assert.That(_storage.Files.Keys.Single(), Does.Match(@"^rooms/\d{4}/\d{2}/[0-9a-f]{32}/original\.jpg$"),
            "Storage key: rooms/{yyyy}/{MM}/{photoId}/original.{ext}.");
        await _photoRepository.Received(1).AddAsync(
            Arg.Is<RoomPhoto>(photo =>
                photo.UploadedByUserId == "landlord-1"
                && photo.RoomId == null
                && photo.Kind == PhotoKind.Standard
                && photo.ContentType == RoomPhoto.JpegContentType
                && photo.Width == 1600
                && photo.Height == 900),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_ValidPng_DetectsPngContentTypeAndExtension()
    {
        var bytes = AppTestData.Png(width: 800, height: 600);

        var result = await _useCase.ExecuteAsync(StandardRequest(bytes, fileName: "photo.jpg"));

        Assert.That(result.Kind, Is.EqualTo(PhotoKind.Standard));
        Assert.That(_storage.Files.Keys.Single(), Does.EndWith(".png"),
            "BR-MED-02: định dạng lấy từ magic bytes, không lấy từ phần mở rộng tên file.");
        await _photoRepository.Received(1).AddAsync(
            Arg.Is<RoomPhoto>(photo => photo.ContentType == RoomPhoto.PngContentType),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_FileAboveTenMegabytes_ThrowsFileTooLarge()
    {
        var request = new UploadPhotoRequest(
            "landlord-1", PhotoKind.Standard, "big.jpg",
            new MemoryStream(AppTestData.Jpeg()), PhotoFileRules.MaxFileBytes + 1);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(request),
            Throws.TypeOf<FileTooLargeException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ExactTenMegabytes_IsAccepted()
    {
        var baseJpeg = ImageFixtures.BaseJpeg();
        var padded = new byte[(int)PhotoFileRules.MaxFileBytes];
        baseJpeg.CopyTo(padded, 0);

        var result = await _useCase.ExecuteAsync(StandardRequest(padded));

        Assert.Multiple(() =>
        {
            Assert.That(_storage.Files, Has.Count.EqualTo(1), "Đúng 10 MiB hợp lệ phải được chấp nhận.");
            Assert.That(result.SizeBytes, Is.EqualTo(baseJpeg.Length),
                "Padding sau EOI bị bỏ, sizeBytes = kích thước file đã strip.");
        });
    }

    [Test]
    public async Task ExecuteAsync_EmptyFile_ThrowsValidationFailed()
    {
        var request = new UploadPhotoRequest(
            "landlord-1", PhotoKind.Standard, "empty.jpg", new MemoryStream(), Length: 0);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(request),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public async Task ExecuteAsync_StreamShorterThanDeclared_ThrowsValidationFailed()
    {
        var bytes = AppTestData.Jpeg(width: 640, height: 480);
        var request = new UploadPhotoRequest(
            "landlord-1", PhotoKind.Standard, "short.jpg",
            new MemoryStream(bytes), bytes.Length + 1L);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(request),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_StreamLongerThanDeclared_ThrowsValidationFailed()
    {
        var bytes = AppTestData.Jpeg(width: 640, height: 480);
        var request = new UploadPhotoRequest(
            "landlord-1", PhotoKind.Standard, "long.jpg",
            new MemoryStream(bytes), bytes.Length - 1L);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(request),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_JpegWithExif_StoresStrippedBytesAndReportsCleanedSize()
    {
        var jpeg = AppTestData.Jpeg(width: 1600, height: 900);
        var withExif = WithExifSegment(jpeg, payloadLength: 40);

        var result = await _useCase.ExecuteAsync(StandardRequest(withExif));

        var stored = _storage.Files.Values.Single();
        Assert.Multiple(() =>
        {
            Assert.That(stored.Length, Is.LessThan(withExif.Length), "BR-MED-04: APP1/EXIF bị loại bỏ.");
            Assert.That(result.SizeBytes, Is.EqualTo(stored.Length),
                "sizeBytes = kích thước file sau khi strip EXIF, không phải kích thước upload.");
            Assert.That(result.SizeBytes, Is.EqualTo(withExif.Length - (4 + 40)));
        });
    }

    [Test]
    public async Task ExecuteAsync_JpegMetadata_IsStrippedAndSizeMatchesStored()
    {
        var expected = ImageFixtures.BaseJpeg();
        var variants = new[]
        {
            ImageFixtures.JpegWithExif(),
            ImageFixtures.JpegWithXmp(),
            ImageFixtures.JpegWithIptc(),
            ImageFixtures.JpegWithComment()
        };

        foreach (var variant in variants)
        {
            _storage = new FakePhotoStorage();
            _photoRepository = NewRepository();
            _useCase = NewUseCase(_photoRepository, _storage, new ByteLevelImageProcessorAdapter());

            var result = await _useCase.ExecuteAsync(StandardRequest(variant));
            var stored = _storage.Files.Values.Single();

            Assert.Multiple(() =>
            {
                Assert.That(stored, Is.EqualTo(expected), "EXIF/XMP/IPTC/COM phải bị loại bỏ hoàn toàn.");
                Assert.That(result.SizeBytes, Is.EqualTo(stored.Length),
                    "sizeBytes phải bằng kích thước file đã lưu.");
            });
        }
    }

    [Test]
    public async Task ExecuteAsync_PngMetadata_IsStrippedAndSizeMatchesStored()
    {
        var expected = ImageFixtures.BasePng();
        var variants = new[]
        {
            ImageFixtures.PngWithExif(),
            ImageFixtures.PngWithText(),
            ImageFixtures.PngWithTime()
        };

        foreach (var variant in variants)
        {
            _storage = new FakePhotoStorage();
            _photoRepository = NewRepository();
            _useCase = NewUseCase(_photoRepository, _storage, new ByteLevelImageProcessorAdapter());

            var result = await _useCase.ExecuteAsync(StandardRequest(variant, fileName: "pano.png"));

            Assert.Multiple(() =>
            {
                Assert.That(_storage.Files.Values.Single(), Is.EqualTo(expected),
                    "eXIf/tEXt/zTXt/iTXt/tIME phải bị loại bỏ hoàn toàn.");
                Assert.That(result.SizeBytes, Is.EqualTo(expected.Length));
            });
        }
    }

    [Test]
    public async Task ExecuteAsync_NotAnImage_ThrowsUnsupportedMediaType()
    {
        var text = "definitely not an image"u8.ToArray();

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(StandardRequest(text, fileName: "fake.jpg")),
            Throws.TypeOf<UnsupportedMediaTypeException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_TruncatedJpeg_ThrowsUnsupportedMediaTypeWithoutStoring()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(StandardRequest(ImageFixtures.JpegTruncated())),
            Throws.TypeOf<UnsupportedMediaTypeException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_PngWithBadCrc_ThrowsUnsupportedMediaTypeWithoutStoring()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(StandardRequest(ImageFixtures.PngWithBadCrc(), "p.png")),
            Throws.TypeOf<UnsupportedMediaTypeException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_JpegAbovePixelCap_ThrowsValidationFailed()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(StandardRequest(ImageFixtures.Jpeg(16_385, 100))),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_PngAbovePixelCap_ThrowsValidationFailed()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(StandardRequest(ImageFixtures.Png(16_385, 100), "p.png")),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_PanoramaWithoutTwoToOneRatio_ThrowsValidationFailed()
    {
        var bytes = AppTestData.Jpeg(width: 1000, height: 1000);
        var request = StandardRequest(bytes) with { Kind = PhotoKind.Panorama };

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(request),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));

        Assert.That(_storage.Files, Is.Empty);
    }

    [Test]
    public async Task ExecuteAsync_PanoramaWithTwoToOneRatio_Succeeds()
    {
        var bytes = AppTestData.Jpeg(width: 2000, height: 1000);
        var request = StandardRequest(bytes) with { Kind = PhotoKind.Panorama };

        var result = await _useCase.ExecuteAsync(request);

        Assert.That(result.Kind, Is.EqualTo(PhotoKind.Panorama));
    }

    [Test]
    public async Task ExecuteAsync_ProcessorReturnsMalformedOutput_ThrowsUnsupportedMediaTypeWithoutStoring()
    {
        var useCase = NewUseCase(
            _photoRepository,
            _storage,
            new StubImageProcessor(new byte[] { 0x00, 0x01, 0x02 }));

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync(StandardRequest(AppTestData.Jpeg())),
            Throws.TypeOf<UnsupportedMediaTypeException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ProcessorReturnsUnstrippedMetadata_ThrowsUnsupportedMediaTypeWithoutStoring()
    {
        var useCase = NewUseCase(
            _photoRepository,
            _storage,
            new StubImageProcessor(ImageFixtures.JpegWithExif()));

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync(StandardRequest(AppTestData.Jpeg())),
            Throws.TypeOf<UnsupportedMediaTypeException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ProcessorThrows_PropagatesAndStoresNothing()
    {
        var processor = Substitute.For<IImageProcessorPort>();
        processor.ProcessAndStripExifAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ReadOnlyMemory<byte>>(new UnsupportedMediaTypeException("strip failed")));
        var useCase = NewUseCase(_photoRepository, _storage, processor);

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync(StandardRequest(AppTestData.Jpeg())),
            Throws.TypeOf<UnsupportedMediaTypeException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_RepositoryFails_DeletesTheStoredFile()
    {
        _photoRepository
            .AddAsync(Arg.Any<RoomPhoto>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("db down"));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(StandardRequest(AppTestData.Jpeg())),
            Throws.TypeOf<InvalidOperationException>());

        Assert.Multiple(() =>
        {
            Assert.That(_storage.Files, Is.Empty, "BR-MED-03: file phải bị xoá khi row không lưu được.");
            Assert.That(_storage.DeletedKeys, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_RepositoryInsertFailsAndCleanupFails_LogsFailuresAndRethrows()
    {
        var storage = Substitute.For<IPhotoStoragePort>();
        storage.GetPublicUrl(Arg.Any<string>()).Returns(call => "https://media.test/" + call.Arg<string>());
        storage.SaveAsync(Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        storage.DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new IOException("disk full"));

        var repository = NewRepository();
        repository.AddAsync(Arg.Any<RoomPhoto>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("db down"));
        var logger = new CapturingLogger<UploadPhotoUseCase>();
        var useCase = new UploadPhotoUseCase(repository, storage, new ByteLevelImageProcessorAdapter(), logger);

        var exception = Assert.ThrowsAsync<InvalidOperationException>(
            async () => await useCase.ExecuteAsync(StandardRequest(AppTestData.Jpeg())));

        Assert.Multiple(() =>
        {
            Assert.That(exception.Message, Is.EqualTo("db down"), "Phải ném lại đúng lỗi INSERT gốc.");
            Assert.That(logger.Entries, Is.Not.Empty, "Lỗi xoá file phải được log.");
            Assert.That(logger.Entries.Any(entry =>
                    entry.Level == LogLevel.Warning
                    && entry.Message.Contains("IOException", StringComparison.Ordinal)
                    && entry.Message.Contains("rooms/", StringComparison.Ordinal)),
                Is.True);
            Assert.That(logger.Entries.Any(entry => entry.Exception is InvalidOperationException), Is.True);
        });
        await storage.Received(1).DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_StorageSaveFails_DoesNotInsertRowOrDelete()
    {
        var storage = Substitute.For<IPhotoStoragePort>();
        storage.SaveAsync(Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new IOException("disk full"));
        var useCase = NewUseCase(_photoRepository, storage, new ByteLevelImageProcessorAdapter());

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync(StandardRequest(AppTestData.Jpeg())),
            Throws.TypeOf<IOException>());

        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await storage.DidNotReceive().DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_NonSeekableStream_IsBufferedAndAccepted()
    {
        var bytes = AppTestData.Jpeg(width: 640, height: 480);
        var request = new UploadPhotoRequest(
            "landlord-1", PhotoKind.Standard, "stream.jpg",
            new NonSeekableStream(new MemoryStream(bytes)), bytes.Length);

        var result = await _useCase.ExecuteAsync(request);

        Assert.That(result.Width, Is.EqualTo(640));
        Assert.That(_storage.Files, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ExecuteAsync_EmptyUploader_ThrowsDomainValidation()
    {
        var request = StandardRequest(AppTestData.Jpeg()) with { UserId = "  " };

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(request),
            Throws.TypeOf<DomainValidationException>());
    }

    private static IRoomPhotoRepository NewRepository()
    {
        var repository = Substitute.For<IRoomPhotoRepository>();
        repository.AddAsync(Arg.Any<RoomPhoto>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        return repository;
    }

    private static UploadPhotoUseCase NewUseCase(
        IRoomPhotoRepository repository,
        IPhotoStoragePort storage,
        IImageProcessorPort processor) =>
        new(repository, storage, processor, NullLogger<UploadPhotoUseCase>.Instance);

    private static UploadPhotoRequest StandardRequest(byte[] bytes, string fileName = "photo.jpg") =>
        new("landlord-1", PhotoKind.Standard, fileName, new MemoryStream(bytes), bytes.Length);

    /// <summary>Inserts one APP1 (EXIF) segment after the JPEG SOI marker so the stripper has work to do.</summary>
    private static byte[] WithExifSegment(byte[] jpeg, int payloadLength)
    {
        var segmentLength = payloadLength + 2;
        var exif = new byte[4 + payloadLength];
        exif[0] = 0xFF;
        exif[1] = 0xE1;
        exif[2] = (byte)(segmentLength >> 8);
        exif[3] = (byte)segmentLength;
        "Exif"u8.CopyTo(exif.AsSpan(4));

        return [.. jpeg[..2], .. exif, .. jpeg[2..]];
    }

    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class StubImageProcessor(byte[] output) : IImageProcessorPort
    {
        public Task<ReadOnlyMemory<byte>> ProcessAndStripExifAsync(Stream input, string extension, CancellationToken ct = default) =>
            Task.FromResult<ReadOnlyMemory<byte>>(output.AsMemory());
    }
}
