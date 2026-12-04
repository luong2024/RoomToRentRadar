using System.Text;
using RoomToRentRadar.Services.Listings.Core;
using RoomToRentRadarUnitTests.Fixtures.Images;

namespace RoomToRentRadarUnitTests.Listings;

[TestFixture]
public sealed class PhotoClientInspectorTests
{
    private const long OneMiB = 1024 * 1024;

    [Test]
    public void DetectContentType_RealJpeg_ReturnsJpeg()
    {
        Assert.That(PhotoClientInspector.DetectContentType(ImageFixtures.BaseJpeg()), Is.EqualTo("image/jpeg"));
    }

    [Test]
    public void DetectContentType_RealPng_ReturnsPng()
    {
        Assert.That(PhotoClientInspector.DetectContentType(ImageFixtures.BasePng()), Is.EqualTo("image/png"));
    }

    [Test]
    public void DetectContentType_TextFileRenamedToJpg_ReturnsNull()
    {
        var fakeJpg = Encoding.ASCII.GetBytes("this is definitely not a jpeg: .jpg");

        Assert.That(PhotoClientInspector.DetectContentType(fakeJpg), Is.Null);
    }

    [Test]
    public void DetectContentType_EmptyHeader_ReturnsNull()
    {
        Assert.That(PhotoClientInspector.DetectContentType(ReadOnlySpan<byte>.Empty), Is.Null);
    }

    [Test]
    public void Validate_RealJpegWithDetectedType_IsValid()
    {
        var header = ImageFixtures.Jpeg(1200, 800);
        var contentType = PhotoClientInspector.DetectContentType(header);

        var result = PhotoClientInspector.Validate(header.LongLength, 1200, 800, contentType, asPanorama: false);

        Assert.That(result.IsValid, Is.True);
        Assert.That(result.ErrorKey, Is.Null);
    }

    [Test]
    public void Validate_EmptyFile_ReturnsPhotoEmpty()
    {
        var result = PhotoClientInspector.Validate(0, 1200, 800, "image/jpeg", asPanorama: false);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.ErrorKey, Is.EqualTo("ListingEditor_Err_PhotoEmpty"));
    }

    [Test]
    public void Validate_FileOverTenMiB_ReturnsPhotoTooLarge()
    {
        var result = PhotoClientInspector.Validate(10 * OneMiB + 1, 1200, 800, "image/jpeg", asPanorama: false);

        Assert.That(result.ErrorKey, Is.EqualTo("ListingEditor_Err_PhotoTooLarge"));
    }

    [Test]
    public void Validate_FileAtExactlyTenMiB_IsValid()
    {
        var result = PhotoClientInspector.Validate(10 * OneMiB, 1200, 800, "image/png", asPanorama: false);

        Assert.That(result.IsValid, Is.True);
    }

    [Test]
    public void Validate_MissingContentType_ReturnsPhotoType()
    {
        var result = PhotoClientInspector.Validate(OneMiB, 1200, 800, null, asPanorama: false);

        Assert.That(result.ErrorKey, Is.EqualTo("ListingEditor_Err_PhotoType"));
    }

    [Test]
    public void Validate_UnsupportedContentType_ReturnsPhotoType()
    {
        var result = PhotoClientInspector.Validate(OneMiB, 1200, 800, "image/gif", asPanorama: false);

        Assert.That(result.ErrorKey, Is.EqualTo("ListingEditor_Err_PhotoType"));
    }

    [Test]
    public void Validate_ZeroHeight_ReturnsPhotoPixels()
    {
        var result = PhotoClientInspector.Validate(OneMiB, 1200, 0, "image/jpeg", asPanorama: false);

        Assert.That(result.ErrorKey, Is.EqualTo("ListingEditor_Err_PhotoPixels"));
    }

    [Test]
    public void Validate_SideAtMaxDimension_IsValid()
    {
        var result = PhotoClientInspector.Validate(OneMiB, 16_384, 100, "image/jpeg", asPanorama: false);

        Assert.That(result.IsValid, Is.True);
    }

    [Test]
    public void Validate_SideAboveMaxDimension_ReturnsPhotoPixels()
    {
        var result = PhotoClientInspector.Validate(OneMiB, 16_385, 100, "image/jpeg", asPanorama: false);

        Assert.That(result.ErrorKey, Is.EqualTo("ListingEditor_Err_PhotoPixels"));
    }

    [Test]
    public void Validate_TotalPixelsAtEightyMillion_IsValid()
    {
        var result = PhotoClientInspector.Validate(OneMiB, 8_000, 10_000, "image/png", asPanorama: false);

        Assert.That(result.IsValid, Is.True);
    }

    [Test]
    public void Validate_TotalPixelsAboveEightyMillion_ReturnsPhotoPixels()
    {
        var result = PhotoClientInspector.Validate(OneMiB, 8_000, 10_001, "image/png", asPanorama: false);

        Assert.That(result.ErrorKey, Is.EqualTo("ListingEditor_Err_PhotoPixels"));
    }

    [Test]
    public void Validate_PanoramaTwoToOne_IsValid()
    {
        var result = PhotoClientInspector.Validate(OneMiB, 2000, 1000, "image/jpeg", asPanorama: true);

        Assert.That(result.IsValid, Is.True);
    }

    [TestCase(2040, 1000)]
    [TestCase(1960, 1000)]
    public void Validate_PanoramaAtToleranceEdge_IsValid(int width, int height)
    {
        var result = PhotoClientInspector.Validate(OneMiB, width, height, "image/png", asPanorama: true);

        Assert.That(result.IsValid, Is.True);
    }

    [TestCase(2041, 1000)]
    [TestCase(1959, 1000)]
    [TestCase(1600, 1000)]
    public void Validate_PanoramaOutsideTolerance_ReturnsPanoramaRatio(int width, int height)
    {
        var result = PhotoClientInspector.Validate(OneMiB, width, height, "image/jpeg", asPanorama: true);

        Assert.That(result.ErrorKey, Is.EqualTo("ListingEditor_Err_PanoramaRatio"));
    }

    [Test]
    public void Validate_WidePhotoNotMarkedPanorama_IsValid()
    {
        var result = PhotoClientInspector.Validate(OneMiB, 1600, 1000, "image/jpeg", asPanorama: false);

        Assert.That(result.IsValid, Is.True);
    }
}
