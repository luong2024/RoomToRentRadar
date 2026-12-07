using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadar.Infrastructure.Adapters.Media;

/// <summary>
/// Zero-NuGet metadata stripper (BR-MED-04 / ADR-008). Detects JPEG/PNG from magic bytes, parses the
/// whole structure with <see cref="ImageStructureValidator"/>, copies only the rendering-critical
/// segments and re-validates the result. Reused by <see cref="SkiaImageProcessorAdapter"/> for the
/// lossless byte-level <c>original</c> when no EXIF rotation is present. Fail-closed: malformed,
/// truncated or unsupported input throws <see cref="UnsupportedMediaTypeException"/>; the original
/// bytes are never returned as a successful strip.
/// </summary>
public sealed class ByteLevelImageProcessorAdapter
{
    private static ReadOnlySpan<byte> JpegMagic => [0xFF, 0xD8, 0xFF];
    private static ReadOnlySpan<byte> PngMagic => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public async Task<ReadOnlyMemory<byte>> ProcessAndStripExifAsync(Stream input, string extension, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        // Buffer exactly once: the input may be non-seekable and is left open for the caller.
        using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, ct).ConfigureAwait(false);
        var original = buffer.ToArray();

        // The caller's extension is a hint at best; only magic bytes decide the format (BR-MED-02).
        if (!TryDetectFormat(original, out var format))
        {
            throw new UnsupportedMediaTypeException("The uploaded file is not a JPEG or PNG image.");
        }

        if (!TryParse(format, original, out var structure) || structure is null)
        {
            throw new UnsupportedMediaTypeException("The uploaded image is malformed or truncated.");
        }

        var cleaned = Strip(original, structure);

        if (!IsValidOutput(cleaned, format, structure))
        {
            throw new UnsupportedMediaTypeException("The processed image failed validation.");
        }

        return cleaned;
    }

    private static bool TryDetectFormat(ReadOnlySpan<byte> data, out ImageFormat format)
    {
        if (data.StartsWith(JpegMagic))
        {
            format = ImageFormat.Jpeg;
            return true;
        }

        if (data.StartsWith(PngMagic))
        {
            format = ImageFormat.Png;
            return true;
        }

        format = default;
        return false;
    }

    private static bool TryParse(ImageFormat format, ReadOnlySpan<byte> data, out ImageStructure? structure)
    {
        if (format == ImageFormat.Jpeg)
        {
            return ImageStructureValidator.TryParseJpeg(data, out structure);
        }

        return ImageStructureValidator.TryParsePng(data, out structure);
    }

    private static byte[] Strip(byte[] original, ImageStructure structure)
    {
        // Segments cover [0, EndOffset) in order; ignoring Keep == false drops metadata and any
        // trailing bytes after EOI/IEND in one pass.
        using var output = new MemoryStream(structure.EndOffset);
        foreach (var segment in structure.Segments)
        {
            if (segment.Keep)
            {
                output.Write(original, segment.Offset, segment.Length);
            }
        }

        return output.ToArray();
    }

    private static bool IsValidOutput(byte[] output, ImageFormat format, ImageStructure input)
    {
        if (output.Length == 0 || output.Length > PhotoFileRules.MaxFileBytes)
        {
            return false;
        }

        if (!TryParse(format, output, out var reparsed) || reparsed is null)
        {
            return false;
        }

        return reparsed.Format == format
            && reparsed.Width == input.Width
            && reparsed.Height == input.Height
            && reparsed.EndOffset == output.Length
            && reparsed.Segments.All(segment => segment.Keep);
    }
}
