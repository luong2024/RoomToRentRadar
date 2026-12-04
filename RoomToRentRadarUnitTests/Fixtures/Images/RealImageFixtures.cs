using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace RoomToRentRadarUnitTests.Fixtures.Images;

/// <summary>
/// Deterministic fixtures with REAL pixel content, generated in memory with SkiaSharp so no new
/// binary files are committed (implementation_plan.md §4). Unlike <see cref="ImageFixtures"/>, whose
/// JPEG/PNG variants only patch header dimensions on a small committed base image, every file built
/// here decodes at exactly the requested width × height:
/// <list type="bullet">
/// <item><see cref="Jpeg"/> / <see cref="Png"/>: gradient + quadrant markers; the PNG variant can
/// carry a transparent left band (alpha = 0) to prove white flattening.</item>
/// <item><see cref="JpegWithOrientation"/>: four solid corner quadrants plus a real little-endian
/// EXIF APP1 segment holding the 0x0112 Orientation tag, to prove pixel normalization.</item>
/// <item><see cref="PngWithOrientation"/>: the same four solid quadrants encoded as a real PNG plus a
/// valid <c>eXIf</c> chunk (bare little-endian TIFF block) right after IHDR;
/// <see cref="ReadOrigin"/> reports whether <c>SKCodec</c> sees the tag on this platform.</item>
/// <item><see cref="PanoramaJpeg"/> / <see cref="PanoramaPng"/>: 2:1 panoramas.</item>
/// <item><see cref="NoiseJpeg"/>: fixed-seed high-frequency noise (luma only, so the encoded input
/// stays well below the 10 MiB upload limit) to drive the adaptive quality/shrink ladder.</item>
/// <item><see cref="JpegDecodeFailureCorruptHuffman"/> / <see cref="PngDecodeFailureHeaderMismatch"/>:
/// containers that pass <see cref="RoomToRentRadar.Domain.Services.ImageStructureValidator"/> but
/// cannot be decoded to pixels (IMG-08).</item>
/// </list>
/// </summary>
internal static class RealImageFixtures
{
    public static readonly SKColor TopLeft = SKColors.Red;
    public static readonly SKColor TopRight = SKColors.Lime; // pure green
    public static readonly SKColor BottomLeft = SKColors.Blue;
    public static readonly SKColor BottomRight = SKColors.Yellow;

    private const byte App1Marker = 0xE1;
    private const byte DhtMarker = 0xC4;
    private const byte SosMarker = 0xDA;
    private const uint NoiseSeed = 0x2545F491u;

    // ------------------------------------------------------------------ public fixtures

    /// <summary>Deterministic gradient with the four quadrant markers, encoded as a real JPEG.</summary>
    public static byte[] Jpeg(int width = 1600, int height = 900, int quality = 90)
    {
        var pixels = GradientPixels(width, height);
        AddQuadrantMarkers(pixels, width, height);
        return Encode(width, height, SKAlphaType.Opaque, pixels, SKEncodedImageFormat.Jpeg, quality);
    }

    /// <summary>
    /// RGBA PNG. When <paramref name="withTransparentArea"/> is true the left 40 % of the columns
    /// have alpha = 0 (and premultiplied RGB = 0), verified by decoding the encoded bytes.
    /// </summary>
    public static byte[] Png(int width = 1600, int height = 900, bool withTransparentArea = false)
    {
        var pixels = GradientPixels(width, height);
        if (withTransparentArea)
        {
            ClearLeftFortyPercent(pixels, width, height);
        }
        else
        {
            AddQuadrantMarkers(pixels, width, height);
        }

        var png = Encode(width, height, SKAlphaType.Premul, pixels, SKEncodedImageFormat.Png, 100);

        if (withTransparentArea)
        {
            using var decoded = SKBitmap.Decode(png)
                ?? throw new InvalidOperationException("The generated PNG must decode.");
            var sample = decoded.GetPixel(width / 5, height / 2);
            if (sample.Alpha != 0)
            {
                throw new InvalidOperationException("The transparent-area fixture failed to encode alpha = 0.");
            }
        }

        return png;
    }

