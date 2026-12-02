using System.Text;
using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadarUnitTests.Domain;

/// <summary>
/// BR-MED-02 / BR-MED-04: strict full-file JPEG/PNG parsing, metadata keep policy and terminator
/// handling. Images are built synthetically here so the tests do not depend on other test fixtures.
/// </summary>
[TestFixture]
public class ImageStructureValidatorTests
{
    private static readonly byte[] DefaultScanData = [0x12, 0x34, 0x56, 0x78];
    private static readonly byte[] PngSignatureBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // ------------------------------------------------------------------ JPEG

    [TestCase((byte)0xC0)]
    [TestCase((byte)0xC1)]
    [TestCase((byte)0xC2)]
    public void TryParseJpeg_ValidSof_ReturnsStructure(byte sofMarker)
    {
        var data = BuildJpeg(4000, 3000, sofMarker);

        var result = ImageStructureValidator.TryParseJpeg(data, out var structure);

        Assert.That(result, Is.True);
        Assert.That(structure, Is.Not.Null);
        Assert.That(structure!.Format, Is.EqualTo(ImageFormat.Jpeg));
        Assert.That(structure.Width, Is.EqualTo(4000));
        Assert.That(structure.Height, Is.EqualTo(3000));
        Assert.That(structure.EndOffset, Is.EqualTo(data.Length));
        AssertSegmentsCover(structure);
    }

    [Test]
    public void TryParseJpeg_TruncatedBeforeEoi_ReturnsFalse()
    {
        var data = BuildJpeg(4000, 3000);
        var truncated = data[..^2]; // remove EOI

        Assert.That(ImageStructureValidator.TryParseJpeg(truncated, out var structure), Is.False);
        Assert.That(structure, Is.Null);
    }

    [Test]
    public void TryParseJpeg_SegmentLengthBeyondFile_ReturnsFalse()
    {
        byte[] data = [0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x00, 0x00, 0x00]; // APP0 claims 256 bytes

        Assert.That(ImageStructureValidator.TryParseJpeg(data, out _), Is.False);
    }

    [Test]
    public void TryParseJpeg_MetadataSegments_ApplyKeepPolicy()
    {
        var segments = new List<(byte Marker, byte[] Payload)>
        {
            (0xE0, Encoding.ASCII.GetBytes("JFIF\u0000")),
            (0xE1, Encoding.ASCII.GetBytes("Exif")),
            (0xE2, [.. Encoding.ASCII.GetBytes("ICC_PROFILE\0"), 0x01, 0x01]),
            (0xE2, Encoding.ASCII.GetBytes("MPF")),
            (0xED, Encoding.ASCII.GetBytes("Photoshop")),
            (0xFE, Encoding.ASCII.GetBytes("secret")),
            (0xEE, Encoding.ASCII.GetBytes("Adobe")),
        };
        var data = BuildJpeg(4000, 3000, segments: segments);

        var result = ImageStructureValidator.TryParseJpeg(data, out var structure);

        Assert.That(result, Is.True);
        Assert.That(structure, Is.Not.Null);
        Assert.That(JpegSegmentsFor(data, structure!, 0xE0).Single().Keep, Is.True, "APP0 JFIF is kept");
        Assert.That(JpegSegmentsFor(data, structure!, 0xE1).Single().Keep, Is.False, "APP1 EXIF/XMP is dropped");

        var app2 = JpegSegmentsFor(data, structure!, 0xE2);
        Assert.That(app2, Has.Count.EqualTo(2));
        Assert.That(app2[0].Keep, Is.True, "ICC_PROFILE APP2 is kept");
        Assert.That(app2[1].Keep, Is.False, "non-ICC APP2 is dropped");

        Assert.That(JpegSegmentsFor(data, structure!, 0xED).Single().Keep, Is.False, "APP13 IPTC is dropped");
        Assert.That(JpegSegmentsFor(data, structure!, 0xFE).Single().Keep, Is.False, "COM is dropped");
        Assert.That(JpegSegmentsFor(data, structure!, 0xEE).Single().Keep, Is.True, "APP14 Adobe is kept");
    }

