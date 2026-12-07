namespace RoomToRentRadar.Domain.Services;

/// <summary>BR-MED-02: accepted binary formats (detected from magic bytes, never the extension).</summary>
public enum ImageFormat
{
    Jpeg,
    Png,
}

/// <summary>
/// A contiguous slice of the original file. <see cref="Keep"/> is true when the metadata policy
/// (BR-MED-04 / ADR-008) says the processor must keep these bytes; false when they must be dropped.
/// </summary>
public readonly record struct ImageStructureSegment(int Offset, int Length, bool Keep);

/// <summary>
/// BR-MED-02 / BR-MED-04: full structural description of a valid JPEG or PNG. <see cref="EndOffset"/>
/// is exclusive: bytes after the EOI/IEND terminator are intentionally dropped.
/// </summary>
public sealed record ImageStructure(
    ImageFormat Format,
    int Width,
    int Height,
    int EndOffset,
    IReadOnlyList<ImageStructureSegment> Segments);

/// <summary>
/// BR-MED-02 / BR-MED-04: strict, zero-NuGet structural validation of JPEG and PNG. It parses the
/// whole marker/chunk chain (not just the header) and reports the bytes to keep so the processor can
/// strip private metadata. Invalid input never throws; the methods return false and a null structure.
/// </summary>
public static class ImageStructureValidator
{
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> IccProfileSignature =>
        [0x49, 0x43, 0x43, 0x5F, 0x50, 0x52, 0x4F, 0x46, 0x49, 0x4C, 0x45, 0x00]; // "ICC_PROFILE\0"

    private static ReadOnlySpan<byte> JfifSignature => "JFIF\0"u8;

    private static ReadOnlySpan<byte> AdobeSignature => "Adobe"u8;

    /// <summary>Parses a complete JPEG (SOI … EOI). Returns false for any truncation or unsupported marker.</summary>
    public static bool TryParseJpeg(ReadOnlySpan<byte> data, out ImageStructure? structure)
    {
        structure = null;

        if (data.Length < 2 || data[0] != 0xFF || data[1] != 0xD8)
        {
            return false;
        }

        var segments = new List<ImageStructureSegment> { new(0, 2, true) }; // SOI

        var pos = 2;
        var sawSof = false;
        var sawSos = false;
        var sawEoi = false;
        var width = 0;
        var height = 0;
        var endOffset = 0;

        while (pos < data.Length)
        {
            if (data[pos] != 0xFF)
            {
                return false;
            }

            var markerStart = pos;
            while (pos < data.Length && data[pos] == 0xFF)
            {
                pos++; // skip fill bytes
            }

            if (pos >= data.Length)
            {
                return false; // truncated marker
            }

            var marker = data[pos];
            pos++;

            if (marker == 0x00 || marker == 0xD8)
            {
                return false; // stuffed byte outside entropy data, or a duplicate SOI
            }

            if (marker == 0xD9) // EOI
            {
                segments.Add(new ImageStructureSegment(markerStart, pos - markerStart, true));
                sawEoi = true;
                endOffset = pos;
                break;
            }

            if (marker == 0x01 || marker is >= 0xD0 and <= 0xD7)
            {
                segments.Add(new ImageStructureSegment(markerStart, pos - markerStart, true));
                continue;
            }

            if (!IsSupportedJpegSegmentMarker(marker))
            {
                return false;
            }

            if (data.Length - pos < 2)
            {
                return false; // truncated length bytes
            }

            var length = (data[pos] << 8) | data[pos + 1];
            if (length < 2 || length > data.Length - pos)
            {
                return false; // segment runs past the end of the file
            }

            var segmentEnd = pos + length;

            if (marker is 0xC0 or 0xC1 or 0xC2) // SOF0 / SOF1 / SOF2
            {
                if (sawSof || length < 8)
                {
                    return false;
                }

                var payload = pos + 2;
                var parsedHeight = (data[payload + 1] << 8) | data[payload + 2];
                var parsedWidth = (data[payload + 3] << 8) | data[payload + 4];
                var components = data[payload + 5];
                if (parsedWidth <= 0 || parsedHeight <= 0 || components is < 1 or > 4 || length != 8 + 3 * components)
                {
                    return false;
                }

                width = parsedWidth;
                height = parsedHeight;
                sawSof = true;
                segments.Add(new ImageStructureSegment(markerStart, segmentEnd - markerStart, true));
                pos = segmentEnd;
                continue;
            }

            if (marker == 0xDA) // SOS + entropy-coded scan
            {
                if (!sawSof)
                {
                    return false; // SOS before any supported SOF
                }

                var scanEnd = FindJpegScanEnd(data, segmentEnd);
                if (scanEnd <= segmentEnd)
                {
                    return false; // truncated scan or no entropy-coded data
                }

                segments.Add(new ImageStructureSegment(markerStart, scanEnd - markerStart, true));
                sawSos = true;
                pos = scanEnd;
                continue;
            }

            var keep = marker switch
            {
                0xDB or 0xC4 or 0xDD or 0xDC => true,                 // DQT, DHT, DRI, DNL
                0xE0 => IsJfifApp0(data.Slice(pos + 2, length - 2)),  // APP0 only for JFIF
                0xEE => IsAdobeApp14(data.Slice(pos + 2, length - 2)), // APP14 only for Adobe
                0xE2 => IsIccProfile(data.Slice(pos + 2, length - 2)),
                _ => false,                                           // EXIF, IPTC, other APPn and COM
            };
            segments.Add(new ImageStructureSegment(markerStart, segmentEnd - markerStart, keep));
            pos = segmentEnd;
        }

        if (!sawEoi || !sawSof || !sawSos)
        {
            return false;
        }

        structure = new ImageStructure(ImageFormat.Jpeg, width, height, endOffset, segments);
        return true;
    }

