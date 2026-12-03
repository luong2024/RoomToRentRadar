using System.Text;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Infrastructure.Adapters.Media;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadarUnitTests.Fixtures.Images;
using SkiaSharp;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// T03.3 / NFR-03 / ADR-008: the SkiaSharp rendition pipeline must decode the REAL pixels fail-closed,
/// normalize the EXIF Orientation into every variant, keep a metadata-free <c>original</c> and emit
/// budgeted JPEG <c>medium</c> (≤ 1280 px long edge / 300,000 B) and <c>thumb</c> (≤ 400 px / 60,000 B)
/// renditions. Covers scenarios IMG-01..IMG-08 and IMG-18 of implementation_plan.md §4; the fixtures
/// are generated in memory by <see cref="RealImageFixtures"/> so every test decodes real pixels.
/// </summary>
/// <remarks>
/// LIMITATION (IMG-18): direct observation of the concurrent-decode ceiling is not exposed in
/// production (no counter); the <c>SemaphoreSlim</c> gate is the structural guarantee and the
/// concurrency tests prove contention safety + pre-cancellation behavior only.
/// </remarks>
[TestFixture]
public class SkiaImageProcessorAdapterTests
{
    private static SkiaImageProcessorAdapter NewAdapter(int maxConcurrent = 4) =>
        new(new MediaSettings { MaxConcurrentImageProcessing = maxConcurrent });

    // ------------------------------------------------------------------ IMG-01 / IMG-02

    [Test]
    public async Task ProcessAsync_LargeJpeg_ProducesBudgetedThreeVariantSet()
    {
        // IMG-01: the one 12 MP input of this fixture set; everything else stays well below it.
        var input = RealImageFixtures.Jpeg(4000, 3000);
        using var adapter = NewAdapter();

        var set = await adapter.ProcessAsync(input);

        Assert.Multiple(() =>
        {
            Assert.That(set.Original.Extension, Is.EqualTo(".jpg"));
            Assert.That(set.Original.ContentType, Is.EqualTo("image/jpeg"));
            Assert.That(set.Original.Width, Is.EqualTo(4000));
            Assert.That(set.Original.Height, Is.EqualTo(3000));
            Assert.That(set.Medium.Extension, Is.EqualTo(".jpg"));
            Assert.That(set.Medium.ContentType, Is.EqualTo("image/jpeg"));
            Assert.That(set.Medium.Width, Is.EqualTo(1280));
            Assert.That(set.Medium.Height, Is.EqualTo(960));
            Assert.That(set.Medium.Bytes.Length, Is.LessThanOrEqualTo(PhotoFileRules.MaxMediumBytes));
            Assert.That(set.Thumb.Extension, Is.EqualTo(".jpg"));
            Assert.That(set.Thumb.ContentType, Is.EqualTo("image/jpeg"));
            Assert.That(set.Thumb.Width, Is.EqualTo(400));
            Assert.That(set.Thumb.Height, Is.EqualTo(300));
            Assert.That(set.Thumb.Bytes.Length, Is.LessThanOrEqualTo(PhotoFileRules.MaxThumbBytes));
            Assert.That(RealImageFixtures.Dimensions(set.Original.Bytes.ToArray()), Is.EqualTo((4000, 3000)));
            Assert.That(RealImageFixtures.Dimensions(set.Medium.Bytes.ToArray()), Is.EqualTo((1280, 960)));
            Assert.That(RealImageFixtures.Dimensions(set.Thumb.Bytes.ToArray()), Is.EqualTo((400, 300)));
        });

        AssertStructureClean(set.Original.Bytes.ToArray(), ".jpg", 4000, 3000, "original");
        AssertStructureClean(set.Medium.Bytes.ToArray(), ".jpg", 1280, 960, "medium");
        AssertStructureClean(set.Thumb.Bytes.ToArray(), ".jpg", 400, 300, "thumb");
    }

