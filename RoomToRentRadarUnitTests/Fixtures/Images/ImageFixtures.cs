using System.Buffers.Binary;
using System.Text;

namespace RoomToRentRadarUnitTests.Fixtures.Images;

/// <summary>
/// Deterministic, structurally valid JPEG/PNG fixtures plus adversarial metadata variants.
/// The two base files are committed under this folder and copied to the test output directory;
/// every variant is built in memory so tests do not depend on one committed binary per case.
/// </summary>
internal static class ImageFixtures
{
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] EmptyZlib = { 0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01 };

    private static readonly Lazy<byte[]> LazyBaseJpeg = new(LoadBaseJpeg);
    private static readonly Lazy<byte[]> LazyBasePng = new(LoadBasePng);

    /// <summary>Real 400x267 progressive JPEG (Pexels seed photo); see README for provenance.</summary>
    public static byte[] BaseJpeg() => Clone(LazyBaseJpeg.Value);

    /// <summary>Self-generated 2x2 RGB PNG; see README for provenance.</summary>
    public static byte[] BasePng() => Clone(LazyBasePng.Value);

    // ----- JPEG ---------------------------------------------------------------------------------

    /// <summary>Structurally valid JPEG whose SOF reports the requested width/height.</summary>
    public static byte[] Jpeg(int width = 400, int height = 267)
    {
        var jpeg = BaseJpeg();
        var sof = FindJpegSof(jpeg);
        jpeg[sof + 5] = (byte)(height >> 8);
        jpeg[sof + 6] = (byte)height;
        jpeg[sof + 7] = (byte)(width >> 8);
        jpeg[sof + 8] = (byte)width;
        return jpeg;
    }

    public static byte[] JpegWithExif() =>
        InsertJpegSegment(BaseJpeg(), JpegSegment(0xE1, Concat(Ascii("Exif"), new byte[] { 0, 0 }, Ascii("GPSLatitude=21.5851"))));

    public static byte[] JpegWithXmp() =>
        InsertJpegSegment(BaseJpeg(), JpegSegment(0xE1, Concat(Ascii("http://ns.adobe.com/xap/1.0/"), new byte[] { 0 }, Ascii("<x:xmpmeta>GPSLatitude=21.5851</x:xmpmeta>"))));

    public static byte[] JpegWithIptc() =>
        InsertJpegSegment(BaseJpeg(), JpegSegment(0xED, Concat(Ascii("Photoshop 3.0"), new byte[] { 0 }, Ascii("GPSLatitude=21.5851"))));

    public static byte[] JpegWithComment() =>
        InsertJpegSegment(BaseJpeg(), JpegSegment(0xFE, Ascii("GPS Latitude 21.5851")));

    public static byte[] JpegWithIcc() =>
        InsertJpegSegment(BaseJpeg(), JpegSegment(0xE2, Concat(Ascii("ICC_PROFILE"), new byte[] { 0, 0x01, 0x01 }, Ascii("fake-icc-profile"))));

    /// <summary>The committed base JPEG already carries a JFIF APP0 segment; this returns it unchanged.</summary>
    public static byte[] JpegWithApp0() => BaseJpeg();

    public static byte[] JpegWithApp14() =>
        InsertJpegSegment(BaseJpeg(), JpegSegment(0xEE, Concat(Ascii("Adobe"), new byte[] { 0x00, 0x64, 0x00, 0x00, 0x00, 0x00, 0x00 })));

    public static byte[] JpegWithTrailingBytes()
    {
        var jpeg = BaseJpeg();
        var trailing = Ascii("TRAILING-JUNK");
        var result = new byte[jpeg.Length + trailing.Length];
        jpeg.CopyTo(result, 0);
        trailing.CopyTo(result, jpeg.Length);
        return result;
    }

    /// <summary>Drops the final EOI marker so the file ends before EOI.</summary>
    public static byte[] JpegTruncated()
    {
        var jpeg = BaseJpeg();
        Array.Resize(ref jpeg, jpeg.Length - 2);
        return jpeg;
    }

    /// <summary>Overwrites the first segment length with 0xFFFF (past end of file).</summary>
    public static byte[] JpegWithBadSegmentLength()
    {
        var jpeg = BaseJpeg();
        jpeg[4] = 0xFF;
        jpeg[5] = 0xFF;
        return jpeg;
    }

    /// <summary>The base JPEG is progressive (SOF2) and already contains ten SOS scans.</summary>
    public static byte[] JpegWithMultipleScans() => BaseJpeg();

    // ----- PNG ---------------------------------------------------------------------------------

    /// <summary>Structurally valid PNG whose IHDR reports the requested width/height with a valid CRC.</summary>
    public static byte[] Png(int width = 800, int height = 600)
    {
        var chunks = ReadPngChunks(BasePng());
        for (var i = 0; i < chunks.Count; i++)
        {
            if (chunks[i].Type != "IHDR")
            {
                continue;
            }

            var ihdr = chunks[i].Data;
            BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
            BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
            break;
        }

        return BuildPng(chunks);
    }

    public static byte[] PngWithExif() => PngWithChunks(("eXIf", Ascii("GPSLatitude=21.5851")));

    public static byte[] PngWithText() => PngWithChunks(
        ("tEXt", Concat(Ascii("Comment"), new byte[] { 0 }, Ascii("GPSLatitude=21.5851"))),
        ("zTXt", Concat(Ascii("Comment"), new byte[] { 0, 0 }, EmptyZlib)),
        ("iTXt", Concat(Ascii("Comment"), new byte[] { 0, 0 }, Ascii("en"), new byte[] { 0 }, Ascii("Comment"), new byte[] { 0 }, Ascii("GPSLatitude=21.5851"))));

    public static byte[] PngWithTime() => PngWithChunks(("tIME", new byte[] { 0x07, 0xEA, 0x0C, 0x01, 0x0A, 0x1E, 0x00 }));

    public static byte[] PngWithIcc() => PngWithChunks(("iCCP", Concat(Ascii("ICC"), new byte[] { 0, 0 }, EmptyZlib)));

    public static byte[] PngWithoutIend() => PngWithoutChunk("IEND");

    public static byte[] PngWithoutIdat() => PngWithoutChunk("IDAT");

    /// <summary>Flips the IHDR CRC so the chunk structure is intact but the checksum fails.</summary>
    public static byte[] PngWithBadCrc()
    {
        var png = Png();
        // IHDR CRC starts at byte 29: 8 signature + 4 length + 4 type + 13 data.
        png[29] ^= 0xFF;
        return png;
    }

    public static byte[] PngWithTrailingBytes()
    {
        var png = Png();
        var trailing = Ascii("TRAILING-JUNK");
        var result = new byte[png.Length + trailing.Length];
        png.CopyTo(result, 0);
        trailing.CopyTo(result, png.Length);
        return result;
    }

    /// <summary>Inserts an unknown critical chunk (first letter uppercase means critical).</summary>
    public static byte[] PngUnknownCritical() => PngWithChunks(("CgBI", new byte[] { 0x00, 0x00, 0x00, 0x00 }));

    // ----- JPEG helpers ------------------------------------------------------------------------

    private static byte[] LoadBaseJpeg() =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Images", "base-photo.jpg"));

    private static byte[] LoadBasePng() =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Images", "base-photo.png"));

    private static int FindJpegSof(byte[] jpeg)
    {
        var offset = 2; // skip SOI
        while (offset + 3 < jpeg.Length)
        {
            if (jpeg[offset] != 0xFF)
            {
                offset++;
                continue;
            }

            var marker = jpeg[offset + 1];
            if (marker == 0xD8 || marker == 0xD9)
            {
                offset += 2;
                continue;
            }

            if (marker is >= 0xC0 and <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
            {
                return offset;
            }

            var length = (jpeg[offset + 2] << 8) | jpeg[offset + 3];
            offset += 2 + length;
        }

        throw new InvalidOperationException("Base JPEG has no SOF marker.");
    }

    private static byte[] JpegSegment(byte marker, byte[] payload)
    {
        var segment = new byte[payload.Length + 4];
        segment[0] = 0xFF;
        segment[1] = marker;
        var length = payload.Length + 2;
        segment[2] = (byte)(length >> 8);
        segment[3] = (byte)length;
        payload.CopyTo(segment, 4);
        return segment;
    }

    private static byte[] InsertJpegSegment(byte[] jpeg, byte[] segment)
    {
        var result = new byte[jpeg.Length + segment.Length];
        result[0] = jpeg[0];
        result[1] = jpeg[1];
        segment.CopyTo(result, 2);
        Array.Copy(jpeg, 2, result, 2 + segment.Length, jpeg.Length - 2);
        return result;
    }

    // ----- PNG helpers -------------------------------------------------------------------------

    private static byte[] PngWithChunks(params (string Type, byte[] Data)[] extra)
    {
        var chunks = ReadPngChunks(BasePng());
        chunks.InsertRange(1, extra); // right after IHDR
        return BuildPng(chunks);
    }

    private static byte[] PngWithoutChunk(string type)
    {
        var chunks = ReadPngChunks(BasePng());
        chunks.RemoveAll(chunk => chunk.Type == type);
        return BuildPng(chunks);
    }

    private static List<(string Type, byte[] Data)> ReadPngChunks(byte[] png)
    {
        var chunks = new List<(string Type, byte[] Data)>();
        var offset = PngSignature.Length;
        while (offset + 12 <= png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset, 4));
            if (length < 0 || offset + 12 + length > png.Length)
            {
                break;
            }

            var type = Encoding.ASCII.GetString(png, offset + 4, 4);
            var data = new byte[length];
            Array.Copy(png, offset + 8, data, 0, length);
            chunks.Add((type, data));
            offset += 12 + length;
        }

        return chunks;
    }

    private static byte[] BuildPng(List<(string Type, byte[] Data)> chunks)
    {
        using var stream = new MemoryStream();
        stream.Write(PngSignature);
        var buffer = new byte[4];
        foreach (var (type, data) in chunks)
        {
            var typeBytes = Ascii(type);
            BinaryPrimitives.WriteInt32BigEndian(buffer, data.Length);
            stream.Write(buffer);
            stream.Write(typeBytes);
            stream.Write(data);
            BinaryPrimitives.WriteUInt32BigEndian(buffer, ComputeCrc(typeBytes, data));
            stream.Write(buffer);
        }

        return stream.ToArray();
    }

    private static uint ComputeCrc(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in type)
        {
            crc = Crc32Step(crc, value);
        }

        foreach (var value in data)
        {
            crc = Crc32Step(crc, value);
        }

        return crc ^ 0xFFFFFFFFu;
    }

    private static uint Crc32Step(uint crc, byte value)
    {
        crc ^= value;
        for (var bit = 0; bit < 8; bit++)
        {
            crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }

        return crc;
    }

    // ----- shared helpers ----------------------------------------------------------------------

    private static byte[] Clone(byte[] source) => (byte[])source.Clone();

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static byte[] Concat(params byte[][] parts)
    {
        var length = 0;
        foreach (var part in parts)
        {
            length += part.Length;
        }

        var result = new byte[length];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }

        return result;
    }
}