    /// <summary>Parses a complete PNG (signature … IEND). Returns false for any truncation or bad CRC.</summary>
    public static bool TryParsePng(ReadOnlySpan<byte> data, out ImageStructure? structure)
    {
        structure = null;

        if (data.Length < 8 || !data[..8].SequenceEqual(PngSignature))
        {
            return false;
        }

        var segments = new List<ImageStructureSegment> { new(0, 8, true) }; // signature

        var pos = 8;
        var sawHeader = false;
        var sawData = false;
        var sawEnd = false;
        var width = 0;
        var height = 0;
        var endOffset = 0;

        while (pos < data.Length)
        {
            if (data.Length - pos < 8)
            {
                return false; // truncated length + type
            }

            var length = ReadBigEndianUInt32(data.Slice(pos, 4));
            if (length > int.MaxValue - 12)
            {
                return false;
            }

            var chunkLength = (int)length;
            var chunkTotal = 12 + chunkLength;
            if (chunkTotal > data.Length - pos)
            {
                return false; // truncated chunk
            }

            var type = data.Slice(pos + 4, 4);
            var dataStart = pos + 8;
            var storedCrc = (uint)ReadBigEndianUInt32(data.Slice(dataStart + chunkLength, 4));
            if (storedCrc != ComputeCrc32(data.Slice(pos + 4, 4 + chunkLength)))
            {
                return false;
            }

            if (!sawHeader && !ChunkTypeEquals(type, "IHDR"))
            {
                return false; // first chunk must be IHDR
            }

            if (ChunkTypeEquals(type, "IHDR"))
            {
                if (sawHeader || chunkLength != 13)
                {
                    return false;
                }

                var parsedWidth = ReadBigEndianUInt32(data.Slice(dataStart, 4));
                var parsedHeight = ReadBigEndianUInt32(data.Slice(dataStart + 4, 4));
                if (parsedWidth <= 0 || parsedHeight <= 0 || parsedWidth > int.MaxValue || parsedHeight > int.MaxValue)
                {
                    return false;
                }

                width = (int)parsedWidth;
                height = (int)parsedHeight;
                sawHeader = true;
                segments.Add(new ImageStructureSegment(pos, chunkTotal, true));
            }
            else if (ChunkTypeEquals(type, "IEND"))
            {
                if (chunkLength != 0)
                {
                    return false;
                }

                sawEnd = true;
                segments.Add(new ImageStructureSegment(pos, chunkTotal, true));
                pos += chunkTotal;
                endOffset = pos;
                break;
            }
            else
            {
                var isPlte = ChunkTypeEquals(type, "PLTE");
                var isIdat = ChunkTypeEquals(type, "IDAT");
                var critical = (type[0] & 0x20) == 0;
                if (critical && !isPlte && !isIdat)
                {
                    return false; // unknown critical chunk
                }

                if (isIdat)
                {
                    sawData = true;
                }

                segments.Add(new ImageStructureSegment(pos, chunkTotal, isIdat || IsPngChunkKept(type)));
            }

            pos += chunkTotal;
        }

        if (!sawHeader || !sawData || !sawEnd)
        {
            return false;
        }

        structure = new ImageStructure(ImageFormat.Png, width, height, endOffset, segments);
        return true;
    }