    [Test]
    public async Task ProcessAsync_PngWithAlpha_KeepsAlphaInOriginalAndFlattensRenditionsToWhite()
    {
        // IMG-02: the fixture's left 40 % of columns is fully transparent (alpha = 0).
        var input = RealImageFixtures.Png(1600, 900, withTransparentArea: true);
        using var adapter = NewAdapter();

        var set = await adapter.ProcessAsync(input);

        Assert.Multiple(() =>
        {
            Assert.That(set.Original.Extension, Is.EqualTo(".png"));
            Assert.That(set.Original.ContentType, Is.EqualTo("image/png"));
            Assert.That(set.Original.Width, Is.EqualTo(1600));
            Assert.That(set.Original.Height, Is.EqualTo(900));
            Assert.That(set.Medium.Extension, Is.EqualTo(".jpg"));
            Assert.That(set.Medium.Width, Is.EqualTo(1280));
            Assert.That(set.Medium.Height, Is.EqualTo(720));
            Assert.That(set.Thumb.Extension, Is.EqualTo(".jpg"));
            Assert.That(set.Thumb.Width, Is.EqualTo(400));
            Assert.That(set.Thumb.Height, Is.EqualTo(225));
        });
        AssertRenditionBudget(set.Medium, set.Thumb);

        using (var original = Decode(set.Original.Bytes))
        {
            var transparent = original.GetPixel(1600 / 5, 900 / 2);
            Assert.That(transparent.Alpha, Is.EqualTo(0), "The stored original must keep the PNG alpha channel.");
        }

        using (var medium = Decode(set.Medium.Bytes))
        {
            AssertApproximately(
                AverageColor(medium, 1280 / 5, 720 / 2), SKColors.White, 25,
                "medium: the transparent area must be flattened onto white");
        }

        using (var thumb = Decode(set.Thumb.Bytes))
        {
            AssertApproximately(
                AverageColor(thumb, 400 / 5, 225 / 2), SKColors.White, 25,
                "thumb: the transparent area must be flattened onto white");
        }

        AssertStructureClean(set.Original.Bytes.ToArray(), ".png", 1600, 900, "original");
        AssertStructureClean(set.Medium.Bytes.ToArray(), ".jpg", 1280, 720, "medium");
        AssertStructureClean(set.Thumb.Bytes.ToArray(), ".jpg", 400, 225, "thumb");
    }

    // ------------------------------------------------------------------ IMG-03

