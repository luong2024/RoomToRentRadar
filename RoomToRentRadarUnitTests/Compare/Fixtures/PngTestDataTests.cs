using System.Buffers.Binary;

namespace RoomToRentRadarUnitTests.Compare.Fixtures;

[TestFixture]
public class PngTestDataTests
{
    [Test]
    public void CreateValidPng_Default1x1_PassesFullBinaryAndCrcInspection()
    {
        var bytes = PngTestData.CreateValidPng();
        var result = PngTestData.Inspect(bytes);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.True, result.FailureReason);
            Assert.That(result.Width, Is.EqualTo(1));
            Assert.That(result.Height, Is.EqualTo(1));
            Assert.That(result.HasIdat, Is.True);
            Assert.That(result.HasIend, Is.True);
            Assert.That(result.FailureReason, Is.Null);
            Assert.That(bytes.AsSpan(0, 8).SequenceEqual(PngTestData.Signature), Is.True);
        });
    }

    [Test]
    public void CreateValidPng_CustomDimensions_EncodesDimensionsAndValidatesOnDisk()
    {
        var bytes = PngTestData.CreateValidPng(width: 48, height: 32);
        var tempFile = Path.Combine(Path.GetTempPath(), $"rtrr-png-test-{Guid.NewGuid():N}.png");

        try
        {
            File.WriteAllBytes(tempFile, bytes);
            var result = PngTestData.InspectFile(tempFile);

            Assert.Multiple(() =>
            {
                Assert.That(result.IsValid, Is.True, result.FailureReason);
                Assert.That(result.Width, Is.EqualTo(48));
                Assert.That(result.Height, Is.EqualTo(32));
            });
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [TestCase(0, 1)]
    [TestCase(1, 0)]
    [TestCase(-4, 4)]
    public void CreateValidPng_NonPositiveDimensions_ThrowsArgumentOutOfRangeException(int width, int height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PngTestData.CreateValidPng(width, height));
    }

    [Test]
    public void Inspect_NullOrJpegMagicBytes_ReturnsInvalid()
    {
        var jpegHeader = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46 };

        Assert.Multiple(() =>
        {
            Assert.That(PngTestData.Inspect(null).IsValid, Is.False);
            Assert.That(PngTestData.Inspect([]).IsValid, Is.False);
            Assert.That(PngTestData.Inspect(jpegHeader).IsValid, Is.False);
            Assert.That(PngTestData.InspectFile(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.png")).IsValid, Is.False);
        });
    }

    [Test]
    public void Inspect_CorruptedChunkCrc_ReturnsInvalid()
    {
        var bytes = PngTestData.CreateValidPng();
        // Flip a bit inside the IHDR data payload so its CRC-32 no longer matches.
        bytes[16] ^= 0x01;

        var result = PngTestData.Inspect(bytes);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.FailureReason, Does.Contain("CRC-32"));
        });
    }

    [Test]
    public void Inspect_TruncatedBeforeIend_ReturnsInvalid()
    {
        var bytes = PngTestData.CreateValidPng();
        var truncated = bytes[..^12]; // Drop the 12-byte IEND chunk

        var result = PngTestData.Inspect(truncated);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.HasIend, Is.False);
        });
    }

    [Test]
    public void Inspect_TrailingGarbageAfterIend_ReturnsInvalid()
    {
        var bytes = PngTestData.CreateValidPng();
        var withTrailer = bytes.Concat(new byte[] { 0x00 }).ToArray();

        var result = PngTestData.Inspect(withTrailer);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.FailureReason, Does.Contain("trailing"));
        });
    }

    [Test]
    public void Inspect_SignatureWithZeroDimensionsInIhdr_ReturnsInvalid()
    {
        var bytes = PngTestData.CreateValidPng();
        // Overwrite width to 0 and recompute nothing -> CRC fails first; also test signature-only payload.
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16, 4), 0);
        var signatureOnly = PngTestData.Signature.ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(PngTestData.Inspect(bytes).IsValid, Is.False);
            Assert.That(PngTestData.Inspect(signatureOnly).IsValid, Is.False);
        });
    }
}
