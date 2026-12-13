using System.Buffers.Binary;
using System.IO.Compression;
using SkiaSharp;

namespace RoomToRentRadar.Adapters.Outbound.Storage;

internal static class KycImageValidator
{
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] CrcTable = InitializeCrcTable();

    private static uint[] InitializeCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                if ((c & 1) != 0)
                {
                    c = 0xEDB88320U ^ (c >> 1);
                }
                else
                {
                    c >>= 1;
                }
            }
            table[n] = c;
        }
        return table;
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFU;
        foreach (var b in type)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc ^ 0xFFFFFFFFU;
    }

    internal static void ValidateImageContent(ReadOnlySpan<byte> content, string contentType)
    {
        const int maxDimension = 10_000;
        const long maxPixels = 25_000_000; // 25 Megapixels limit (e.g. 5000 x 5000)

        if (content.Length < 16)
        {
            throw new InvalidOperationException("KYC document content is not a valid JPEG or PNG image: file is too small to be a valid image.");
        }

        var isPng = string.Equals(contentType, "image/png", StringComparison.OrdinalIgnoreCase);
        var isJpeg = string.Equals(contentType, "image/jpeg", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(contentType, "image/jpg", StringComparison.OrdinalIgnoreCase);

        if (!isPng && !isJpeg)
        {
            throw new InvalidOperationException($"Invalid KYC document content type '{contentType}'. Only image/jpeg and image/png are permitted.");
        }

        if (isPng)
        {
            ValidatePngStructureAndChunks(content);
        }
        else
        {
            ValidateJpegStructure(content);
        }

        using var ms = new MemoryStream(content.ToArray(), writable: false);
        using var codec = SKCodec.Create(ms);
        if (codec is null)
        {
            throw new InvalidOperationException("KYC document content is not a valid JPEG or PNG image.");
        }

        var format = codec.EncodedFormat;
        if (format == SKEncodedImageFormat.Png)
        {
            if (!isPng)
            {
                throw new InvalidOperationException("KYC document content does not match its declared image type.");
            }

            ValidatePngDecompressionBounds(content, codec.Info.Width, codec.Info.Height, maxDimension, maxPixels);
        }
        else if (format == SKEncodedImageFormat.Jpeg)
        {
            if (!isJpeg)
            {
                throw new InvalidOperationException("KYC document content does not match its declared image type.");
            }
        }
        else
        {
            throw new InvalidOperationException($"Unsupported image format '{format}'. Only JPEG and PNG are allowed.");
        }

        var width = codec.Info.Width;
        var height = codec.Info.Height;

        if (width <= 0 || height <= 0 || width > maxDimension || height > maxDimension)
        {
            throw new InvalidOperationException("KYC document image dimensions are invalid or exceed the allowed limit of 10,000 pixels.");
        }

        var totalPixels = (long)width * height;
        if (totalPixels > maxPixels)
        {
            throw new InvalidOperationException($"KYC document image resolution ({width}x{height} = {totalPixels} pixels) exceeds the maximum allowed limit of {maxPixels} pixels.");
        }

        // Fully decode bitmap using Skia (validates all scanlines, entropy scan data, and bitstream completeness)
        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null || bitmap.Width != width || bitmap.Height != height)
        {
            throw new InvalidOperationException("KYC document image could not be fully decoded or contains corrupt/truncated image scan data.");
        }
    }

    private static void ValidatePngStructureAndChunks(ReadOnlySpan<byte> content)
    {
        if (content.Length < 8 || !content[..8].SequenceEqual(PngSignature))
        {
            throw new InvalidOperationException("KYC document PNG image header is invalid.");
        }

        var offset = 8;
        var hasIhdr = false;
        var hasIdat = false;
        var hasIend = false;

        while (offset + 8 <= content.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(content.Slice(offset, 4));
            offset += 4;
            var typeSpan = content.Slice(offset, 4);
            var typeCode = BinaryPrimitives.ReadUInt32BigEndian(typeSpan);
            var typeName = System.Text.Encoding.ASCII.GetString(typeSpan);
            offset += 4;

            if (length < 0 || offset + length + 4 > content.Length)
            {
                throw new InvalidOperationException($"KYC document PNG chunk '{typeName}' is truncated.");
            }

            var chunkData = content.Slice(offset, length);
            var actualCrc = BinaryPrimitives.ReadUInt32BigEndian(content.Slice(offset + length, 4));
            var expectedCrc = ComputeCrc32(typeSpan, chunkData);

            if (actualCrc != expectedCrc)
            {
                throw new InvalidOperationException($"KYC document PNG chunk '{typeName}' CRC checksum verification failed.");
            }

            if (typeCode == 0x49484452) // IHDR
            {
                hasIhdr = true;
            }
            else if (typeCode == 0x49444154) // IDAT
            {
                hasIdat = true;
            }
            else if (typeCode == 0x49454E44) // IEND
            {
                hasIend = true;
                break;
            }

            offset += length + 4;
        }

        if (!hasIhdr)
        {
            throw new InvalidOperationException("KYC document PNG image is missing header chunk (IHDR).");
        }

        if (!hasIdat)
        {
            throw new InvalidOperationException("KYC document PNG image is missing image data (IDAT).");
        }

        if (!hasIend)
        {
            throw new InvalidOperationException("KYC document PNG image is missing end chunk (IEND).");
        }
    }

    private static void ValidateJpegStructure(ReadOnlySpan<byte> content)
    {
        if (content.Length < 4 || content[0] != 0xFF || content[1] != 0xD8)
        {
            throw new InvalidOperationException("KYC document JPEG image header is invalid.");
        }

        var offset = 2;
        var hasSof = false;
        var hasSos = false;
        var hasEoi = false;

        while (offset + 1 < content.Length)
        {
            if (content[offset] != 0xFF)
            {
                break;
            }

            while (offset < content.Length && content[offset] == 0xFF)
            {
                offset++;
            }

            if (offset >= content.Length)
            {
                break;
            }

            var marker = content[offset++];
            if (marker == 0xD9) // EOI
            {
                hasEoi = true;
                break;
            }

            if (marker is >= 0xD0 and <= 0xD7) // RST markers
            {
                continue;
            }

            if (marker == 0xDA) // SOS
            {
                hasSos = true;
                if (offset + 2 > content.Length)
                {
                    break;
                }

                var sosLength = BinaryPrimitives.ReadUInt16BigEndian(content.Slice(offset, 2));
                offset += sosLength;

                // Scan entropy data until next marker
                var eoiFound = false;
                while (offset < content.Length)
                {
                    if (content[offset++] == 0xFF)
                    {
                        while (offset < content.Length && content[offset] == 0xFF)
                        {
                            offset++;
                        }

                        if (offset >= content.Length)
                        {
                            throw new InvalidOperationException("KYC document JPEG image is truncated: missing End Of Image (EOI) marker.");
                        }

                        var scanMarker = content[offset++];
                        if (scanMarker == 0x00 || scanMarker is >= 0xD0 and <= 0xD7)
                        {
                            continue;
                        }

                        if (scanMarker == 0xD9)
                        {
                            eoiFound = true;
                            hasEoi = true;
                            break;
                        }

                        offset -= 2;
                        break;
                    }
                }

                if (eoiFound)
                {
                    break;
                }
            }
            else
            {
                if (offset + 2 > content.Length)
                {
                    break;
                }

                var length = BinaryPrimitives.ReadUInt16BigEndian(content.Slice(offset, 2));
                if (length < 2 || offset + length > content.Length)
                {
                    break;
                }

                if (marker is 0xC0 or 0xC1 or 0xC2)
                {
                    hasSof = true;
                }

                offset += length;
            }
        }

        if (!hasSof)
        {
            throw new InvalidOperationException("KYC document JPEG image is missing frame header (SOF).");
        }

        if (!hasSos)
        {
            throw new InvalidOperationException("KYC document JPEG image is missing scan header (SOS).");
        }

        if (!hasEoi)
        {
            throw new InvalidOperationException("KYC document JPEG image is truncated: missing End Of Image (EOI) marker.");
        }
    }

    private static void ValidatePngDecompressionBounds(
        ReadOnlySpan<byte> content,
        int width,
        int height,
        int maxDimension,
        long maxPixels)
    {
        if (width <= 0 || height <= 0 || width > maxDimension || height > maxDimension)
        {
            throw new InvalidOperationException("KYC document image dimensions are invalid or exceed the allowed limit.");
        }

        var totalPixels = (long)width * height;
        if (totalPixels > maxPixels)
        {
            throw new InvalidOperationException("KYC document image resolution exceeds allowed limit.");
        }

        if (content.Length < 33 || !content[..8].SequenceEqual(PngSignature))
        {
            throw new InvalidOperationException("KYC document PNG image header is invalid.");
        }

        var bitDepth = content[24];
        var colorType = content[25];

        var channels = colorType switch
        {
            0 => 1, // Grayscale
            2 => 3, // Truecolor / RGB
            3 => 1, // Indexed-color
            4 => 2, // Grayscale with alpha
            6 => 4, // Truecolor with alpha / RGBA
            _ => throw new InvalidOperationException($"Unsupported PNG color type '{colorType}'.")
        };

        if (bitDepth is not (1 or 2 or 4 or 8 or 16))
        {
            throw new InvalidOperationException($"Unsupported PNG bit depth '{bitDepth}'.");
        }

        var bitsPerPixel = channels * bitDepth;
        var expectedDecompressedBytes = content[28] switch
        {
            0 => PngScanlineBytes(width, height, bitsPerPixel),
            1 => Adam7ScanlineBytes(width, height, bitsPerPixel),
            _ => throw new InvalidOperationException("KYC document PNG interlace method is invalid.")
        };

        const long maxDecompressedBytesLimit = 100 * 1024 * 1024; // 100 MB max uncompressed limit
        if (expectedDecompressedBytes <= 0 || expectedDecompressedBytes > maxDecompressedBytesLimit)
        {
            throw new InvalidOperationException(
                $"KYC document PNG image decompression limit exceeded: calculated payload of {expectedDecompressedBytes} bytes exceeds the maximum allowed limit of {maxDecompressedBytesLimit} bytes.");
        }

        // Scan all IDAT chunks and decompress with a bounded, streaming reader
        using var idatStream = new MemoryStream();
        var offset = 8;
        while (offset + 8 <= content.Length)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(content.Slice(offset, 4));
            offset += 4;
            var typeSpan = content.Slice(offset, 4);
            var typeCode = BinaryPrimitives.ReadUInt32BigEndian(typeSpan);
            offset += 4;

            if (offset + length + 4 > content.Length)
            {
                break;
            }

            if (typeCode == 0x49444154) // IDAT
            {
                idatStream.Write(content.Slice(offset, (int)length));
            }

            offset += (int)length + 4; // skip data + 4 bytes CRC
        }

        if (idatStream.Length == 0)
        {
            throw new InvalidOperationException("KYC document PNG image is missing image data (IDAT).");
        }

        idatStream.Position = 0;
        try
        {
            using var zlib = new ZLibStream(idatStream, CompressionMode.Decompress);
            var buffer = new byte[8192];
            long totalDecompressed = 0;
            while (true)
            {
                var read = zlib.Read(buffer, 0, buffer.Length);
                if (read == 0)
                {
                    break;
                }

                totalDecompressed += read;
                if (totalDecompressed > expectedDecompressedBytes)
                {
                    throw new InvalidOperationException(
                        $"KYC document PNG decompression bomb detected: decompressed data ({totalDecompressed} bytes) exceeds expected image payload of {expectedDecompressedBytes} bytes.");
                }
            }

            if (totalDecompressed != expectedDecompressedBytes)
            {
                throw new InvalidOperationException(
                    $"KYC document PNG image is corrupt or truncated: decompressed size ({totalDecompressed} bytes) does not match expected size ({expectedDecompressedBytes} bytes).");
            }
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException($"KYC document PNG image data is corrupt or cannot be decompressed: {ex.Message}", ex);
        }
    }

    private static long Adam7ScanlineBytes(int width, int height, int bitsPerPixel)
    {
        ReadOnlySpan<(int X, int Y, int StepX, int StepY)> passes =
            [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4),
             (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];
        long total = 0;
        foreach (var (x, y, stepX, stepY) in passes)
        {
            if (width <= x || height <= y)
                continue;
            var passWidth = (width - x + stepX - 1) / stepX;
            var passHeight = (height - y + stepY - 1) / stepY;
            total += PngScanlineBytes(passWidth, passHeight, bitsPerPixel);
        }
        return total;
    }

    private static long PngScanlineBytes(int width, int height, int bitsPerPixel) =>
        height * (1 + ((long)width * bitsPerPixel + 7) / 8);

}