    [TestCase("jpeg-exif")]
    [TestCase("jpeg-xmp")]
    [TestCase("jpeg-iptc")]
    [TestCase("jpeg-comment")]
    [TestCase("png-exif")]
    [TestCase("png-text")]
    public async Task ProcessAsync_InputWithPrivateMetadata_StripsEveryVariant(string fixture)
    {
        // IMG-03: the committed base image carries the metadata; the stored files must not.
        var input = CreateMetadataFixture(fixture);
        using var adapter = NewAdapter();

        var set = await adapter.ProcessAsync(input);

        var variants = new[]
        {
            ("original", set.Original),
            ("medium", set.Medium),
            ("thumb", set.Thumb)
        };

        foreach (var (label, variant) in variants)
        {
            var bytes = variant.Bytes.ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(ContainsAscii(bytes, "Exif"), Is.False, $"{label}: EXIF marker must be stripped.");
                Assert.That(ContainsAscii(bytes, "GPS"), Is.False, $"{label}: GPS payload must be stripped.");
                Assert.That(ContainsAscii(bytes, "xmpmeta"), Is.False, $"{label}: XMP must be stripped.");
                Assert.That(ContainsAscii(bytes, "Photoshop 3.0"), Is.False, $"{label}: IPTC must be stripped.");
                Assert.That(ContainsAscii(bytes, "eXIf"), Is.False, $"{label}: PNG eXIf chunk must be stripped.");
                Assert.That(ContainsAscii(bytes, "tEXt"), Is.False, $"{label}: PNG tEXt chunk must be stripped.");
                Assert.That(ContainsAscii(bytes, "zTXt"), Is.False, $"{label}: PNG zTXt chunk must be stripped.");
                Assert.That(ContainsAscii(bytes, "iTXt"), Is.False, $"{label}: PNG iTXt chunk must be stripped.");
            });
            AssertStructureClean(bytes, variant.Extension, variant.Width, variant.Height, label);
        }
    }

    // ------------------------------------------------------------------ IMG-04

    [Test]
    public async Task ProcessAsync_HighNoiseImage_AdaptiveEncoderMeetsRenditionBudgets()
    {
        // IMG-04: dense high-frequency content forces the quality ladder and possibly the 0.85x
        // shrink steps. The renditions must still respect the byte ceilings and dimension caps.
        var input = RealImageFixtures.NoiseJpeg(2400, 1800);
        using var adapter = NewAdapter();

        var set = await adapter.ProcessAsync(input);

        AssertRenditionBudget(set.Medium, set.Thumb);
        AssertDecodes(set.Medium, "medium");
        AssertDecodes(set.Thumb, "thumb");

        AssertStructureClean(set.Medium.Bytes.ToArray(), ".jpg", set.Medium.Width, set.Medium.Height, "medium");
        AssertStructureClean(set.Thumb.Bytes.ToArray(), ".jpg", set.Thumb.Width, set.Thumb.Height, "thumb");

        // LIMITATION (NOT RUN, reported to Lead/QA): the terminal-failure branch — quality floor AND
        // all three 0.85x shrink steps still over budget -> DomainValidationException(VALIDATION_FAILED)
        // — is intentionally not exercised here. A deterministic input guaranteed to exhaust the whole
        // ladder cannot be built at reasonable runtime/size; the guard exists in the adapter and is
        // recorded as NOT RUN instead of being faked with a test-only hook.
    }

    // ------------------------------------------------------------------ IMG-05

    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    [TestCase(6)]
    [TestCase(7)]
    [TestCase(8)]
    public async Task ProcessAsync_JpegWithExifOrientation_NormalizesEveryVariant(int orientation)
    {
        // IMG-05: stored quadrants are TL=Red, TR=Green(Lime), BL=Blue, BR=Yellow; the EXIF tag says
        // how the display must be transformed. Orientations 5..8 also swap width/height.
        const int storedWidth = 320;
        const int storedHeight = 200;
        var swapsAxes = orientation is >= 5 and <= 8;
        var expectedWidth = swapsAxes ? storedHeight : storedWidth;
        var expectedHeight = swapsAxes ? storedWidth : storedHeight;
        var (expectedTopLeft, expectedTopRight, expectedBottomLeft, expectedBottomRight) =
            ExpectedDisplayCorners(orientation);

        var input = RealImageFixtures.JpegWithOrientation(storedWidth, storedHeight, orientation);
        using var adapter = NewAdapter();

        var set = await adapter.ProcessAsync(input);

        var variants = new[]
        {
            ("original", set.Original),
            ("medium", set.Medium),
            ("thumb", set.Thumb)
        };

        foreach (var (label, variant) in variants)
        {
            var bytes = variant.Bytes.ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(variant.Width, Is.EqualTo(expectedWidth), $"{label}: width must follow the EXIF orientation.");
                Assert.That(variant.Height, Is.EqualTo(expectedHeight), $"{label}: height must follow the EXIF orientation.");
                Assert.That(RealImageFixtures.Dimensions(bytes), Is.EqualTo((expectedWidth, expectedHeight)), label);
                Assert.That(ContainsAscii(bytes, "Exif"), Is.False, $"{label}: the EXIF header must be stripped.");
                Assert.That(ContainsAscii(bytes, "Orientation"), Is.False, $"{label}: no Orientation tag may survive.");
            });

            using var bitmap = Decode(variant.Bytes);
            AssertQuadrantColors(
                bitmap, label, expectedTopLeft, expectedTopRight, expectedBottomLeft, expectedBottomRight);
            AssertStructureClean(bytes, variant.Extension, expectedWidth, expectedHeight, label);
        }
    }

    [Test]
    public async Task ProcessAsync_PngWithExifOrientation_ReencodesPngOriginalUpright()
    {
        // IMG-05 (PNG): a real eXIf chunk directly after IHDR carries the bare little-endian TIFF
        // Orientation tag. Whether SKCodec surfaces it depends on the platform PNG decoder; when it
        // does not, the orientation-normalized PNG re-encode branch is unreachable for PNG inputs and
        // the test is skipped honestly rather than asserting behaviour no platform can reach.
        var png = RealImageFixtures.PngWithOrientation(320, 200, 6);
        if (RealImageFixtures.ReadOrigin(png) == SKEncodedOrigin.TopLeft)
        {
            Assert.Ignore("SkiaSharp 3.119.4 does not read PNG eXIf; PNG orientation-normalized re-encode branch is unreachable for PNG inputs");
        }

        using var adapter = NewAdapter();

        var set = await adapter.ProcessAsync(png);

        Assert.Multiple(() =>
        {
            Assert.That(set.Original.Extension, Is.EqualTo(".png"));
            Assert.That(set.Original.ContentType, Is.EqualTo("image/png"));
            Assert.That(set.Original.Width, Is.EqualTo(200), "IMG-05: Orientation 6 xoay 90° CW → hiển thị 200×320.");
            Assert.That(set.Original.Height, Is.EqualTo(320));
            Assert.That(RealImageFixtures.Dimensions(set.Original.Bytes.ToArray()), Is.EqualTo((200, 320)),
                "original: PNG được re-encode theo đúng chiều hiển thị.");
            Assert.That(ContainsAscii(set.Original.Bytes.ToArray(), "eXIf"), Is.False,
                "original: chunk eXIf không được sống sót qua re-encode.");
        });
        AssertRenditionBudget(set.Medium, set.Thumb);
        Assert.Multiple(() =>
        {
            Assert.That(set.Medium.Width, Is.EqualTo(200));
            Assert.That(set.Medium.Height, Is.EqualTo(320));
            Assert.That(set.Thumb.Width, Is.EqualTo(200));
            Assert.That(set.Thumb.Height, Is.EqualTo(320));
            Assert.That(RealImageFixtures.Dimensions(set.Medium.Bytes.ToArray()), Is.EqualTo((200, 320)));
            Assert.That(RealImageFixtures.Dimensions(set.Thumb.Bytes.ToArray()), Is.EqualTo((200, 320)));
        });

        AssertStructureClean(set.Original.Bytes.ToArray(), ".png", 200, 320, "original");
        AssertStructureClean(set.Medium.Bytes.ToArray(), ".jpg", 200, 320, "medium");
        AssertStructureClean(set.Thumb.Bytes.ToArray(), ".jpg", 200, 320, "thumb");
    }

    // ------------------------------------------------------------------ IMG-06

    [TestCase(true)]
    [TestCase(false)]
    public async Task ProcessAsync_ImageSmallerThanCaps_IsNeverUpscaled(bool jpegInput)
    {
        // IMG-06: 320x240 is below both caps, so all three variants keep the source size.
        var input = jpegInput ? RealImageFixtures.Jpeg(320, 240) : RealImageFixtures.Png(320, 240);
        var expectedExtension = jpegInput ? ".jpg" : ".png";
        using var adapter = NewAdapter();

        var set = await adapter.ProcessAsync(input);

        Assert.Multiple(() =>
        {
            Assert.That(set.Original.Extension, Is.EqualTo(expectedExtension));
            Assert.That(set.Original.Width, Is.EqualTo(320));
            Assert.That(set.Original.Height, Is.EqualTo(240));
            Assert.That(set.Medium.Extension, Is.EqualTo(".jpg"));
            Assert.That(set.Medium.Width, Is.EqualTo(320), "medium must not upscale a smaller source.");
            Assert.That(set.Medium.Height, Is.EqualTo(240));
            Assert.That(set.Thumb.Extension, Is.EqualTo(".jpg"));
            Assert.That(set.Thumb.Width, Is.EqualTo(320), "thumb must not upscale a smaller source.");
            Assert.That(set.Thumb.Height, Is.EqualTo(240));
        });
        AssertRenditionBudget(set.Medium, set.Thumb);
        AssertDecodes(set.Original, "original");
        AssertDecodes(set.Medium, "medium");
        AssertDecodes(set.Thumb, "thumb");

        AssertStructureClean(set.Original.Bytes.ToArray(), expectedExtension, 320, 240, "original");
        AssertStructureClean(set.Medium.Bytes.ToArray(), ".jpg", 320, 240, "medium");
        AssertStructureClean(set.Thumb.Bytes.ToArray(), ".jpg", 320, 240, "thumb");
    }

    // ------------------------------------------------------------------ IMG-07

    [Test]
    public async Task ProcessAsync_Panorama_KeepsTwoToOneAspectRatioInEveryVariant()
    {
        // IMG-07: 4000x2000 (2:1) must stay 2:1 after the long-edge caps are applied.
        using var adapter = NewAdapter();

        var jpeg = await adapter.ProcessAsync(RealImageFixtures.PanoramaJpeg(4000));
        Assert.Multiple(() =>
        {
            Assert.That(jpeg.Original.Extension, Is.EqualTo(".jpg"));
            Assert.That(jpeg.Original.Width, Is.EqualTo(4000));
            Assert.That(jpeg.Original.Height, Is.EqualTo(2000));
            Assert.That(jpeg.Medium.Width, Is.EqualTo(1280));
            Assert.That(jpeg.Medium.Height, Is.EqualTo(640));
            Assert.That(jpeg.Thumb.Width, Is.EqualTo(400));
            Assert.That(jpeg.Thumb.Height, Is.EqualTo(200));
            Assert.That(PhotoFileRules.IsPanoramaRatio(jpeg.Original.Width, jpeg.Original.Height), Is.True);
        });
        AssertRenditionBudget(jpeg.Medium, jpeg.Thumb);

        var png = await adapter.ProcessAsync(RealImageFixtures.PanoramaPng(4000));
        Assert.Multiple(() =>
        {
            Assert.That(png.Original.Extension, Is.EqualTo(".png"));
            Assert.That(png.Original.ContentType, Is.EqualTo("image/png"));
            Assert.That(png.Original.Width, Is.EqualTo(4000));
            Assert.That(png.Original.Height, Is.EqualTo(2000));
            Assert.That(png.Medium.Width, Is.EqualTo(1280));
            Assert.That(png.Medium.Height, Is.EqualTo(640));
            Assert.That(png.Thumb.Width, Is.EqualTo(400));
            Assert.That(png.Thumb.Height, Is.EqualTo(200));
        });
        AssertRenditionBudget(png.Medium, png.Thumb);

        AssertStructureClean(jpeg.Original.Bytes.ToArray(), ".jpg", 4000, 2000, "jpeg original");
        AssertStructureClean(jpeg.Medium.Bytes.ToArray(), ".jpg", 1280, 640, "jpeg medium");
        AssertStructureClean(jpeg.Thumb.Bytes.ToArray(), ".jpg", 400, 200, "jpeg thumb");
        AssertStructureClean(png.Original.Bytes.ToArray(), ".png", 4000, 2000, "png original");
        AssertStructureClean(png.Medium.Bytes.ToArray(), ".jpg", 1280, 640, "png medium");
        AssertStructureClean(png.Thumb.Bytes.ToArray(), ".jpg", 400, 200, "png thumb");
    }

    // ------------------------------------------------------------------ IMG-08

    [Test]
    public async Task ProcessAsync_ValidContainerWithCorruptPixels_ThrowsUnsupportedMediaType()
    {
        // IMG-08: both fixtures pass ImageStructureValidator (segment lengths / CRC / EOI intact) but
        // the native decoder cannot produce pixels, so the adapter must fail closed with 415.
        using var adapter = NewAdapter();

        await Assert.ThatAsync(
            async () => { await adapter.ProcessAsync(RealImageFixtures.JpegDecodeFailureCorruptHuffman()); },
            Throws.TypeOf<UnsupportedMediaTypeException>());

        await Assert.ThatAsync(
            async () => { await adapter.ProcessAsync(RealImageFixtures.PngDecodeFailureHeaderMismatch()); },
            Throws.TypeOf<UnsupportedMediaTypeException>());
    }

    [Test]
    public async Task ProcessAsync_JpegBeyondDimensionCap_ThrowsValidationFailed()
    {
        // IMG-08 (adapter-level pixel caps): the header declares 16,385 px > PhotoFileRules.MaxDimensionPx.
        using var adapter = NewAdapter();
        var input = ImageFixtures.Jpeg(16_385, 100);

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            async () => { await adapter.ProcessAsync(input); });

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    // ------------------------------------------------------------------ IMG-18

    [Test]
    public async Task ProcessAsync_SixConcurrentCallsBehindTwoSlotGate_AllSucceed()
    {
        // IMG-18: the concurrency bound is structural (a SemaphoreSlim inside the adapter).
        // LIMITATION — direct observation of the concurrent-decode ceiling is not exposed in production
        // (no counter); the SemaphoreSlim gate is the structural guarantee and this test proves
        // contention safety + pre-cancellation behavior only: six simultaneous calls against a
        // two-slot gate must all finish with valid, budgeted output.
        using var adapter = NewAdapter(maxConcurrent: 2);
        var input = RealImageFixtures.Jpeg(800, 600);

        var tasks = Enumerable.Range(0, 6)
            .Select(_ => adapter.ProcessAsync(input))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.That(results, Has.Length.EqualTo(6));
        Assert.Multiple(() =>
        {
            foreach (var set in results)
            {
                Assert.That(set, Is.Not.Null);
                Assert.That(set.Medium.Bytes.Length, Is.LessThanOrEqualTo(PhotoFileRules.MaxMediumBytes));
                Assert.That(set.Thumb.Bytes.Length, Is.LessThanOrEqualTo(PhotoFileRules.MaxThumbBytes));
                Assert.That(Math.Max(set.Medium.Width, set.Medium.Height), Is.LessThanOrEqualTo(PhotoFileRules.MediumMaxLongEdgePx));
                Assert.That(Math.Max(set.Thumb.Width, set.Thumb.Height), Is.LessThanOrEqualTo(PhotoFileRules.ThumbMaxLongEdgePx));
            }
        });
    }

    [Test]
    public async Task ProcessAsync_MaxConcurrencyNonPositive_FallsBackAndSucceeds()
    {
        // IMG-18: MediaSettings documents that values ≤ 0 fall back to the default of 4; a zero-slot
        // gate would deadlock every upload, so a misconfigured app must still process the image.
        using var adapter = new SkiaImageProcessorAdapter(new MediaSettings { MaxConcurrentImageProcessing = 0 });

        var set = await adapter.ProcessAsync(RealImageFixtures.Jpeg(320, 240));

        Assert.Multiple(() =>
        {
            Assert.That(set.Medium.Width, Is.EqualTo(320), "IMG-06: 320×240 is below the caps, so medium must not upscale.");
            Assert.That(set.Medium.Height, Is.EqualTo(240));
            Assert.That(set.Thumb.Width, Is.EqualTo(320), "IMG-06: thumb must not upscale either.");
            Assert.That(set.Thumb.Height, Is.EqualTo(240));
            Assert.That(RealImageFixtures.Dimensions(set.Medium.Bytes.ToArray()), Is.EqualTo((320, 240)));
        });
    }

    [Test]
    public async Task ProcessAsync_PreCancelledToken_ThrowsOperationCanceled()
    {
        // IMG-18: a call that is already cancelled must not enter the pipeline.
        using var adapter = NewAdapter();
        var input = RealImageFixtures.Jpeg(320, 240);
        var cancelled = new CancellationToken(canceled: true);

        await Assert.ThatAsync(
            async () => { await adapter.ProcessAsync(input, cancelled); },
            Throws.InstanceOf<OperationCanceledException>());
    }

    // ------------------------------------------------------------------ shared helpers

    private static byte[] CreateMetadataFixture(string fixture) => fixture switch
    {
        "jpeg-exif" => ImageFixtures.JpegWithExif(),
        "jpeg-xmp" => ImageFixtures.JpegWithXmp(),
        "jpeg-iptc" => ImageFixtures.JpegWithIptc(),
        "jpeg-comment" => ImageFixtures.JpegWithComment(),
        "png-exif" => ImageFixtures.PngWithExif(),
        "png-text" => ImageFixtures.PngWithText(),
        _ => throw new ArgumentOutOfRangeException(nameof(fixture), fixture, "Unknown metadata fixture."),
    };

    /// <summary>Display-space corner colors after applying EXIF orientation 2..8 to the stored quadrants.</summary>
    private static (SKColor TopLeft, SKColor TopRight, SKColor BottomLeft, SKColor BottomRight)
        ExpectedDisplayCorners(int orientation) => orientation switch
    {
        2 => (SKColors.Lime, SKColors.Red, SKColors.Yellow, SKColors.Blue),      // mirror horizontal
        3 => (SKColors.Yellow, SKColors.Blue, SKColors.Lime, SKColors.Red),      // rotate 180
        4 => (SKColors.Blue, SKColors.Yellow, SKColors.Red, SKColors.Lime),      // mirror vertical
        5 => (SKColors.Red, SKColors.Blue, SKColors.Lime, SKColors.Yellow),      // transpose
        6 => (SKColors.Blue, SKColors.Red, SKColors.Yellow, SKColors.Lime),      // rotate 90 CW
        7 => (SKColors.Yellow, SKColors.Lime, SKColors.Blue, SKColors.Red),      // transverse
        8 => (SKColors.Lime, SKColors.Yellow, SKColors.Red, SKColors.Blue),      // rotate 270 CW
        _ => throw new ArgumentOutOfRangeException(nameof(orientation), orientation, "Expected orientation 2..8."),
    };

    private static void AssertQuadrantColors(
        SKBitmap bitmap,
        string label,
        SKColor topLeft,
        SKColor topRight,
        SKColor bottomLeft,
        SKColor bottomRight)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        Assert.Multiple(() =>
        {
            AssertApproximately(AverageColor(bitmap, width / 4, height / 4), topLeft, 40, $"{label}: display top-left");
            AssertApproximately(AverageColor(bitmap, width * 3 / 4, height / 4), topRight, 40, $"{label}: display top-right");
            AssertApproximately(AverageColor(bitmap, width / 4, height * 3 / 4), bottomLeft, 40, $"{label}: display bottom-left");
            AssertApproximately(AverageColor(bitmap, width * 3 / 4, height * 3 / 4), bottomRight, 40, $"{label}: display bottom-right");
        });
    }

    private static void AssertApproximately(SKColor actual, SKColor expected, int tolerance, string message)
    {
        Assert.Multiple(() =>
        {
            Assert.That((int)actual.Red, Is.InRange(expected.Red - tolerance, expected.Red + tolerance), $"{message}: red");
            Assert.That((int)actual.Green, Is.InRange(expected.Green - tolerance, expected.Green + tolerance), $"{message}: green");
            Assert.That((int)actual.Blue, Is.InRange(expected.Blue - tolerance, expected.Blue + tolerance), $"{message}: blue");
        });
    }

    /// <summary>Mean color of a square patch centered on the sample point (avoids single-pixel noise).</summary>
    private static SKColor AverageColor(SKBitmap bitmap, int centerX, int centerY, int radius = 4)
    {
        long red = 0;
        long green = 0;
        long blue = 0;
        long alpha = 0;
        var count = 0;
        var top = Math.Max(0, centerY - radius);
        var bottom = Math.Min(bitmap.Height - 1, centerY + radius);
        var left = Math.Max(0, centerX - radius);
        var right = Math.Min(bitmap.Width - 1, centerX + radius);

        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                var color = bitmap.GetPixel(x, y);
                red += color.Red;
                green += color.Green;
                blue += color.Blue;
                alpha += color.Alpha;
                count++;
            }
        }

        return new SKColor((byte)(red / count), (byte)(green / count), (byte)(blue / count), (byte)(alpha / count));
    }

    private static SKBitmap Decode(ReadOnlyMemory<byte> bytes) =>
        SKBitmap.Decode(bytes.Span)
            ?? throw new InvalidOperationException("The emitted rendition must decode with SkiaSharp.");

    private static void AssertDecodes(ProcessedPhotoVariant variant, string label)
    {
        using var bitmap = Decode(variant.Bytes);
        Assert.Multiple(() =>
        {
            Assert.That(bitmap.Width, Is.EqualTo(variant.Width), $"{label}: decoded width must match the variant.");
            Assert.That(bitmap.Height, Is.EqualTo(variant.Height), $"{label}: decoded height must match the variant.");
        });
    }

    private static void AssertRenditionBudget(ProcessedPhotoVariant medium, ProcessedPhotoVariant thumb)
    {
        Assert.Multiple(() =>
        {
            Assert.That(medium.Extension, Is.EqualTo(".jpg"));
            Assert.That(medium.ContentType, Is.EqualTo("image/jpeg"));
            Assert.That(Math.Max(medium.Width, medium.Height), Is.LessThanOrEqualTo(PhotoFileRules.MediumMaxLongEdgePx));
            Assert.That(medium.Bytes.Length, Is.LessThanOrEqualTo(PhotoFileRules.MaxMediumBytes));
            Assert.That(thumb.Extension, Is.EqualTo(".jpg"));
            Assert.That(thumb.ContentType, Is.EqualTo("image/jpeg"));
            Assert.That(Math.Max(thumb.Width, thumb.Height), Is.LessThanOrEqualTo(PhotoFileRules.ThumbMaxLongEdgePx));
            Assert.That(thumb.Bytes.Length, Is.LessThanOrEqualTo(PhotoFileRules.MaxThumbBytes));
        });
    }

    private static void AssertStructureClean(byte[] bytes, string extension, int width, int height, string label)
    {
        ImageStructure? structure = null;
        var parsed = extension == ".png"
            ? ImageStructureValidator.TryParsePng(bytes, out structure)
            : ImageStructureValidator.TryParseJpeg(bytes, out structure);

        Assert.Multiple(() =>
        {
            Assert.That(parsed, Is.True, $"{label}: the variant must re-parse with ImageStructureValidator.");
            Assert.That(structure, Is.Not.Null, label);
            var parsedStructure = structure!;
            Assert.That(parsedStructure.EndOffset, Is.EqualTo(bytes.Length), $"{label}: no trailing bytes may survive.");
            Assert.That(parsedStructure.Segments.Any(segment => !segment.Keep), Is.False, $"{label}: no metadata segment may survive.");
            Assert.That(parsedStructure.Width, Is.EqualTo(width), $"{label}: header width");
            Assert.That(parsedStructure.Height, Is.EqualTo(height), $"{label}: header height");
        });
    }

    private static bool ContainsAscii(byte[] haystack, string text) =>
        haystack.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;
}
