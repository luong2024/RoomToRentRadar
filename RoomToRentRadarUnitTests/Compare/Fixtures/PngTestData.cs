using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace RoomToRentRadarUnitTests.Compare.Fixtures;

/// <summary>
/// Result of validating a binary payload against RFC 2083 PNG framing rules
/// (8-byte magic signature, IHDR first chunk, CRC-32 per chunk, non-empty IDAT, terminating IEND).
/// </summary>
public sealed record PngInspectionResult(
    bool IsValid,
    int Width,
    int Height,
    bool HasIdat,
    bool HasIend,
    string? FailureReason);

/// <summary>
/// US10 / T10.2 (BR-CPR-03, GUARDRAILS §1.5.5): generates real RFC 2083 PNG binaries for
/// share-as-image tests and verifies exported PNG files at the byte and CRC-32 level.
/// </summary>
public static class PngTestData
{
    /// <summary>Standard 8-byte PNG file signature (RFC 2083 §3.1).</summary>
    public static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly uint[] Crc32Table = BuildCrc32Table();

    /// <summary>
    /// Creates a valid uncompressed-filter RGBA PNG image of the requested dimensions
    /// with valid zlib-compressed IDAT data and IEEE 802.3 CRC-32 checksums on every chunk.
    /// </summary>
    public static byte[] CreateValidPng(int width = 1, int height = 1)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "PNG width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "PNG height must be positive.");
        }

        using var output = new MemoryStream();
        output.Write(Signature);

        // IHDR: width (4), height (4), bitDepth=8, colorType=6 (RGBA), compression=0, filter=0, interlace=0
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // 8 bits per channel
        ihdr[9] = 6; // Truecolour with alpha
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(output, "IHDR", ihdr);

        // IDAT: each scanline starts with filter byte 0x00 followed by RGBA pixels (opaque brand teal).
        var rawScanlines = new byte[height * (1 + width * 4)];
        for (var y = 0; y < height; y++)
        {
            var rowOffset = y * (1 + width * 4);
            rawScanlines[rowOffset] = 0; // Filter type 0 (None)
            for (var x = 0; x < width; x++)
            {
                var pixelOffset = rowOffset + 1 + x * 4;
                rawScanlines[pixelOffset] = 0x14;     // R
                rawScanlines[pixelOffset + 1] = 0x6C; // G
                rawScanlines[pixelOffset + 2] = 0x94; // B
                rawScanlines[pixelOffset + 3] = 0xFF; // A
            }
        }

        byte[] compressedIdat;
        using (var idatBuffer = new MemoryStream())
        {
            using (var zlib = new ZLibStream(idatBuffer, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(rawScanlines, 0, rawScanlines.Length);
            }

            compressedIdat = idatBuffer.ToArray();
        }

        WriteChunk(output, "IDAT", compressedIdat);
        WriteChunk(output, "IEND", []);

        return output.ToArray();
    }

    public static PngInspectionResult InspectFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return Invalid("File does not exist.");
        }

        return Inspect(File.ReadAllBytes(filePath));
    }

    public static PngInspectionResult Inspect(byte[]? bytes)
    {
        if (bytes is null || bytes.Length < Signature.Length)
        {
            return Invalid("Payload is shorter than the 8-byte PNG signature.");
        }

        if (!bytes.AsSpan(0, Signature.Length).SequenceEqual(Signature))
        {
            return Invalid("Payload does not start with the PNG magic signature (89 50 4E 47 0D 0A 1A 0A).");
        }

        var offset = Signature.Length;
        var chunkIndex = 0;
        var width = 0;
        var height = 0;
        var hasIdat = false;
        var hasIend = false;

        while (offset < bytes.Length)
        {
            if (hasIend)
            {
                return Invalid("Unexpected trailing bytes after IEND chunk.");
            }

            if (offset + 12 > bytes.Length)
            {
                return Invalid("Truncated PNG chunk header/CRC.");
            }

            var lengthUint = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset, 4));
            if (lengthUint > int.MaxValue || offset + 12L + lengthUint > bytes.Length)
            {
                return Invalid("Chunk length exceeds payload size.");
            }

            var length = (int)lengthUint;
            var typeSpan = bytes.AsSpan(offset + 4, 4);
            var type = Encoding.ASCII.GetString(typeSpan);
            var dataSpan = bytes.AsSpan(offset + 8, length);
            var expectedCrc = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset + 8 + length, 4));
            var actualCrc = ComputeCrc32(bytes.AsSpan(offset + 4, 4 + length));

            if (expectedCrc != actualCrc)
            {
                return Invalid($"CRC-32 mismatch in chunk '{type}'.");
            }

            if (chunkIndex == 0)
            {
                if (!string.Equals(type, "IHDR", StringComparison.Ordinal) || length != 13)
                {
                    return Invalid("First PNG chunk must be a 13-byte IHDR chunk.");
                }

                width = BinaryPrimitives.ReadInt32BigEndian(dataSpan.Slice(0, 4));
                height = BinaryPrimitives.ReadInt32BigEndian(dataSpan.Slice(4, 4));
                if (width <= 0 || height <= 0)
                {
                    return Invalid("IHDR dimensions must be positive.");
                }
            }
            else if (string.Equals(type, "IDAT", StringComparison.Ordinal))
            {
                if (length > 0)
                {
                    hasIdat = true;
                }
            }
            else if (string.Equals(type, "IEND", StringComparison.Ordinal))
            {
                if (length != 0)
                {
                    return Invalid("IEND chunk must have length 0.");
                }

                hasIend = true;
            }

            offset += 12 + length;
            chunkIndex++;
        }

        if (chunkIndex == 0)
        {
            return Invalid("PNG payload contains no chunks.");
        }

        if (!hasIdat)
        {
            return Invalid("PNG payload contains no non-empty IDAT chunk.");
        }

        if (!hasIend)
        {
            return Invalid("PNG payload is missing terminating IEND chunk.");
        }

        return new PngInspectionResult(true, width, height, hasIdat, hasIend, null);
    }

    private static PngInspectionResult Invalid(string reason) =>
        new(false, 0, 0, false, false, reason);

    private static void WriteChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(header.Slice(0, 4), data.Length);
        Encoding.ASCII.GetBytes(type, header.Slice(4, 4));

        var crcInput = new byte[4 + data.Length];
        header.Slice(4, 4).CopyTo(crcInput);
        data.CopyTo(crcInput.AsSpan(4));

        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, ComputeCrc32(crcInput));

        stream.Write(header);
        stream.Write(data);
        stream.Write(crcBytes);
    }

    internal static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFF_FFFFu;
        foreach (var b in data)
        {
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc ^ 0xFFFF_FFFFu;
    }

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var bit = 0; bit < 8; bit++)
            {
                c = (c & 1) != 0 ? 0xEDB8_8320u ^ (c >> 1) : c >> 1;
            }

            table[i] = c;
        }

        return table;
    }
}