    [Test]
    public void TryParseJpeg_NonJfifApp0AndNonAdobeApp14_AreDropped()
    {
        var segments = new List<(byte Marker, byte[] Payload)>
        {
            (0xE0, [.. Encoding.ASCII.GetBytes("JFXX\u0000"), .. "GPSLatitude=12.34"u8]),
            (0xE0, Encoding.ASCII.GetBytes("GPSLatitude=12.34")),
            (0xEE, [.. Encoding.ASCII.GetBytes("NotAdobe"), .. "GPSLatitude=12.34"u8]),
        };
        var data = BuildJpeg(4000, 3000, segments: segments);

        var result = ImageStructureValidator.TryParseJpeg(data, out var structure);

        Assert.That(result, Is.True);
        Assert.That(structure, Is.Not.Null);
        var app0 = JpegSegmentsFor(data, structure!, 0xE0);
        Assert.Multiple(() =>
        {
            Assert.That(app0, Has.Count.EqualTo(2));
            Assert.That(app0, Has.All.Matches<ImageStructureSegment>(segment => !segment.Keep),
                "APP0 must be kept only for JFIF; JFXX and arbitrary payloads are dropped");
            Assert.That(JpegSegmentsFor(data, structure, 0xEE).Single().Keep, Is.False,
                "APP14 must be kept only for Adobe; other payloads are dropped");
        });
    }

    [Test]
    public void TryParseJpeg_SosBeforeSof_ReturnsFalse()
    {
        var bytes = new List<byte> { 0xFF, 0xD8 }; // SOI
        AddJpegSegment(bytes, 0xDA, SosPayload());
        bytes.AddRange(DefaultScanData);
        bytes.AddRange([0xFF, 0xD9]); // EOI

        Assert.That(ImageStructureValidator.TryParseJpeg(bytes.ToArray(), out var structure), Is.False);
        Assert.That(structure, Is.Null);
    }

    [Test]
    public void TryParseJpeg_EmptyScan_ReturnsFalse()
    {
        var data = BuildJpeg(4000, 3000, scanData: []); // SOS header immediately followed by EOI

        Assert.That(ImageStructureValidator.TryParseJpeg(data, out var structure), Is.False);
        Assert.That(structure, Is.Null);
    }

    [Test]
    public void TryParseJpeg_MultipleScans_ReturnsStructure()
    {
        var data = BuildJpeg(1000, 500, scanCount: 2);

        var result = ImageStructureValidator.TryParseJpeg(data, out var structure);

        Assert.That(result, Is.True);
        Assert.That(structure, Is.Not.Null);
        var scans = JpegSegmentsFor(data, structure!, 0xDA);
        Assert.That(scans, Has.Count.EqualTo(2));
        Assert.That(scans, Has.All.Matches<ImageStructureSegment>(segment => segment.Keep));
        AssertSegmentsCover(structure!);
    }

    [Test]
    public void TryParseJpeg_TrailingBytesAfterEoi_AreDropped()
    {
        var data = BuildJpeg(4000, 3000);
        byte[] withTrailing = [.. data, 0xDE, 0xAD];

        var result = ImageStructureValidator.TryParseJpeg(withTrailing, out var structure);

        Assert.That(result, Is.True);
        Assert.That(structure, Is.Not.Null);
        Assert.That(structure!.EndOffset, Is.EqualTo(data.Length));
        AssertSegmentsCover(structure);
    }

    [TestCase((byte)0xC3)]
    [TestCase((byte)0xC5)]
    [TestCase((byte)0xCB)]
    [TestCase((byte)0xCF)]
    public void TryParseJpeg_UnsupportedCodingSof_ReturnsFalse(byte sofMarker)
    {
        var data = BuildJpeg(4000, 3000, sofMarker);

        Assert.That(ImageStructureValidator.TryParseJpeg(data, out _), Is.False);
    }