    /// <summary>
    /// Stored pixels are four solid quadrants (TopLeft/TopRight/BottomLeft/BottomRight colors, stored
    /// order); a real EXIF APP1 segment with Orientation = <paramref name="orientation"/> is inserted
    /// right after SOI so the display orientation differs from the stored one for 2..8.
    /// </summary>
    public static byte[] JpegWithOrientation(int width, int height, int orientation)
    {
        if (orientation is < 1 or > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(orientation), orientation, "EXIF orientation must be 1..8.");
        }

        var pixels = QuadrantPixels(width, height);
        var jpeg = Encode(width, height, SKAlphaType.Opaque, pixels, SKEncodedImageFormat.Jpeg, 90);

        // APP1 length = payload + 2; payload = "Exif\0\0" + TIFF (II 2A 00, IFD0 @ 8, one entry).
        return InsertJpegSegment(jpeg, JpegSegment(App1Marker, ExifOrientationPayload(orientation)));
    }

    /// <summary>
    /// Real RGBA PNG drawn with the same four solid quadrants as <see cref="JpegWithOrientation"/> plus
    /// a valid <c>eXIf</c> chunk inserted immediately after IHDR. Unlike the JPEG APP1 payload, the
    /// chunk data is the bare little-endian TIFF block (no "Exif\0\0" prefix): header "II" 2A 00,
    /// IFD0 at offset 8, one entry (tag 0x0112 Orientation, type SHORT, count 1) and a zero next-IFD
    /// offset. The stored pixel colors are whatever the PNG encoder produces; tests must not rely on
    /// the quadrants surviving byte-identically.
    /// </summary>
    public static byte[] PngWithOrientation(int width, int height, int orientation)
    {
        if (orientation is < 1 or > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(orientation), orientation, "EXIF orientation must be 1..8.");
        }

        var png = Encode(width, height, SKAlphaType.Premul, QuadrantPixels(width, height), SKEncodedImageFormat.Png, 100);

        // IHDR is the first chunk: 4-byte length @8, type @12, 13 data bytes, CRC last → next chunk @8+12+13.
        if (Encoding.ASCII.GetString(png, 12, 4) != "IHDR")
        {
            throw new InvalidOperationException("The PNG encoder did not start with IHDR.");
        }

        var insertAt = 8 + 12 + BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(8, 4));

        var tiff = ExifOrientationTiff(orientation);
        var chunk = new byte[12 + tiff.Length]; // length + "eXIf" + TIFF data + CRC
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(0, 4), tiff.Length);
        Encoding.ASCII.GetBytes("eXIf").CopyTo(chunk, 4);
        tiff.CopyTo(chunk, 8);
        BinaryPrimitives.WriteUInt32BigEndian(
            chunk.AsSpan(8 + tiff.Length, 4),
            ComputePngCrc(chunk.AsSpan(4, 4 + tiff.Length)));

        var result = new byte[png.Length + chunk.Length];
        Array.Copy(png, 0, result, 0, insertAt);
        chunk.CopyTo(result, insertAt);
        Array.Copy(png, insertAt, result, insertAt + chunk.Length, png.Length - insertAt);
        return result;
    }

    public static byte[] PanoramaJpeg(int width) => Jpeg(width, width / 2);

    public static byte[] PanoramaPng(int width) => Png(width, width / 2);

    /// <summary>
    /// High-frequency pseudo-random pixels from a fixed xorshift32 seed (deterministic across runs).
    /// Luma noise keeps the encoded input comfortably below the 10 MiB upload limit while still
    /// forcing the adaptive JPEG quality ladder + 0.85× shrink steps for the renditions.
    /// </summary>
    public static byte[] NoiseJpeg(int width = 2400, int height = 1800, int quality = 95)
    {
        var pixels = new byte[checked(width * height * 4)];
        var state = NoiseSeed;
        for (var index = 0; index < pixels.Length; index += 4)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            var value = (byte)(state >> 24);
            pixels[index] = value;
            pixels[index + 1] = value;
            pixels[index + 2] = value;
            pixels[index + 3] = 255;
        }

        return Encode(width, height, SKAlphaType.Opaque, pixels, SKEncodedImageFormat.Jpeg, quality);
    }

    /// <summary>
    /// Structurally valid JPEG (unchanged segment lengths, intact EOI) whose first DHT segment is
    /// replaced by an over-full DC Huffman table: 3 codes of length 1 cannot fit in a 1-bit alphabet.
    /// <c>jpeg_read_header</c> (run by <c>SKCodec.Create</c>) only stores the raw table, but
    /// <c>jpeg_make_d_derived_tbl</c> runs at <c>jpeg_start_decompress</c> — reached from
    /// <c>SKCodec.GetPixels</c> — and raises JERR_BAD_HUFF_TABLE ("Bogus Huffman table definition"),
    /// which Skia surfaces as a non-Success result. If an encoder wrote several tables in that first
    /// DHT segment, the scan then also references a missing AC table and still fails at start-up.
    /// </summary>
    public static byte[] JpegDecodeFailureCorruptHuffman()
    {
        var jpeg = Jpeg(320, 240, 90);
        var dhtOffset = FindJpegSegment(jpeg, DhtMarker);
        var originalLength = (jpeg[dhtOffset + 2] << 8) | jpeg[dhtOffset + 3];

        // FF C4 | length 22 (2 + 1 + 16 counts + 3 symbols) | class 0 / id 0 | counts: 3 × 1-bit
        // | three symbol bytes. Header/segment geometry stays valid; only the table is over-full.
        byte[] corruptDht =
        [
            0xFF, DhtMarker, 0x00, 0x16,
            0x00,
            0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00
        ];

        var segmentEnd = dhtOffset + 2 + originalLength;
        var result = new byte[jpeg.Length - (2 + originalLength) + corruptDht.Length];
        Array.Copy(jpeg, 0, result, 0, dhtOffset);
        corruptDht.CopyTo(result, dhtOffset);
        Array.Copy(jpeg, segmentEnd, result, dhtOffset + corruptDht.Length, jpeg.Length - segmentEnd);
        return result;
    }

    /// <summary>
    /// A real 2×2 RGB PNG whose IHDR is patched to 800×600 with a recomputed CRC: the chunk chain and
    /// every CRC stay valid (so the structure validator accepts it), but the zlib IDAT stream only
    /// carries 2×2 pixels, so the decoder fails with "not enough image data".
    /// </summary>
    public static byte[] PngDecodeFailureHeaderMismatch()
    {
        var png = Encode(2, 2, SKAlphaType.Opaque, SolidPixels(2, 2, SKColors.CornflowerBlue), SKEncodedImageFormat.Png, 100);

        // IHDR is the first chunk: length @8, type @12, data @16 (width 16..19, height 20..23), CRC @29.
        if (Encoding.ASCII.GetString(png, 12, 4) != "IHDR")
        {
            throw new InvalidOperationException("The PNG encoder did not start with IHDR.");
        }

        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16, 4), 800);
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20, 4), 600);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(29, 4), ComputePngCrc(png.AsSpan(12, 17)));
        return png;
    }

    /// <summary>Header dimensions of a JPEG or PNG, read through <c>SKCodec</c>.</summary>
    public static (int Width, int Height) Dimensions(byte[] image)
    {
        using var data = SKData.CreateCopy(image);
        using var codec = SKCodec.Create(data)
            ?? throw new InvalidOperationException("Expected a decodable JPEG or PNG.");
        return (codec.Info.Width, codec.Info.Height);
    }

    /// <summary>
    /// The EXIF orientation <c>SKCodec</c> reports for a JPEG or PNG. For PNG this depends on the
    /// platform decoder exposing the <c>eXIf</c> chunk — the production pipeline can only normalize
    /// PNG orientation when this returns a non-<see cref="SKEncodedOrigin.TopLeft"/> value.
    /// </summary>
    public static SKEncodedOrigin ReadOrigin(byte[] image)
    {
        using var data = SKData.CreateCopy(image);
        using var codec = SKCodec.Create(data)
            ?? throw new InvalidOperationException("Expected a decodable JPEG or PNG.");
        return codec.EncodedOrigin;
    }

    // ------------------------------------------------------------------ pixel builders

    /// <summary>Deterministic full-range gradient: red tracks x, green tracks y, blue tracks x + y.</summary>
    private static byte[] GradientPixels(int width, int height)
    {
        var pixels = new byte[checked(width * height * 4)];
        var maxX = Math.Max(1, width - 1);
        var maxY = Math.Max(1, height - 1);
        var maxSum = Math.Max(1, width + height - 2);
        for (var y = 0; y < height; y++)
        {
            var row = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                var index = row + x * 4;
                pixels[index] = (byte)(x * 255 / maxX);
                pixels[index + 1] = (byte)(y * 255 / maxY);
                pixels[index + 2] = (byte)((x + y) * 255 / maxSum);
                pixels[index + 3] = 255;
            }
        }

        return pixels;
    }

    /// <summary>Opaque small squares centered in each quadrant using the corner marker colors.</summary>
    private static void AddQuadrantMarkers(byte[] pixels, int width, int height)
    {
        var half = Math.Max(1, Math.Min(width, height) / 16);
        PaintMarker(pixels, width, height, width / 4, height / 4, half, TopLeft);
        PaintMarker(pixels, width, height, width * 3 / 4, height / 4, half, TopRight);
        PaintMarker(pixels, width, height, width / 4, height * 3 / 4, half, BottomLeft);
        PaintMarker(pixels, width, height, width * 3 / 4, height * 3 / 4, half, BottomRight);
    }

    private static void PaintMarker(byte[] pixels, int width, int height, int centerX, int centerY, int half, SKColor color)
    {
        var left = Math.Max(0, centerX - half);
        var right = Math.Min(width - 1, centerX + half);
        var top = Math.Max(0, centerY - half);
        var bottom = Math.Min(height - 1, centerY + half);
        for (var y = top; y <= bottom; y++)
        {
            var row = y * width * 4;
            for (var x = left; x <= right; x++)
            {
                var index = row + x * 4;
                pixels[index] = color.Red;
                pixels[index + 1] = color.Green;
                pixels[index + 2] = color.Blue;
                pixels[index + 3] = 255;
            }
        }
    }

    /// <summary>Zeroes RGBA in the left 40 % of columns (premultiplied transparent pixels).</summary>
    private static void ClearLeftFortyPercent(byte[] pixels, int width, int height)
    {
        var transparentColumns = width * 2 / 5;
        for (var y = 0; y < height; y++)
        {
            var row = y * width * 4;
            for (var x = 0; x < transparentColumns; x++)
            {
                var index = row + x * 4;
                pixels[index] = 0;
                pixels[index + 1] = 0;
                pixels[index + 2] = 0;
                pixels[index + 3] = 0;
            }
        }
    }

    private static byte[] QuadrantPixels(int width, int height)
    {
        var pixels = new byte[checked(width * height * 4)];
        var halfWidth = width / 2;
        var halfHeight = height / 2;
        for (var y = 0; y < height; y++)
        {
            var row = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                var color = x < halfWidth
                    ? (y < halfHeight ? TopLeft : BottomLeft)
                    : (y < halfHeight ? TopRight : BottomRight);
                var index = row + x * 4;
                pixels[index] = color.Red;
                pixels[index + 1] = color.Green;
                pixels[index + 2] = color.Blue;
                pixels[index + 3] = 255;
            }
        }

        return pixels;
    }

    private static byte[] SolidPixels(int width, int height, SKColor color)
    {
        var pixels = new byte[checked(width * height * 4)];
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index] = color.Red;
            pixels[index + 1] = color.Green;
            pixels[index + 2] = color.Blue;
            pixels[index + 3] = color.Alpha;
        }

        return pixels;
    }

    // ------------------------------------------------------------------ encoding helpers

    private static byte[] Encode(
        int width,
        int height,
        SKAlphaType alphaType,
        byte[] rgba,
        SKEncodedImageFormat format,
        int quality)
    {
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, alphaType);
        using var image = SKImage.FromPixelCopy(info, rgba);
        using var data = image.Encode(format, quality)
            ?? throw new InvalidOperationException($"The fixture could not be encoded as {format}.");
        return data.ToArray();
    }

    // ------------------------------------------------------------------ EXIF / PNG / JPEG helpers

    /// <summary>
    /// Minimal valid EXIF payload for a JPEG APP1 segment: the "Exif\0\0" identifier followed by the
    /// bare <see cref="ExifOrientationTiff"/> block. <see cref="JpegSegment"/> adds the length bytes.
    /// </summary>
    private static byte[] ExifOrientationPayload(int orientation)
    {
        var tiff = ExifOrientationTiff(orientation);
        var payload = new byte[6 + tiff.Length];
        payload[0] = (byte)'E';
        payload[1] = (byte)'x';
        payload[2] = (byte)'i';
        payload[3] = (byte)'f';
        payload[4] = 0;
        payload[5] = 0;
        tiff.CopyTo(payload, 6);
        return payload;
    }

    /// <summary>
    /// Bare little-endian TIFF block for the 0x0112 Orientation tag (no "Exif\0\0" prefix — that is
    /// what a PNG <c>eXIf</c> chunk stores): TIFF header "II" 2A 00 with IFD0 at offset 8, exactly one
    /// IFD entry (tag 0x0112, type SHORT, count 1, value = <paramref name="orientation"/>) and a zero
    /// next-IFD offset.
    /// </summary>
    private static byte[] ExifOrientationTiff(int orientation)
    {
        var tiff = new byte[8 + 2 + 12 + 4];
        tiff[0] = 0x49; // 'I'
        tiff[1] = 0x49; // 'I' (little-endian)
        tiff[2] = 0x2A; // 42
        tiff[3] = 0x00;
        tiff[4] = 0x08; // IFD0 starts at TIFF offset 8

        tiff[8] = 0x01; // one directory entry
        tiff[9] = 0x00;

        tiff[10] = 0x12; // tag 0x0112, little-endian
        tiff[11] = 0x01;
        tiff[12] = 0x03; // type SHORT
        tiff[13] = 0x00;
        tiff[14] = 0x01; // count = 1
        tiff[18] = (byte)orientation; // value, upper two bytes stay 0
        // Bytes 22..25 (next IFD offset) stay 0.
        return tiff;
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

    /// <summary>Walks the pre-scan marker chain (never the entropy data) and returns the marker offset.</summary>
    private static int FindJpegSegment(byte[] jpeg, byte marker)
    {
        var offset = 2;
        while (offset + 4 <= jpeg.Length)
        {
            if (jpeg[offset] != 0xFF)
            {
                throw new InvalidOperationException("Unexpected byte outside a JPEG marker segment.");
            }

            var code = jpeg[offset + 1];
            if (code == SosMarker)
            {
                break;
            }

            var length = (jpeg[offset + 2] << 8) | jpeg[offset + 3];
            if (code == marker)
            {
                return offset;
            }

            offset += 2 + length;
        }

        throw new InvalidOperationException($"The encoded JPEG has no 0xFF{marker:X2} segment.");
    }

    // ------------------------------------------------------------------ PNG helpers

    /// <summary>PNG CRC-32 (reflected polynomial 0xEDB88320) over the chunk type and data bytes.</summary>
    private static uint ComputePngCrc(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return crc ^ 0xFFFFFFFFu;
    }
}