/// <summary>Proves the fixtures themselves are structurally valid or intentionally broken as named.</summary>
[TestFixture]
public sealed class ImageFixturesTests
{
    [Test]
    public void BaseFixtures_HaveCorrectMagicBytes()
    {
        var jpeg = ImageFixtures.BaseJpeg();
        Assert.That(jpeg[0], Is.EqualTo(0xFF));
        Assert.That(jpeg[1], Is.EqualTo(0xD8));

        var png = ImageFixtures.BasePng();
        Assert.That(png[..8], Is.EqualTo(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));
    }

    [Test]
    public void Jpeg_WithRequestedDimensions_PatchesSof()
    {
        var dimensions = ReadJpegDimensions(ImageFixtures.Jpeg(1234, 567));

        Assert.That(dimensions.Width, Is.EqualTo(1234));
        Assert.That(dimensions.Height, Is.EqualTo(567));
    }

    [Test]
    public void Png_WithRequestedDimensions_PatchesIhdrAndCrc()
    {
        var png = ImageFixtures.Png(321, 123);

        Assert.That(BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)), Is.EqualTo(321));
        Assert.That(BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)), Is.EqualTo(123));
        Assert.That(HasValidFirstChunkCrc(png), Is.True);
    }

    [Test]
    public void JpegMetadataVariants_ContainTheirMarkers()
    {
        Assert.That(ContainsAscii(ImageFixtures.JpegWithExif(), "Exif"), Is.True);
        Assert.That(ContainsAscii(ImageFixtures.JpegWithXmp(), "http://ns.adobe.com/xap/1.0/"), Is.True);
        Assert.That(ContainsAscii(ImageFixtures.JpegWithIptc(), "Photoshop 3.0"), Is.True);
        Assert.That(ContainsAscii(ImageFixtures.JpegWithComment(), "GPS Latitude"), Is.True);
        Assert.That(ContainsAscii(ImageFixtures.JpegWithIcc(), "ICC_PROFILE"), Is.True);
        Assert.That(ContainsAscii(ImageFixtures.JpegWithApp14(), "Adobe"), Is.True);

        var app0 = ImageFixtures.JpegWithApp0();
        Assert.That(app0[2], Is.EqualTo(0xFF));
        Assert.That(app0[3], Is.EqualTo(0xE0));
    }

    [Test]
    public void JpegMultipleScans_HasAtLeastTwoSos()
    {
        var jpeg = ImageFixtures.JpegWithMultipleScans();
        var scans = 0;
        for (var i = 0; i < jpeg.Length - 1; i++)
        {
            if (jpeg[i] == 0xFF && jpeg[i + 1] == 0xDA)
            {
                scans++;
            }
        }

        Assert.That(scans, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void JpegBrokenVariants_AreAsNamed()
    {
        Assert.That(EndsWith(ImageFixtures.JpegTruncated(), new byte[] { 0xFF, 0xD9 }), Is.False);

        var badLength = ImageFixtures.JpegWithBadSegmentLength();
        Assert.That((badLength[4] << 8) | badLength[5], Is.EqualTo(0xFFFF));

        Assert.That(ImageFixtures.JpegWithTrailingBytes().Length, Is.GreaterThan(ImageFixtures.BaseJpeg().Length));
    }

    [Test]
    public void PngMetadataVariants_ContainTheirChunkTypes()
    {
        Assert.That(ReadPngChunkTypes(ImageFixtures.PngWithExif()), Does.Contain("eXIf"));
        Assert.That(ReadPngChunkTypes(ImageFixtures.PngWithText()), Does.Contain("tEXt"));
        Assert.That(ReadPngChunkTypes(ImageFixtures.PngWithText()), Does.Contain("zTXt"));
        Assert.That(ReadPngChunkTypes(ImageFixtures.PngWithText()), Does.Contain("iTXt"));
        Assert.That(ReadPngChunkTypes(ImageFixtures.PngWithTime()), Does.Contain("tIME"));
        Assert.That(ReadPngChunkTypes(ImageFixtures.PngWithIcc()), Does.Contain("iCCP"));
        Assert.That(ReadPngChunkTypes(ImageFixtures.PngUnknownCritical()), Does.Contain("CgBI"));
    }

    [Test]
    public void PngBrokenVariants_AreAsNamed()
    {
        Assert.That(ReadPngChunkTypes(ImageFixtures.PngWithoutIend()), Does.Not.Contain("IEND"));
        Assert.That(ReadPngChunkTypes(ImageFixtures.PngWithoutIdat()), Does.Not.Contain("IDAT"));
        Assert.That(HasValidFirstChunkCrc(ImageFixtures.PngWithBadCrc()), Is.False);
        Assert.That(ImageFixtures.PngWithTrailingBytes().Length, Is.GreaterThan(ImageFixtures.Png().Length));
    }

    private static (int Width, int Height) ReadJpegDimensions(byte[] jpeg)
    {
        var offset = 2;
        while (offset + 8 < jpeg.Length)
        {
            Assert.That(jpeg[offset], Is.EqualTo(0xFF), "Expected a JPEG marker prefix.");
            var marker = jpeg[offset + 1];
            var length = (jpeg[offset + 2] << 8) | jpeg[offset + 3];
            if (marker is >= 0xC0 and <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
            {
                var height = (jpeg[offset + 5] << 8) | jpeg[offset + 6];
                var width = (jpeg[offset + 7] << 8) | jpeg[offset + 8];
                return (width, height);
            }

            offset += 2 + length;
        }

        Assert.Fail("SOF marker not found.");
        return default;
    }

    private static string[] ReadPngChunkTypes(byte[] png)
    {
        var types = new List<string>();
        var offset = 8;
        while (offset + 12 <= png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset, 4));
            types.Add(Encoding.ASCII.GetString(png, offset + 4, 4));
            offset += 12 + length;
        }

        return types.ToArray();
    }

    private static bool HasValidFirstChunkCrc(byte[] png)
    {
        var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(8, 4));
        var crcOffset = 8 + 8 + length;
        var expected = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(crcOffset, 4));
        var crc = 0xFFFFFFFFu;
        for (var i = 12; i < crcOffset; i++)
        {
            crc ^= png[i];
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return (crc ^ 0xFFFFFFFFu) == expected;
    }

    private static bool ContainsAscii(byte[] data, string text) =>
        data.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    private static bool EndsWith(byte[] data, byte[] suffix) =>
        data.Length >= suffix.Length && data.AsSpan(data.Length - suffix.Length).SequenceEqual(suffix);
}