    [Test]
    public void TryParseJpeg_EmptyOrGarbage_ReturnsFalse()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ImageStructureValidator.TryParseJpeg([], out _), Is.False);
            Assert.That(ImageStructureValidator.TryParseJpeg("not an image"u8, out _), Is.False);
        });
    }

    // ------------------------------------------------------------------- PNG

    [Test]
    public void TryParsePng_Valid_ReturnsStructure()
    {
        var data = BuildPng(4000, 2000);

        var result = ImageStructureValidator.TryParsePng(data, out var structure);

        Assert.That(result, Is.True);
        Assert.That(structure, Is.Not.Null);
        Assert.That(structure!.Format, Is.EqualTo(ImageFormat.Png));
        Assert.That(structure.Width, Is.EqualTo(4000));
        Assert.That(structure.Height, Is.EqualTo(2000));
        Assert.That(structure.EndOffset, Is.EqualTo(data.Length));
        AssertSegmentsCover(structure);
    }

    [Test]
    public void TryParsePng_BadCrc_ReturnsFalse()
    {
        var data = BuildPng(4000, 2000);
        data[^1] ^= 0xFF; // corrupt the IEND CRC

        Assert.That(ImageStructureValidator.TryParsePng(data, out _), Is.False);
    }

    [Test]
    public void TryParsePng_MissingIend_ReturnsFalse()
    {
        var data = BuildPng(4000, 2000, includeEnd: false);

        Assert.That(ImageStructureValidator.TryParsePng(data, out _), Is.False);
    }

    [Test]
    public void TryParsePng_MissingIdat_ReturnsFalse()
    {
        var data = BuildPng(4000, 2000, includeData: false);

        Assert.That(ImageStructureValidator.TryParsePng(data, out _), Is.False);
    }

    [Test]
    public void TryParsePng_UnknownCriticalChunk_ReturnsFalse()
    {
        var chunks = new List<(string Type, byte[] Data)> { ("ABCD", [0x01, 0x02]) };
        var data = BuildPng(4000, 2000, chunks);

        Assert.That(ImageStructureValidator.TryParsePng(data, out _), Is.False);
    }

    [Test]
    public void TryParsePng_DuplicateIhdr_ReturnsFalse()
    {
        var chunks = new List<(string Type, byte[] Data)> { ("IHDR", IhdrData(10, 10)) };
        var data = BuildPng(4000, 2000, chunks);

        Assert.That(ImageStructureValidator.TryParsePng(data, out _), Is.False);
    }

    [Test]
    public void TryParsePng_MetadataDroppedAndDisplayChunksKept()
    {
        var chunks = new List<(string Type, byte[] Data)>
        {
            ("eXIf", [0x01]),
            ("tEXt", Encoding.ASCII.GetBytes("Author=secret")),
            ("zTXt", [0x01, 0x02]),
            ("iTXt", [0x01]),
            ("tIME", [0x07, 0xE7, 0x0C, 0x01, 0x00, 0x00, 0x00]),
            ("acTL", [0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00]),
            ("fcTL", [0x00]),
            ("fdAT", [0x00]),
            ("iCCP", [0x69, 0x63, 0x63]),
            ("sRGB", [0x00]),
            ("gAMA", [0x00, 0x00]),
            ("cHRM", [0x00]),
            ("pHYs", [0x00]),
            ("tRNS", [0x00]),
            ("bKGD", [0x00]),
            ("sBIT", [0x00]),
            ("hIST", [0x00]),
        };
        var data = BuildPng(4000, 2000, chunks);

        var result = ImageStructureValidator.TryParsePng(data, out var structure);

        Assert.That(result, Is.True);
        Assert.That(structure, Is.Not.Null);
        foreach (var dropped in new[] { "eXIf", "tEXt", "zTXt", "iTXt", "tIME", "acTL", "fcTL", "fdAT" })
        {
            Assert.That(PngChunkKeep(data, structure!, dropped), Is.False, $"{dropped} must be dropped");
        }

        foreach (var kept in new[] { "iCCP", "sRGB", "gAMA", "cHRM", "pHYs", "tRNS", "bKGD", "sBIT", "hIST" })
        {
            Assert.That(PngChunkKeep(data, structure!, kept), Is.True, $"{kept} must be kept");
        }
    }

    [Test]
    public void TryParsePng_TrailingBytesAfterIend_AreDropped()
    {
        var core = BuildPng(4000, 2000);
        var data = BuildPng(4000, 2000, trailing: [0xDE, 0xAD]);

        var result = ImageStructureValidator.TryParsePng(data, out var structure);

        Assert.That(result, Is.True);
        Assert.That(structure, Is.Not.Null);
        Assert.That(structure!.EndOffset, Is.EqualTo(core.Length));
        AssertSegmentsCover(structure);
    }

    [Test]
    public void TryParsePng_WrongSignature_ReturnsFalse()
    {
        var data = BuildPng(4000, 2000);
        data[0] = 0x00;

        Assert.That(ImageStructureValidator.TryParsePng(data, out _), Is.False);
    }

    [Test]
    public void TryParsePng_EmptyOrGarbage_ReturnsFalse()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ImageStructureValidator.TryParsePng([], out _), Is.False);
            Assert.That(ImageStructureValidator.TryParsePng("not an image"u8, out _), Is.False);
        });
    }

    [Test]
    public void TryParsePng_HugeDeclaredChunkLength_ReturnsFalse()
    {
        byte[] data =
        [
            .. PngSignatureBytes,
            0x7F, 0xFF, 0xFF, 0xF3, // first chunk declares 2147483635 bytes
            (byte)'I', (byte)'D', (byte)'A', (byte)'T',
        ];

        Assert.That(ImageStructureValidator.TryParsePng(data, out var structure), Is.False);
        Assert.That(structure, Is.Null);
    }

    [Test]
    public void TryParsePng_ValidChunksFollowedByHugeDeclaredChunk_ReturnsFalse()
    {
        var valid = BuildPng(4000, 2000, includeEnd: false); // IHDR + IDAT, then a hostile header
        byte[] data =
        [
            .. valid,
            0x7F, 0xFF, 0xFF, 0xF3,
            (byte)'I', (byte)'D', (byte)'A', (byte)'T',
        ];

        Assert.That(ImageStructureValidator.TryParsePng(data, out var structure), Is.False);
        Assert.That(structure, Is.Null);
    }

    // -------------------------------------------------------------- helpers

    private static void AssertSegmentsCover(ImageStructure structure)
    {
        var expectedOffset = 0;
        foreach (var segment in structure.Segments)
        {
            Assert.That(segment.Offset, Is.EqualTo(expectedOffset), "segments must be contiguous");
            Assert.That(segment.Length, Is.GreaterThan(0));
            expectedOffset += segment.Length;
        }

        Assert.That(expectedOffset, Is.EqualTo(structure.EndOffset));
    }

    private static List<ImageStructureSegment> JpegSegmentsFor(byte[] data, ImageStructure structure, byte marker) =>
        structure.Segments
            .Where(segment =>
                segment.Length >= 2 &&
                data[segment.Offset] == 0xFF &&
                data[segment.Offset + 1] == marker)
            .ToList();

    private static bool PngChunkKeep(byte[] data, ImageStructure structure, string type)
    {
        foreach (var segment in structure.Segments)
        {
            if (segment.Length >= 12 &&
                Encoding.ASCII.GetString(data, segment.Offset + 4, 4) == type)
            {
                return segment.Keep;
            }
        }

        Assert.Fail($"PNG chunk '{type}' not found");
        return false;
    }

    private static byte[] BuildJpeg(
        int width,
        int height,
        byte sofMarker = 0xC0,
        IReadOnlyList<(byte Marker, byte[] Payload)>? segments = null,
        byte[]? scanData = null,
        int scanCount = 1)
    {
        var bytes = new List<byte> { 0xFF, 0xD8 }; // SOI

        if (segments is not null)
        {
            foreach (var (marker, payload) in segments)
            {
                AddJpegSegment(bytes, marker, payload);
            }
        }

        AddJpegSegment(bytes, sofMarker, SofPayload(width, height));

        for (var scan = 0; scan < scanCount; scan++)
        {
            AddJpegSegment(bytes, 0xDA, SosPayload());
            bytes.AddRange(scanData ?? DefaultScanData);
        }

        bytes.AddRange([0xFF, 0xD9]); // EOI
        return bytes.ToArray();
    }

    private static void AddJpegSegment(List<byte> bytes, byte marker, byte[] payload)
    {
        var length = payload.Length + 2;
        bytes.Add(0xFF);
        bytes.Add(marker);
        bytes.Add((byte)(length >> 8));
        bytes.Add((byte)(length & 0xFF));
        bytes.AddRange(payload);
    }

    private static byte[] SofPayload(int width, int height, int components = 3)
    {
        var payload = new List<byte>
        {
            0x08,
            (byte)(height >> 8),
            (byte)(height & 0xFF),
            (byte)(width >> 8),
            (byte)(width & 0xFF),
            (byte)components,
        };

        for (var i = 1; i <= components; i++)
        {
            payload.Add((byte)i);
            payload.Add(0x11);
            payload.Add(0x00);
        }

        return payload.ToArray();
    }

    private static byte[] SosPayload(int components = 3)
    {
        var payload = new List<byte> { (byte)components };

        for (var i = 1; i <= components; i++)
        {
            payload.Add((byte)i);
            payload.Add(0x00);
        }

        payload.AddRange([0x00, 0x3F, 0x00]);
        return payload.ToArray();
    }

    private static byte[] BuildPng(
        int width,
        int height,
        IReadOnlyList<(string Type, byte[] Data)>? extraChunks = null,
        bool includeData = true,
        bool includeEnd = true,
        byte[]? trailing = null)
    {
        var bytes = new List<byte>();
        bytes.AddRange(PngSignatureBytes);
        AddPngChunk(bytes, "IHDR", IhdrData(width, height));

        if (extraChunks is not null)
        {
            foreach (var (type, data) in extraChunks)
            {
                AddPngChunk(bytes, type, data);
            }
        }

        if (includeData)
        {
            AddPngChunk(bytes, "IDAT", [0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01]);
        }

        if (includeEnd)
        {
            AddPngChunk(bytes, "IEND", []);
        }

        if (trailing is not null)
        {
            bytes.AddRange(trailing);
        }

        return bytes.ToArray();
    }

    private static void AddPngChunk(List<byte> bytes, string type, byte[] data)
    {
        var typeBytes = Encoding.ASCII.GetBytes(type);
        bytes.AddRange(BigEndian((uint)data.Length));
        bytes.AddRange(typeBytes);
        bytes.AddRange(data);

        var crcInput = new byte[typeBytes.Length + data.Length];
        typeBytes.CopyTo(crcInput, 0);
        data.CopyTo(crcInput, typeBytes.Length);
        bytes.AddRange(BigEndian(ComputeCrc32(crcInput)));
    }

    private static byte[] IhdrData(int width, int height) =>
    [
        (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width,
        (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height,
        0x08, 0x02, 0x00, 0x00, 0x00,
    ];

    private static byte[] BigEndian(uint value) =>
    [
        (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value,
    ];

    private static uint ComputeCrc32(byte[] data)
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

        return crc ^ 0xFFFFFFFFu;
    }
}
