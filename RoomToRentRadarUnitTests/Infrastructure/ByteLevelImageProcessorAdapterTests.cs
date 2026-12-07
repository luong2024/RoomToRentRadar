using System.Text;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Infrastructure.Adapters.Media;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// BR-MED-04 / ADR-008: byte-level metadata stripping without re-encoding. The processor is
/// fail-closed — malformed, truncated or unsupported input throws <see cref="UnsupportedMediaTypeException"/>
/// and is never returned unchanged. Synthetic JPEG/PNG are built here so the tests do not depend on
/// another test fixture.
/// </summary>
[TestFixture]
public class ByteLevelImageProcessorAdapterTests
{
    private const byte App0 = 0xE0;
    private const byte App1 = 0xE1;
    private const byte App2 = 0xE2;
    private const byte App13 = 0xED;
    private const byte App14 = 0xEE;
    private const byte Com = 0xFE;

    private readonly ByteLevelImageProcessorAdapter _adapter = new();

    [Test]
    public async Task ProcessAndStripExifAsync_JpegWithoutMetadata_PreservesEveryByte()
    {
        var original = BuildJpeg(1280, 720, (App0, Jfif()));

        var result = await _adapter.ProcessAndStripExifAsync(new MemoryStream(original), ".jpg");

        Assert.That(ReadAll(result), Is.EqualTo(original));
    }

    [Test]
    public async Task ProcessAndStripExifAsync_Jpeg_StripsExifXmpApp13AndComment()
    {
        var original = BuildJpeg(
            4000,
            2000,
            (App0, Jfif()),
            (App1, Exif()),
            (App1, Xmp()),
            (App2, IccProfile()),
            (App2, Mpf()),
            (App13, Iptc()),
            (Com, Comment()),
            (App14, Adobe()));
        var expected = BuildJpeg(4000, 2000, (App0, Jfif()), (App2, IccProfile()), (App14, Adobe()));

        var result = await _adapter.ProcessAndStripExifAsync(new MemoryStream(original), ".jpeg");
        var cleaned = ReadAll(result);

        Assert.Multiple(() =>
        {
            Assert.That(Contains(cleaned, "Exif"), Is.False, "EXIF must be removed.");
            Assert.That(Contains(cleaned, "http://ns.adobe.com/xap/1.0/"), Is.False, "XMP must be removed.");
            Assert.That(Contains(cleaned, "Photoshop 3.0"), Is.False, "APP13/IPTC must be removed.");
            Assert.That(Contains(cleaned, "MPF"), Is.False, "Non-ICC APP2 must be removed.");
            Assert.That(Contains(cleaned, "secret comment"), Is.False, "COM must be removed.");
            Assert.That(Contains(cleaned, "JFIF"), Is.True, "APP0 must be preserved.");
            Assert.That(Contains(cleaned, "ICC_PROFILE"), Is.True, "ICC APP2 must be preserved.");
            Assert.That(Contains(cleaned, "Adobe"), Is.True, "APP14 must be preserved.");
            Assert.That(cleaned, Is.EqualTo(expected));
        });
    }

