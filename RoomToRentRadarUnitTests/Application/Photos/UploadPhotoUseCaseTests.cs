using System.Text;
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
/// US08 AC4 / BR-MED-01..04 / T03.3 (IMG-05, IMG-07..IMG-17): <c>uploadPhoto</c> validates the declared
/// length, real JPEG/PNG magic bytes, full structure, dimensions, pixel caps and the panorama ratio,
/// then stores THREE physical files through the real SkiaSharp processor — <c>original.{jpg|png}</c>,
/// <c>medium.jpg</c> (≤ 1280 px long edge / 300,000 B) and <c>thumb.jpg</c> (≤ 400 px long edge /
/// 60,000 B) — under one photo id, inserts a single row with the original's metadata, and rolls the
/// already-saved files back when a later save or the INSERT fails.
/// </summary>
[TestFixture]
public class UploadPhotoUseCaseTests
{
    private IRoomPhotoRepository _photoRepository = null!;
    private FakePhotoStorage _storage = null!;
    private SkiaImageProcessorAdapter _processor = null!;
    private IUserRepository _users = null!;
    private IClock _clock = null!;
    private UploadPhotoUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _photoRepository = NewRepository();
        _storage = new FakePhotoStorage();
        _processor = new SkiaImageProcessorAdapter(new MediaSettings());
        _users = Substitute.For<IUserRepository>();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(DateTime.UtcNow);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(RoomToRentRadarUnitTests.Application.Admin.AdminModerationTestData.Landlord(
                "landlord-1", verified: true));
        _useCase = NewUseCase(_photoRepository, _storage, _processor);
    }

    [TearDown]
    public void TearDown() => _processor.Dispose();

    [Test]
    public async Task ExecuteAsync_ValidJpeg_StoresThreeFilesAndUnattachedRow()
    {
        var bytes = RealImageFixtures.Jpeg(1600, 900);

        var result = await _useCase.ExecuteAsync(StandardRequest(bytes));

        AssertThreeVariantFiles(".jpg");
        var thumbKey = KeyEndingWith("/thumb.jpg");
        var mediumKey = KeyEndingWith("/medium.jpg");
        var originalLength = StoredOriginal(".jpg").Length;

        Assert.Multiple(() =>
        {
            Assert.That(result.Id, Is.Not.Empty);
            Assert.That(result.Kind, Is.EqualTo(PhotoKind.Standard));
            Assert.That(result.Width, Is.EqualTo(1600));
            Assert.That(result.Height, Is.EqualTo(900));
            Assert.That(result.SizeBytes, Is.EqualTo(originalLength),
                "sizeBytes = kích thước file original đã lưu, không phải kích thước upload.");
            Assert.That(result.ThumbUrl, Is.EqualTo("https://media.test/" + thumbKey));
            Assert.That(result.MediumUrl, Is.EqualTo("https://media.test/" + mediumKey));
            Assert.That(result.ThumbUrl, Does.EndWith("/thumb.jpg"));
            Assert.That(result.MediumUrl, Does.EndWith("/medium.jpg"));
            Assert.That(result.ThumbUrl, Is.Not.EqualTo(result.MediumUrl),
                "IMG-15: thumb và medium phải là hai file vật lý khác nhau.");
            Assert.That(_storage.Files.Keys.All(key => key.Contains(result.Id, StringComparison.Ordinal)), Is.True,
                "Cả ba key chia sẻ cùng photoId.");
            Assert.That(StoredVariant("medium.jpg").Length, Is.LessThanOrEqualTo(PhotoFileRules.MaxMediumBytes));
            Assert.That(StoredVariant("thumb.jpg").Length, Is.LessThanOrEqualTo(PhotoFileRules.MaxThumbBytes));
        });

        var storedKeys = _storage.Files.Keys.ToList();
        await _photoRepository.Received(1).AddAsync(
            Arg.Is<RoomPhoto>(photo =>
                photo.UploadedByUserId == "landlord-1"
                && photo.RoomId == null
                && photo.Kind == PhotoKind.Standard
                && photo.ContentType == RoomPhoto.JpegContentType
                && photo.Width == 1600
                && photo.Height == 900
                && photo.SizeBytes == originalLength
                && storedKeys.Contains(photo.OriginalPath)
                && storedKeys.Contains(photo.MediumPath)
                && storedKeys.Contains(photo.ThumbPath)
                && photo.OriginalPath != photo.MediumPath
                && photo.MediumPath != photo.ThumbPath
                && photo.OriginalPath != photo.ThumbPath),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_ValidPng_DetectsPngContentTypeAndExtension()
    {
        var bytes = RealImageFixtures.Png(800, 600);

        var result = await _useCase.ExecuteAsync(StandardRequest(bytes, fileName: "photo.jpg"));

        AssertThreeVariantFiles(".png");
        Assert.Multiple(() =>
        {
            Assert.That(result.Kind, Is.EqualTo(PhotoKind.Standard));
            Assert.That(result.ThumbUrl, Does.EndWith("/thumb.jpg"), "Rendition luôn là JPEG.");
            Assert.That(result.MediumUrl, Does.EndWith("/medium.jpg"), "Rendition luôn là JPEG.");
            Assert.That(StoredOriginal(".png").AsSpan().StartsWith(PngMagic), Is.True,
                "BR-MED-02: original giữ định dạng PNG theo magic bytes, không theo tên file.");
            Assert.That(StoredVariant("medium.jpg").AsSpan().StartsWith(JpegMagic), Is.True, "medium là image/jpeg.");
            Assert.That(StoredVariant("thumb.jpg").AsSpan().StartsWith(JpegMagic), Is.True, "thumb là image/jpeg.");
        });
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

        AssertThreeVariantFiles(".jpg");
        Assert.Multiple(() =>
        {
            Assert.That(_storage.Files, Has.Count.EqualTo(3), "Đúng 10 MiB hợp lệ phải được chấp nhận.");
            Assert.That(StoredOriginal(".jpg"), Is.EqualTo(baseJpeg), "Padding sau EOI bị bỏ hoàn toàn.");
            Assert.That(result.SizeBytes, Is.EqualTo(baseJpeg.Length),
                "sizeBytes = kích thước file original đã lưu.");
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
            _useCase = NewUseCase(_photoRepository, _storage, _processor);

            var result = await _useCase.ExecuteAsync(StandardRequest(variant));

            AssertThreeVariantFiles(".jpg");
            var stored = StoredOriginal(".jpg");
            Assert.Multiple(() =>
            {
                Assert.That(stored, Is.EqualTo(expected), "EXIF/XMP/IPTC/COM phải bị loại bỏ hoàn toàn.");
                Assert.That(result.SizeBytes, Is.EqualTo(stored.Length),
                    "sizeBytes phải bằng kích thước file original đã lưu.");
            });
            AssertNoMetadataStrings(StoredVariant("medium.jpg"), "medium");
            AssertNoMetadataStrings(StoredVariant("thumb.jpg"), "thumb");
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
            _useCase = NewUseCase(_photoRepository, _storage, _processor);

            var result = await _useCase.ExecuteAsync(StandardRequest(variant, fileName: "pano.png"));

            AssertThreeVariantFiles(".png");
            Assert.Multiple(() =>
            {
                Assert.That(StoredOriginal(".png"), Is.EqualTo(expected),
                    "eXIf/tEXt/zTXt/iTXt/tIME phải bị loại bỏ hoàn toàn.");
                Assert.That(result.SizeBytes, Is.EqualTo(expected.Length));
            });
            AssertNoMetadataStrings(StoredVariant("medium.jpg"), "medium");
            AssertNoMetadataStrings(StoredVariant("thumb.jpg"), "thumb");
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
        var bytes = ImageFixtures.Jpeg(1000, 1000);
        var request = StandardRequest(bytes) with { Kind = PhotoKind.Panorama };

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(request),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_PanoramaWithTwoToOneRatio_Succeeds()
    {
        var bytes = RealImageFixtures.PanoramaJpeg(4000);
        var request = StandardRequest(bytes) with { Kind = PhotoKind.Panorama };

        var result = await _useCase.ExecuteAsync(request);

        AssertThreeVariantFiles(".jpg");
        Assert.Multiple(() =>
        {
            Assert.That(result.Kind, Is.EqualTo(PhotoKind.Panorama));
            Assert.That(result.Width, Is.EqualTo(4000));
            Assert.That(result.Height, Is.EqualTo(2000));
        });

        var (mediumWidth, mediumHeight) = RealImageFixtures.Dimensions(StoredVariant("medium.jpg"));
        var (thumbWidth, thumbHeight) = RealImageFixtures.Dimensions(StoredVariant("thumb.jpg"));
        Assert.Multiple(() =>
        {
            Assert.That(mediumWidth, Is.EqualTo(1280));
            Assert.That(mediumHeight, Is.EqualTo(640));
            Assert.That(thumbWidth, Is.EqualTo(400));
            Assert.That(thumbHeight, Is.EqualTo(200));
        });
    }

    [Test]
    public async Task ExecuteAsync_PanoramaRotatedToPortrait_ThrowsValidationFailed()
    {
        // IMG-07: 4000×2000 passes the storage-orientation 2:1 pre-check, but EXIF Orientation 6 turns
        // the displayed image into 2000×4000, so the use case must reject it after processing.
        var bytes = RealImageFixtures.JpegWithOrientation(4000, 2000, 6);
        var request = StandardRequest(bytes) with { Kind = PhotoKind.Panorama };

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(request),
            Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").EqualTo("VALIDATION_FAILED"));

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_PanoramaStoredPortraitWithOrientation6_IsNormalizedAndAccepted()
    {
        // M1 acceptance (IMG-05/IMG-07): stored 2000×4000 with EXIF Orientation 6 displays as a
        // 4000×2000 (2:1) panorama. Before the fix this valid panorama was rejected at the fast-guard,
        // which only accepted width ≈ 2 × height on the stored header and ignored the swapped display
        // orientation. The fast-guard now accepts either stored orientation and the panorama post-check
        // runs on the normalized original, so the upload succeeds in display space.
        var bytes = RealImageFixtures.JpegWithOrientation(2000, 4000, 6);
        var request = StandardRequest(bytes) with { Kind = PhotoKind.Panorama };

        var result = await _useCase.ExecuteAsync(request);

        AssertThreeVariantFiles(".jpg");
        Assert.Multiple(() =>
        {
            Assert.That(result.Kind, Is.EqualTo(PhotoKind.Panorama));
            Assert.That(result.Width, Is.EqualTo(4000), "IMG-05: Orientation 6 xoay 90° CW → hiển thị 4000×2000.");
            Assert.That(result.Height, Is.EqualTo(2000));
            Assert.That(RealImageFixtures.Dimensions(StoredOriginal(".jpg")), Is.EqualTo((4000, 2000)),
                "Original đã re-encode theo chiều hiển thị đã chuẩn hoá.");
            Assert.That(RealImageFixtures.Dimensions(StoredVariant("medium.jpg")), Is.EqualTo((1280, 640)));
            Assert.That(RealImageFixtures.Dimensions(StoredVariant("thumb.jpg")), Is.EqualTo((400, 200)));
        });

        await _photoRepository.Received(1).AddAsync(
            Arg.Is<RoomPhoto>(photo =>
                photo.Kind == PhotoKind.Panorama
                && photo.Width == 4000
                && photo.Height == 2000),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_JpegWithOrientation6_StoresUprightOriginalAndSwappedDimensions()
    {
        var result = await _useCase.ExecuteAsync(
            StandardRequest(RealImageFixtures.JpegWithOrientation(400, 200, 6)));

        AssertThreeVariantFiles(".jpg");
        var original = StoredOriginal(".jpg");
        var (width, height) = RealImageFixtures.Dimensions(original);

        Assert.Multiple(() =>
        {
            Assert.That(result.Width, Is.EqualTo(200), "IMG-05: Orientation 6 xoay 90° CW → chiều hiển thị 200×400.");
            Assert.That(result.Height, Is.EqualTo(400));
            Assert.That(width, Is.EqualTo(200), "Original đã re-encode đúng chiều hiển thị.");
            Assert.That(height, Is.EqualTo(400));
            Assert.That(ContainsAscii(original, "Exif"), Is.False, "Tag Orientation bị xóa cùng APP1.");
        });
    }

    [Test]
    public async Task ExecuteAsync_JpegWithCorruptHuffmanData_ThrowsUnsupportedMediaTypeWithoutStoring()
    {
        // IMG-08: container/marker chain is valid but the entropy data cannot decode to pixels.
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(StandardRequest(RealImageFixtures.JpegDecodeFailureCorruptHuffman())),
            Throws.TypeOf<UnsupportedMediaTypeException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_PngWithHeaderMismatchedData_ThrowsUnsupportedMediaTypeWithoutStoring()
    {
        // IMG-08: IHDR claims 800×600 while IDAT only holds 2×2 pixels.
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(
                StandardRequest(RealImageFixtures.PngDecodeFailureHeaderMismatch(), "mismatch.png")),
            Throws.TypeOf<UnsupportedMediaTypeException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ProcessorReturnsMalformedOutput_ThrowsUnsupportedMediaTypeWithoutStoring()
    {
        var garbage = new byte[] { 0x00, 0x01, 0x02 };
        var useCase = NewUseCase(
            _photoRepository,
            _storage,
            new StubImageProcessor(new ProcessedPhotoSet(
                Variant(garbage, 100, 100),
                Variant(garbage, 64, 64),
                Variant(garbage, 32, 32))));

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync(StandardRequest(RealImageFixtures.Jpeg(1600, 900))),
            Throws.TypeOf<UnsupportedMediaTypeException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ProcessorReturnsUnstrippedMetadata_ThrowsUnsupportedMediaTypeWithoutStoring()
    {
        // Defensive fail-closed check in the use case: an Original that still carries APP1 EXIF must be
        // rejected even when the medium/thumb renditions are valid JPEG files.
        var useCase = NewUseCase(
            _photoRepository,
            _storage,
            new StubImageProcessor(new ProcessedPhotoSet(
                Variant(ImageFixtures.JpegWithExif(), 400, 267),
                Variant(RealImageFixtures.Jpeg(128, 72), 128, 72),
                Variant(RealImageFixtures.Jpeg(64, 36), 64, 36))));

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync(StandardRequest(ImageFixtures.BaseJpeg())),
            Throws.TypeOf<UnsupportedMediaTypeException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ProcessorThrows_PropagatesAndStoresNothing()
    {
        var processor = Substitute.For<IImageProcessorPort>();
        processor.ProcessAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ProcessedPhotoSet>(new UnsupportedMediaTypeException("processing failed")));
        var useCase = NewUseCase(_photoRepository, _storage, processor);

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync(StandardRequest(RealImageFixtures.Jpeg(1600, 900))),
            Throws.TypeOf<UnsupportedMediaTypeException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_OriginalSaveFails_ThrowsWithoutDeletingOrInserting()
    {
        // IMG-10: the first save fails, so no key was stored, nothing can be rolled back and no row is created.
        _storage.SaveFailure = key =>
            key.Contains("/original.", StringComparison.Ordinal) ? new IOException("disk full") : null;

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(StandardRequest(RealImageFixtures.Jpeg(1600, 900))),
            Throws.TypeOf<IOException>().With.Property("Message").EqualTo("disk full"));

        Assert.Multiple(() =>
        {
            Assert.That(_storage.Files, Is.Empty);
            Assert.That(_storage.DeletedKeys, Is.Empty, "IMG-10: không có lệnh xoá nào được gọi.");
        });
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MediumSaveFails_DeletesOriginalAndDoesNotInsert()
    {
        // IMG-11: original already saved → the rollback must delete it before rethrowing.
        _storage.SaveFailure = key =>
            key.EndsWith("/medium.jpg", StringComparison.Ordinal) ? new IOException("disk full") : null;

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(StandardRequest(RealImageFixtures.Jpeg(1600, 900))),
            Throws.TypeOf<IOException>().With.Property("Message").EqualTo("disk full"));

        Assert.Multiple(() =>
        {
            Assert.That(_storage.Files, Is.Empty, "File original đã lưu phải bị dọn.");
            Assert.That(_storage.DeletedKeys, Has.Count.EqualTo(1));
            Assert.That(_storage.DeletedKeys.Single(), Does.EndWith("/original.jpg"));
        });
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ThumbSaveFails_DeletesOriginalAndMediumAndDoesNotInsert()
    {
        // IMG-12: original + medium already saved → the rollback must delete both before rethrowing.
        _storage.SaveFailure = key =>
            key.EndsWith("/thumb.jpg", StringComparison.Ordinal) ? new IOException("disk full") : null;

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(StandardRequest(RealImageFixtures.Jpeg(1600, 900))),
            Throws.TypeOf<IOException>().With.Property("Message").EqualTo("disk full"));

        Assert.Multiple(() =>
        {
            Assert.That(_storage.Files, Is.Empty, "Cả original và medium phải bị dọn.");
            Assert.That(_storage.DeletedKeys, Has.Count.EqualTo(2));
            Assert.That(_storage.DeletedKeys.Any(key => key.EndsWith("/original.jpg", StringComparison.Ordinal)), Is.True);
            Assert.That(_storage.DeletedKeys.Any(key => key.EndsWith("/medium.jpg", StringComparison.Ordinal)), Is.True);
        });
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_RepositoryFails_DeletesAllThreeStoredFiles()
    {
        // IMG-13: the three files exist when the INSERT fails → all three are deleted, INSERT error rethrown.
        _photoRepository
            .AddAsync(Arg.Any<RoomPhoto>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("db down"));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(StandardRequest(RealImageFixtures.Jpeg(1600, 900))),
            Throws.TypeOf<InvalidOperationException>().With.Property("Message").EqualTo("db down"));

        Assert.Multiple(() =>
        {
            Assert.That(_storage.Files, Is.Empty, "BR-MED-03: file phải bị xoá khi row không lưu được.");
            Assert.That(_storage.DeletedKeys, Has.Count.EqualTo(3), "IMG-13: original + medium + thumb đều bị dọn.");
            Assert.That(_storage.DeletedKeys, Is.Unique);
        });
    }

    [Test]
    public async Task ExecuteAsync_RepositoryInsertFailsAndCleanupFails_LogsFailuresAndRethrows()
    {
        // IMG-14: a failing rollback must log every key with the exception type and rethrow the INSERT error.
        var storage = Substitute.For<IPhotoStoragePort>();
        storage.GetPublicUrl(Arg.Any<string>()).Returns(call => "https://media.test/" + call.Arg<string>());
        storage.SaveAsync(Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        storage.DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new IOException("disk full"));

        var repository = NewRepository();
        repository.AddAsync(Arg.Any<RoomPhoto>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("db down"));
        var logger = new CapturingLogger<UploadPhotoUseCase>();
        using var processor = new SkiaImageProcessorAdapter(new MediaSettings());
        var useCase = NewUseCase(repository, storage, processor, logger);

        var exception = Assert.ThrowsAsync<InvalidOperationException>(
            async () => await useCase.ExecuteAsync(StandardRequest(RealImageFixtures.Jpeg(1600, 900))));

        Assert.Multiple(() =>
        {
            Assert.That(exception.Message, Is.EqualTo("db down"), "Phải ném lại đúng lỗi INSERT gốc.");
            Assert.That(logger.Entries, Is.Not.Empty, "Lỗi xoá file phải được log.");

            var warnings = logger.Entries.Where(entry => entry.Level == LogLevel.Warning).ToList();
            Assert.That(warnings, Has.Count.EqualTo(3), "Mỗi key xoá thất bại có một cảnh báo.");
            Assert.That(warnings.All(entry =>
                    entry.Message.Contains("IOException", StringComparison.Ordinal)
                    && entry.Message.Contains("rooms/", StringComparison.Ordinal)),
                Is.True);
            Assert.That(warnings.All(entry => entry.Exception is InvalidOperationException), Is.True);
        });
        await storage.Received(3).DeleteAsync(
            Arg.Is<string>(key => key.Contains("rooms/", StringComparison.Ordinal)),
            Arg.Is<CancellationToken>(token => token == CancellationToken.None));
    }

    [Test]
    public async Task ExecuteAsync_CancelledBetweenSaves_CleansUpWithNonCancelledToken()
    {
        // IMG-17: the request is cancelled during the second save; the first key must still be deleted
        // with CancellationToken.None and the OperationCanceledException must propagate.
        var storage = Substitute.For<IPhotoStoragePort>();
        storage.GetPublicUrl(Arg.Any<string>()).Returns(call => "https://media.test/" + call.Arg<string>());
        var saveCount = 0;
        storage.SaveAsync(Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(_ => Interlocked.Increment(ref saveCount) == 1
                ? Task.CompletedTask
                : Task.FromException(new OperationCanceledException("upload cancelled")));
        var useCase = NewUseCase(_photoRepository, storage, _processor);

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync(StandardRequest(RealImageFixtures.Jpeg(1600, 900))),
            Throws.TypeOf<OperationCanceledException>());

        await storage.Received(1).DeleteAsync(
            Arg.Is<string>(key => key.EndsWith("/original.jpg", StringComparison.Ordinal)),
            Arg.Is<CancellationToken>(token => token == CancellationToken.None));
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_NonSeekableStream_IsBufferedAndAccepted()
    {
        var bytes = RealImageFixtures.Jpeg(640, 480);
        var request = new UploadPhotoRequest(
            "landlord-1", PhotoKind.Standard, "stream.jpg",
            new NonSeekableStream(new MemoryStream(bytes)), bytes.Length);

        var result = await _useCase.ExecuteAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(result.Width, Is.EqualTo(640));
            Assert.That(result.Height, Is.EqualTo(480));
            Assert.That(_storage.Files, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public async Task ExecuteAsync_AdminLockedLandlord_ThrowsAccountLockedWithoutStoring()
    {
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(RoomToRentRadarUnitTests.Application.Admin.AdminModerationTestData.Landlord(
                "landlord-1", isLockedByAdmin: true));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(StandardRequest(RealImageFixtures.Jpeg(640, 480))),
            Throws.TypeOf<AccountLockedException>());

        Assert.That(_storage.Files, Is.Empty);
        await _photoRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_EmptyUploader_ThrowsDomainValidation()
    {
        var request = StandardRequest(AppTestData.Jpeg()) with { UserId = "  " };

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(request),
            Throws.TypeOf<DomainValidationException>());
    }

    private static ReadOnlySpan<byte> JpegMagic => [0xFF, 0xD8, 0xFF];

    private static ReadOnlySpan<byte> PngMagic => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static IRoomPhotoRepository NewRepository()
    {
        var repository = Substitute.For<IRoomPhotoRepository>();
        repository.AddAsync(Arg.Any<RoomPhoto>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        return repository;
    }

    private UploadPhotoUseCase NewUseCase(
        IRoomPhotoRepository repository,
        IPhotoStoragePort storage,
        IImageProcessorPort processor,
        ILogger<UploadPhotoUseCase>? logger = null) =>
        new(repository, storage, processor, _users, _clock, logger ?? NullLogger<UploadPhotoUseCase>.Instance);

    private static UploadPhotoRequest StandardRequest(byte[] bytes, string fileName = "photo.jpg") =>
        new("landlord-1", PhotoKind.Standard, fileName, new MemoryStream(bytes), bytes.Length);

    private static ProcessedPhotoVariant Variant(byte[] bytes, int width, int height) =>
        new(bytes, "image/jpeg", ".jpg", width, height);

    /// <summary>Asserts the T03.3 3-file contract: exactly one original, medium.jpg and thumb.jpg under one photo id.</summary>
    private void AssertThreeVariantFiles(string originalExtension)
    {
        Assert.That(_storage.Files, Has.Count.EqualTo(3), "original + medium + thumb là ba file vật lý.");
        Assert.That(_storage.Files.Keys, Is.Unique);

        foreach (var key in _storage.Files.Keys)
        {
            Assert.That(key, Does.Match(@"^rooms/\d{4}/\d{2}/[0-9a-f]{32}/(original\.(jpg|png)|medium\.jpg|thumb\.jpg)$"),
                "Storage key: rooms/{yyyy}/{MM}/{photoId}/{variant}.");
        }

        var originalKeys = _storage.Files.Keys
            .Where(key => key.Contains("/original", StringComparison.Ordinal))
            .ToList();
        Assert.Multiple(() =>
        {
            Assert.That(originalKeys, Has.Count.EqualTo(1));
            Assert.That(originalKeys[0], Does.EndWith("/original" + originalExtension));
            Assert.That(_storage.Files.Keys.Count(key => key.EndsWith("/medium.jpg", StringComparison.Ordinal)), Is.EqualTo(1));
            Assert.That(_storage.Files.Keys.Count(key => key.EndsWith("/thumb.jpg", StringComparison.Ordinal)), Is.EqualTo(1));
        });
    }

    private string KeyEndingWith(string suffix) =>
        _storage.Files.Keys.Single(key => key.EndsWith(suffix, StringComparison.Ordinal));

    private byte[] StoredOriginal(string extension) =>
        _storage.Files[KeyEndingWith("/original" + extension)];

    private byte[] StoredVariant(string fileName) =>
        _storage.Files[KeyEndingWith("/" + fileName)];

    private static void AssertNoMetadataStrings(byte[] bytes, string variantName)
    {
        Assert.Multiple(() =>
        {
            Assert.That(ContainsAscii(bytes, "Exif"), Is.False, $"{variantName}: APP1 EXIF phải bị loại bỏ.");
            Assert.That(ContainsAscii(bytes, "GPS"), Is.False, $"{variantName}: GPS phải bị loại bỏ.");
            Assert.That(ContainsAscii(bytes, "GPSLatitude"), Is.False, $"{variantName}: GPSLatitude phải bị loại bỏ.");
            Assert.That(ContainsAscii(bytes, "xmpmeta"), Is.False, $"{variantName}: XMP phải bị loại bỏ.");
            Assert.That(ContainsAscii(bytes, "Photoshop"), Is.False, $"{variantName}: IPTC/Photoshop phải bị loại bỏ.");
        });
    }

    private static bool ContainsAscii(byte[] data, string text) =>
        data.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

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

    private sealed class StubImageProcessor(ProcessedPhotoSet output) : IImageProcessorPort
    {
        public Task<ProcessedPhotoSet> ProcessAsync(ReadOnlyMemory<byte> input, CancellationToken ct = default) =>
            Task.FromResult(output);
    }
}