    private static bool IsSupportedJpegSegmentMarker(byte marker) => marker switch
    {
        0xC0 or 0xC1 or 0xC2 => true,          // SOF0 / SOF1 / SOF2
        0xC4 or 0xDB or 0xDD or 0xDC => true,  // DHT, DQT, DRI, DNL
        0xDA or 0xFE => true,                  // SOS, COM
        >= 0xE0 and <= 0xEF => true,           // APPn
        _ => false,                            // unsupported/reserved markers
    };

    /// <summary>Scans entropy-coded bytes and returns the offset of the next real marker (or -1).</summary>
    private static int FindJpegScanEnd(ReadOnlySpan<byte> data, int pos)
    {
        while (pos < data.Length)
        {
            if (data[pos] != 0xFF)
            {
                pos++;
                continue;
            }

            var markerStart = pos;
            var next = pos + 1;
            while (next < data.Length && data[next] == 0xFF)
            {
                next++;
            }

            if (next >= data.Length)
            {
                return -1; // truncated
            }

            var code = data[next];
            if (code == 0x00 || code is >= 0xD0 and <= 0xD7)
            {
                pos = next + 1; // stuffed byte or restart marker: stays inside the scan
                continue;
            }

            return markerStart; // real marker terminates the scan
        }

        return -1;
    }

    private static bool IsIccProfile(ReadOnlySpan<byte> payload) => StartsWith(payload, IccProfileSignature);

    private static bool IsJfifApp0(ReadOnlySpan<byte> payload) => StartsWith(payload, JfifSignature);

    private static bool IsAdobeApp14(ReadOnlySpan<byte> payload) => StartsWith(payload, AdobeSignature);

    /// <summary>Length-safe prefix check; returns false when the payload is shorter than the prefix.</summary>
    private static bool StartsWith(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> prefix) =>
        payload.Length >= prefix.Length && payload[..prefix.Length].SequenceEqual(prefix);

    private static bool IsPngChunkKept(ReadOnlySpan<byte> type) =>
        ChunkTypeEquals(type, "PLTE") ||
        ChunkTypeEquals(type, "iCCP") ||
        ChunkTypeEquals(type, "sRGB") ||
        ChunkTypeEquals(type, "gAMA") ||
        ChunkTypeEquals(type, "cHRM") ||
        ChunkTypeEquals(type, "pHYs") ||
        ChunkTypeEquals(type, "tRNS") ||
        ChunkTypeEquals(type, "bKGD") ||
        ChunkTypeEquals(type, "sBIT") ||
        ChunkTypeEquals(type, "hIST");

    private static bool ChunkTypeEquals(ReadOnlySpan<byte> type, string name)
    {
        if (type.Length != name.Length)
        {
            return false;
        }

        for (var i = 0; i < name.Length; i++)
        {
            if (type[i] != (byte)name[i])
            {
                return false;
            }
        }

        return true;
    }

    private static long ReadBigEndianUInt32(ReadOnlySpan<byte> bytes) =>
        ((long)bytes[0] << 24) | ((long)bytes[1] << 16) | ((long)bytes[2] << 8) | bytes[3];

    /// <summary>PNG CRC-32 (reflected polynomial 0xEDB88320) over the chunk type and data bytes.</summary>
    private static uint ComputeCrc32(ReadOnlySpan<byte> data)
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