    [Test]
    public async Task ProcessAndStripExifAsync_CleanedJpeg_StillHasReadableDimensions()
    {
        var original = BuildJpeg(4000, 2000, (App0, Jfif()), (App1, Exif()));

        var result = await _adapter.ProcessAndStripExifAsync(new MemoryStream(original), ".jpg");

        Assert.That(ImageHeaderReader.TryReadSize(new MemoryStream(result.ToArray()), out var width, out var height), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(width, Is.EqualTo(4000));
            Assert.That(height, Is.EqualTo(2000));
            Assert.That(result.Length, Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task ProcessAndStripExifAsync_JpegTrailingBytesAfterEoi_AreDropped()
    {
        var withMetadata = BuildJpeg(640, 480, (App0, Jfif()), (App1, Exif()));
        var expected = BuildJpeg(640, 480, (App0, Jfif()));
        byte[] withTrailing = [.. withMetadata, 0xDE, 0xAD, 0xBE, 0xEF];

        var result = await _adapter.ProcessAndStripExifAsync(new MemoryStream(withTrailing), ".jpg");

        Assert.That(ReadAll(result), Is.EqualTo(expected));
    }

    [Test]
    public async Task ProcessAndStripExifAsync_Jpeg_NonJfifApp0AndNonAdobeApp14_AreStripped()
    {
        byte[] fakeApp0 = [.. "JFXX\u0000"u8, .. "GPSLatitude=12.34"u8];
        byte[] fakeApp14 = [.. "NotAdobe"u8, .. "GPSLatitude=12.34"u8];
        var original = BuildJpeg(1600, 900, (App0, fakeApp0), (App14, fakeApp14));

        var result = await _adapter.ProcessAndStripExifAsync(new MemoryStream(original), ".jpg");
        var cleaned = ReadAll(result);

        Assert.Multiple(() =>
        {
            Assert.That(Contains(cleaned, "GPSLatitude"), Is.False, "Non-JFIF APP0 payload must be removed.");
            Assert.That(Contains(cleaned, "NotAdobe"), Is.False, "Non-Adobe APP14 payload must be removed.");
            Assert.That(ImageHeaderReader.TryReadSize(new MemoryStream(cleaned), out var width, out var height), Is.True,
                "The stripped JPEG must stay structurally valid.");
            Assert.That(width, Is.EqualTo(1600));
            Assert.That(height, Is.EqualTo(900));
        });
    }

    [Test]
    public async Task ProcessAndStripExifAsync_PngWithoutMetadata_PreservesEveryByte()
    {
        var original = BuildPng(640, 480);

        var result = await _adapter.ProcessAndStripExifAsync(new MemoryStream(original), ".png");

        Assert.That(ReadAll(result), Is.EqualTo(original));
    }

    [Test]
    public async Task ProcessAndStripExifAsync_Png_StripsExifTextTimeAndApngChunks()
    {
        var original = BuildPng(
            2048,
            1024,
            beforeIdat:
            [
                ("eXIf", new byte[] { 0x01, 0x02 }),
                ("tEXt", "Author\u0000Someone"u8.ToArray()),
                ("zTXt", new byte[] { 0x01, 0x02 }),
                ("iTXt", new byte[] { 0x03, 0x04 }),
                ("tIME", new byte[] { 0x07, 0xE9, 0x0C, 0x01, 0x0A, 0x00, 0x00 }),
                ("acTL", new byte[] { 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00 }),
                ("fcTL", new byte[] { 0x00, 0x00, 0x00, 0x00 })
            ],
            afterIdat:
            [
                ("fdAT", new byte[] { 0x00, 0x00, 0x00, 0x01, 0x01, 0x02 })
            ]);
        var expected = BuildPng(2048, 1024);

        var result = await _adapter.ProcessAndStripExifAsync(new MemoryStream(original), ".png");
        var cleaned = ReadAll(result);

        Assert.Multiple(() =>
        {
            Assert.That(Contains(cleaned, "eXIf"), Is.False);
            Assert.That(Contains(cleaned, "tEXt"), Is.False);
            Assert.That(Contains(cleaned, "zTXt"), Is.False);
            Assert.That(Contains(cleaned, "iTXt"), Is.False);
            Assert.That(Contains(cleaned, "tIME"), Is.False);
            Assert.That(Contains(cleaned, "acTL"), Is.False);
            Assert.That(Contains(cleaned, "fcTL"), Is.False);
            Assert.That(Contains(cleaned, "fdAT"), Is.False);
            Assert.That(cleaned, Is.EqualTo(expected));
        });
    }

    [Test]
    public async Task ProcessAndStripExifAsync_Png_PreservesIccAndDisplayChunks()
    {
        var original = BuildPng(
            800,
            400,
            beforeIdat:
            [
                ("iCCP", new byte[] { 0x01, 0x02, 0x03 }),
                ("sRGB", new byte[] { 0x00 }),
                ("gAMA", new byte[] { 0x00, 0x00, 0xB1, 0x8F }),
                ("pHYs", new byte[] { 0x00, 0x00, 0x0B, 0x13, 0x00, 0x00, 0x0B, 0x13, 0x01 })
            ]);

        var result = await _adapter.ProcessAndStripExifAsync(new MemoryStream(original), ".png");

        Assert.That(ReadAll(result), Is.EqualTo(original));
    }

    [Test]
    public async Task ProcessAndStripExifAsync_CleanedPng_StillHasReadableDimensions()
    {
        var original = BuildPng(2048, 1024, beforeIdat: [("eXIf", new byte[] { 0x01, 0x02 })]);

        var result = await _adapter.ProcessAndStripExifAsync(new MemoryStream(original), ".png");

        Assert.That(ImageHeaderReader.TryReadSize(new MemoryStream(result.ToArray()), out var width, out var height), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(width, Is.EqualTo(2048));
            Assert.That(height, Is.EqualTo(1024));
            Assert.That(result.Length, Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task ProcessAndStripExifAsync_PngTrailingBytesAfterIend_AreDropped()
    {
        var withMetadata = BuildPng(320, 240, beforeIdat: [("eXIf", new byte[] { 0x09, 0x09 })]);
        var expected = BuildPng(320, 240);
        byte[] withTrailing = [.. withMetadata, 0xDE, 0xAD, 0xBE, 0xEF];

        var result = await _adapter.ProcessAndStripExifAsync(new MemoryStream(withTrailing), ".png");

        Assert.That(ReadAll(result), Is.EqualTo(expected));
    }

    [Test]
    public async Task ProcessAndStripExifAsync_UnknownExtension_DetectsFormatFromMagicBytes()
    {
        var original = BuildPng(800, 400, beforeIdat: [("eXIf", new byte[] { 0x01 })]);

        var result = await _adapter.ProcessAndStripExifAsync(new MemoryStream(original), ".txt");

        Assert.That(Contains(ReadAll(result), "eXIf"), Is.False);
    }

    [Test]
    public async Task ProcessAndStripExifAsync_NonSeekableInput_IsBuffered()
    {
        var original = BuildJpeg(4000, 2000, (App0, Jfif()), (App1, Exif()));

        var result = await _adapter.ProcessAndStripExifAsync(new NonSeekableStream(original), ".jpg");

        Assert.That(Contains(ReadAll(result), "Exif"), Is.False);
    }

    [Test]
    public async Task ProcessAndStripExifAsync_JpegWithFillBytesAndRestartMarkers_StripsExifKeepsJfifAndDimensions()
    {
        var original = BuildJpeg(
            1600,
            900,
            [(App0, Jfif()), (App1, Exif())],
            fillBytesBefore: [2, 3],
            entropy: [0x11, 0xFF, 0x00, 0x22, 0xFF, 0xD0, 0x33, 0x44]);

        var result = await _adapter.ProcessAndStripExifAsync(new MemoryStream(original), ".jpg");
        var cleaned = result.ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(Contains(cleaned, "Exif"), Is.False, "APP1/EXIF must be removed even after fill bytes.");
            Assert.That(Contains(cleaned, "JFIF"), Is.True, "JFIF APP0 after fill bytes must be preserved.");
            Assert.That(ImageHeaderReader.TryReadSize(new MemoryStream(cleaned), out var width, out var height), Is.True,
                "The scan with RST markers and stuffed bytes must stay structurally valid.");
            Assert.That(width, Is.EqualTo(1600));
            Assert.That(height, Is.EqualTo(900));
        });
    }

    [Test]
    public async Task ProcessAndStripExifAsync_ReturnsStrippedBytesAndLeavesInputOpen()
    {
        var original = BuildJpeg(640, 480, (App0, Jfif()), (App1, Exif()));
        using var input = new MemoryStream(original);

        var result = await _adapter.ProcessAndStripExifAsync(input, ".jpg");

        Assert.Multiple(() =>
        {
            Assert.That(result.Length, Is.GreaterThan(0), "The stripped bytes are returned directly.");
            Assert.That(Contains(result.ToArray(), "Exif"), Is.False, "EXIF must be removed.");
            Assert.That(input.CanRead, Is.True, "The adapter must not dispose the caller's stream.");
            Assert.That(input.Position, Is.EqualTo(original.Length));
        });
    }

    [TestCaseSource(nameof(InvalidInputs))]
    public async Task ProcessAndStripExifAsync_InvalidInput_ThrowsUnsupportedMediaType(byte[] input)
    {
        await Assert.ThatAsync(
            async () => { await _adapter.ProcessAndStripExifAsync(new MemoryStream(input), ".jpg"); },
            Throws.TypeOf<UnsupportedMediaTypeException>());
    }

    private static IEnumerable<TestCaseData> InvalidInputs()
    {
        yield return new TestCaseData(Array.Empty<byte>()).SetArgDisplayNames("empty");
        yield return new TestCaseData("this is not an image"u8.ToArray()).SetArgDisplayNames("text");
        yield return new TestCaseData(new byte[] { 0xFF, 0xD8, 0x00, 0x11, 0x22 })
            .SetArgDisplayNames("malformed jpeg");
        yield return new TestCaseData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x40, 0x45, 0x78 })
            .SetArgDisplayNames("truncated jpeg segment");

        var completeJpeg = BuildJpeg(64, 64, (App0, Jfif()));
        yield return new TestCaseData(completeJpeg[..^2]).SetArgDisplayNames("jpeg missing EOI");

        yield return new TestCaseData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 })
            .SetArgDisplayNames("malformed png");
        yield return new TestCaseData(new byte[]
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x10,
            (byte)'e', (byte)'X', (byte)'I', (byte)'f',
            0x01, 0x02, 0x03, 0x04
        }).SetArgDisplayNames("truncated png chunk");

        var badCrcPng = BuildPng(64, 64);
        badCrcPng[29] ^= 0xFF; // first byte of the IHDR CRC
        yield return new TestCaseData(badCrcPng).SetArgDisplayNames("bad png crc");
    }

    private static byte[] ReadAll(ReadOnlyMemory<byte> memory) => memory.ToArray();

    private static bool Contains(byte[] haystack, string ascii) =>
        haystack.AsSpan().IndexOf(Encoding.ASCII.GetBytes(ascii)) >= 0;

    // ------------------------------------------------------------------ synthetic JPEG

    private static byte[] Jfif() =>
        [.. "JFIF\u0000"u8.ToArray(), 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00];

    private static byte[] Exif() => [.. "Exif\u0000\u0000"u8.ToArray(), 0x01, 0x02, 0x03, 0x04];

    private static byte[] Xmp() => [.. "http://ns.adobe.com/xap/1.0/\u0000"u8.ToArray(), .. "GPSDATA"u8];

    private static byte[] IccProfile() => [.. "ICC_PROFILE\u0000"u8.ToArray(), 0x01, 0x01, 0x11, 0x22, 0x33];

    private static byte[] Mpf() => [.. "MPF\u0000"u8.ToArray(), 0x01, 0x02, 0x03];

    private static byte[] Iptc() => [.. "Photoshop 3.0\u0000"u8.ToArray(), 0x01, 0x02];

    private static byte[] Comment() => "secret comment"u8.ToArray();

    private static byte[] Adobe() => [.. "Adobe"u8.ToArray(), 0x00, 0x64, 0x00, 0x00, 0x00, 0x00, 0x00];

    /// <summary>SOI + caller segments + SOF0 + SOS + clean scan data + EOI.</summary>
    private static byte[] BuildJpeg(int width, int height, params (byte Marker, byte[] Payload)[] preScan) =>
        BuildJpeg(width, height, preScan, fillBytesBefore: null, entropy: null);

    /// <summary>
    /// Same as the params overload but can prefix each pre-scan segment with JPEG fill bytes and override
    /// the entropy-coded scan data.
    /// </summary>
    private static byte[] BuildJpeg(
        int width,
        int height,
        (byte Marker, byte[] Payload)[] preScan,
        int[]? fillBytesBefore,
        byte[]? entropy)
    {
        var bytes = new List<byte> { 0xFF, 0xD8 };

        for (var index = 0; index < preScan.Length; index++)
        {
            var (marker, payload) = preScan[index];
            var fillCount = fillBytesBefore is not null && index < fillBytesBefore.Length
                ? fillBytesBefore[index]
                : 0;
            for (var fill = 0; fill < fillCount; fill++)
            {
                bytes.Add(0xFF);
            }

            bytes.Add(0xFF);
            bytes.Add(marker);
            var length = payload.Length + 2;
            bytes.Add((byte)(length >> 8));
            bytes.Add((byte)(length & 0xFF));
            bytes.AddRange(payload);
        }

        // SOF0: 3 components → length 8 + 3 * 3 = 17.
        bytes.AddRange([0xFF, 0xC0, 0x00, 0x11, 0x08]);
        bytes.Add((byte)(height >> 8));
        bytes.Add((byte)(height & 0xFF));
        bytes.Add((byte)(width >> 8));
        bytes.Add((byte)(width & 0xFF));
        bytes.Add(0x03);
        bytes.AddRange([0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01]);

        // SOS: 3 components, then entropy data (default has no 0xFF bytes), then EOI.
        bytes.AddRange([0xFF, 0xDA, 0x00, 0x0C, 0x03, 0x01, 0x00, 0x02, 0x11, 0x03, 0x11, 0x00, 0x3F, 0x00]);
        bytes.AddRange(entropy ?? [0x11, 0x22, 0x33, 0x44]);
        bytes.AddRange([0xFF, 0xD9]);

        return bytes.ToArray();
    }

    // ------------------------------------------------------------------ synthetic PNG

    private static byte[] BuildPng(
        int width,
        int height,
        (string Type, byte[] Data)[]? beforeIdat = null,
        (string Type, byte[] Data)[]? afterIdat = null)
    {
        var bytes = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        AddChunk(bytes, "IHDR", Ihdr(width, height));

        if (beforeIdat is not null)
        {
            foreach (var (type, data) in beforeIdat)
            {
                AddChunk(bytes, type, data);
            }
        }

        AddChunk(bytes, "IDAT", [0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01]);

        if (afterIdat is not null)
        {
            foreach (var (type, data) in afterIdat)
            {
                AddChunk(bytes, type, data);
            }
        }

        AddChunk(bytes, "IEND", []);
        return bytes.ToArray();
    }

    private static byte[] Ihdr(int width, int height) =>
    [
        (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width,
        (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height,
        0x08, 0x02, 0x00, 0x00, 0x00
    ];

    private static void AddChunk(List<byte> bytes, string type, byte[] data)
    {
        var typeBytes = Encoding.ASCII.GetBytes(type);
        var length = data.Length;
        bytes.AddRange([(byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length]);
        bytes.AddRange(typeBytes);
        bytes.AddRange(data);

        var crc = Crc32([.. typeBytes, .. data]);
        bytes.AddRange([(byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc]);
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    private sealed class NonSeekableStream : Stream
    {
        private readonly MemoryStream _inner;

        public NonSeekableStream(byte[] data) => _inner = new MemoryStream(data, writable: false);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => _inner.Read(buffer);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
