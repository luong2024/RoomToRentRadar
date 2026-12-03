using System.Runtime.InteropServices;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using SkiaSharp;

namespace RoomToRentRadar.Infrastructure.Adapters.Media;

/// <summary>
/// SkiaSharp rendition pipeline (T03.3 / NFR-03 / ADR-008): decodes the real pixels fail-closed,
/// normalizes EXIF Orientation into all three variants, keeps a metadata-free <c>original</c>
/// (lossless byte strip when already upright, clean re-encode otherwise) and produces white-flattened
/// JPEG <c>medium</c> (≤ 1280 px long edge / 300,000 B) and <c>thumb</c> (≤ 400 px long edge /
/// 60,000 B) renditions with an adaptive quality/size budget (never upscaling). Every output is
/// structurally re-validated before it is returned. A <see cref="SemaphoreSlim"/> caps concurrent
/// decode/encode work so large uploads cannot exhaust the host's RAM.
/// </summary>
public sealed class SkiaImageProcessorAdapter : IImageProcessorPort, IDisposable
{
    private const int DefaultMaxConcurrency = 4;
    private const string JpegContentType = "image/jpeg";
    private const string PngContentType = "image/png";

    // Bounded quality ladders (D4b): after the first size step only the two lowest levels are retried.
    private static readonly int[] MediumQualityLadder = [82, 74, 66, 58, 50, 42, 35];
    private static readonly int[] ThumbQualityLadder = [80, 72, 64, 56, 48, 40, 35];
    private static readonly int[] RetryQualityLadder = [42, 35];
    private static readonly int[] OriginalJpegQualityLadder = [92, 86, 80, 74];

    private static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    private static readonly ByteLevelImageProcessorAdapter Stripper = new();

    private readonly SemaphoreSlim _gate;
    private bool _disposed;

    public SkiaImageProcessorAdapter(MediaSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var maxConcurrency = settings.MaxConcurrentImageProcessing <= 0
            ? DefaultMaxConcurrency
            : settings.MaxConcurrentImageProcessing;
        _gate = new SemaphoreSlim(maxConcurrency, maxConcurrency);
    }

    public async Task<ProcessedPhotoSet> ProcessAsync(ReadOnlyMemory<byte> input, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ProcessCoreAsync(input, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    private void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        if (disposing)
        {
            _gate.Dispose();
        }

        _disposed = true;
    }

    private static async Task<ProcessedPhotoSet> ProcessCoreAsync(ReadOnlyMemory<byte> input, CancellationToken ct)
    {
        // BR-MED-02: magic bytes decide the format, never a client-supplied extension.
        var extension = PhotoFileRules.DetectExtension(input.Span);
        if (extension is null)
        {
            throw new UnsupportedMediaTypeException("The uploaded file is not a JPEG or PNG image.");
        }

        var format = extension == ".png" ? ImageFormat.Png : ImageFormat.Jpeg;

        // BR-MED-02: re-parse the whole container before handing anything to the native decoder.
        if (!TryParse(format, input.Span, out var structure) || structure is null)
        {
            throw new UnsupportedMediaTypeException("The uploaded image is malformed or truncated.");
        }

        if (!PhotoFileRules.IsWithinPixelLimits(structure.Width, structure.Height))
        {
            throw PixelLimitError(structure.Width, structure.Height);
        }

        // Fail-closed decode (IMG-08): a valid container can still carry broken pixel data.
        using var encodedData = CreateData(input);
        using var codec = SKCodec.Create(encodedData);
        if (codec is null ||
            codec.Info.Width != structure.Width ||
            codec.Info.Height != structure.Height ||
            !PhotoFileRules.IsWithinPixelLimits(codec.Info.Width, codec.Info.Height))
        {
            throw new UnsupportedMediaTypeException("The uploaded image is malformed or truncated.");
        }

        var origin = codec.EncodedOrigin;

        SKBitmap? rawBitmap = null;
        SKBitmap? upright = null;
        try
        {
            rawBitmap = new SKBitmap(codec.Info);
            if (codec.GetPixels(rawBitmap.Info, rawBitmap.GetPixels()) != SKCodecResult.Success)
            {
                throw new UnsupportedMediaTypeException("The uploaded image data could not be decoded.");
            }

            if (origin == SKEncodedOrigin.TopLeft)
            {
                upright = rawBitmap;
                rawBitmap = null;
            }
            else
            {
                // IMG-05: bake the EXIF rotation into the pixels, then free the unrotated source.
                upright = CreateUprightBitmap(rawBitmap, origin);
                rawBitmap.Dispose();
                rawBitmap = null;
            }

            var original = origin == SKEncodedOrigin.TopLeft
                ? await CreateLosslessOriginalAsync(input, format, structure, ct).ConfigureAwait(false)
                : ReEncodeOriginal(upright, format);

            var medium = EncodeJpegRendition(
                upright, PhotoFileRules.MediumMaxLongEdgePx, PhotoFileRules.MaxMediumBytes, MediumQualityLadder, ct);
            var thumb = EncodeJpegRendition(
                upright, PhotoFileRules.ThumbMaxLongEdgePx, PhotoFileRules.MaxThumbBytes, ThumbQualityLadder, ct);

            var processed = new ProcessedPhotoSet(original, medium, thumb);
            ValidateProcessedSet(processed, format);
            return processed;
        }
        finally
        {
            rawBitmap?.Dispose();
            upright?.Dispose();
        }
    }

    private static async Task<ProcessedPhotoVariant> CreateLosslessOriginalAsync(
        ReadOnlyMemory<byte> input,
        ImageFormat format,
        ImageStructure structure,
        CancellationToken ct)
    {
        var extension = format == ImageFormat.Png ? ".png" : ".jpg";
        var contentType = format == ImageFormat.Png ? PngContentType : JpegContentType;

        // Already upright: the zero-NuGet byte-level strip keeps the pixels, alpha, ICC and 360° detail.
        using var view = CreateReadOnlyView(input);
        var stripped = await Stripper.ProcessAndStripExifAsync(view, extension, ct).ConfigureAwait(false);
        return new ProcessedPhotoVariant(stripped, contentType, extension, structure.Width, structure.Height);
    }

    private static ProcessedPhotoVariant ReEncodeOriginal(SKBitmap upright, ImageFormat format)
    {
        // Rotated original: re-encode the upright pixels so the stored file has no metadata and no
        // misleading orientation left anywhere (BR-MED-04).
        if (format == ImageFormat.Png)
        {
            var pngBytes = EncodeBitmap(upright, SKEncodedImageFormat.Png, 100);
            if (pngBytes.Length > PhotoFileRules.MaxFileBytes)
            {
                throw new FileTooLargeException();
            }

            return new ProcessedPhotoVariant(pngBytes, PngContentType, ".png", upright.Width, upright.Height);
        }

        var jpegBytes = TryEncodeJpegWithinBudget(upright, OriginalJpegQualityLadder, PhotoFileRules.MaxFileBytes)
            ?? throw new FileTooLargeException();
        return new ProcessedPhotoVariant(jpegBytes, JpegContentType, ".jpg", upright.Width, upright.Height);
    }

    private static ProcessedPhotoVariant EncodeJpegRendition(
        SKBitmap source,
        int targetMaxLongEdge,
        int maxBytes,
        ReadOnlySpan<int> qualityLadder,
        CancellationToken ct)
    {
        var (width, height) = PhotoFileRules.CalculateScaledDimensions(source.Width, source.Height, targetMaxLongEdge);
        var currentLongEdge = Math.Max(width, height);

        for (var attempt = 0; attempt < 4; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            if (attempt > 0)
            {
                // IMG-04: even the lowest quality stays over budget — shrink 15 % and retry.
                currentLongEdge = Math.Max(1, (int)Math.Round(currentLongEdge * 0.85));
                (width, height) = PhotoFileRules.CalculateScaledDimensions(source.Width, source.Height, currentLongEdge);
            }

            using var rendition = DrawFlattened(source, width, height);
            var encoded = TryEncodeJpegWithinBudget(
                rendition, attempt == 0 ? qualityLadder : RetryQualityLadder, maxBytes);
            if (encoded is not null)
            {
                return new ProcessedPhotoVariant(encoded, JpegContentType, ".jpg", width, height);
            }
        }

        throw new DomainValidationException(
            $"Photo rendition exceeded the {maxBytes} byte budget.",
            ProblemCodes.ValidationFailed);
    }

    /// <summary>Draws the source onto a white RGBA canvas so PNG alpha flattens to #FFFFFF.</summary>
    private static SKBitmap DrawFlattened(SKBitmap source, int width, int height)
    {
        var target = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        try
        {
            using var image = SKImage.FromBitmap(source);
            using var canvas = new SKCanvas(target);
            canvas.Clear(SKColors.White);
            canvas.DrawImage(image, new SKRect(0, 0, width, height), Sampling, null);
            canvas.Flush();
            return target;
        }
        catch
        {
            target.Dispose();
            throw;
        }
    }

    private static SKBitmap CreateUprightBitmap(SKBitmap raw, SKEncodedOrigin origin)
    {
        var swapsAxes = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var width = swapsAxes ? raw.Height : raw.Width;
        var height = swapsAxes ? raw.Width : raw.Height;

        var upright = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        try
        {
            using var canvas = new SKCanvas(upright);
            canvas.SetMatrix(CreateOriginMatrix(origin, raw.Width, raw.Height));
            canvas.DrawBitmap(raw, 0f, 0f, null);
            canvas.Flush();
            return upright;
        }
        catch
        {
            upright.Dispose();
            throw;
        }
    }

    /// <summary>EXIF orientation 2..8 as the affine map that turns the decoded pixels upright.</summary>
    private static SKMatrix CreateOriginMatrix(SKEncodedOrigin origin, int width, int height) => origin switch
    {
        SKEncodedOrigin.TopRight => CreateMatrix(-1, 0, width, 0, 1, 0),             // 2: mirror horizontal
        SKEncodedOrigin.BottomRight => CreateMatrix(-1, 0, width, 0, -1, height),    // 3: rotate 180°
        SKEncodedOrigin.BottomLeft => CreateMatrix(1, 0, 0, 0, -1, height),          // 4: mirror vertical
        SKEncodedOrigin.LeftTop => CreateMatrix(0, 1, 0, 1, 0, 0),                   // 5: transpose
        SKEncodedOrigin.RightTop => CreateMatrix(0, -1, height, 1, 0, 0),            // 6: rotate 90° CW
        SKEncodedOrigin.RightBottom => CreateMatrix(0, -1, height, -1, 0, width),    // 7: transverse
        SKEncodedOrigin.LeftBottom => CreateMatrix(0, 1, 0, -1, 0, width),           // 8: rotate 270° CW
        _ => SKMatrix.Identity,
    };

    private static SKMatrix CreateMatrix(float scaleX, float skewX, float transX, float skewY, float scaleY, float transY) =>
        new()
        {
            ScaleX = scaleX,
            SkewX = skewX,
            TransX = transX,
            SkewY = skewY,
            ScaleY = scaleY,
            TransY = transY,
            Persp2 = 1,
        };

    private static byte[] EncodeBitmap(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
    {
        using var data = bitmap.Encode(format, quality);
        if (data is null)
        {
            throw new UnsupportedMediaTypeException("The processed image failed validation.");
        }

        return data.ToArray();
    }

    private static byte[]? TryEncodeJpegWithinBudget(SKBitmap bitmap, ReadOnlySpan<int> qualityLadder, long maxBytes)
    {
        foreach (var quality in qualityLadder)
        {
            var bytes = EncodeBitmap(bitmap, SKEncodedImageFormat.Jpeg, quality);
            if (bytes.Length <= maxBytes)
            {
                return bytes;
            }
        }

        return null;
    }

    private static void ValidateProcessedSet(ProcessedPhotoSet processed, ImageFormat inputFormat)
    {
        var extension = inputFormat == ImageFormat.Png ? ".png" : ".jpg";
        var contentType = inputFormat == ImageFormat.Png ? PngContentType : JpegContentType;

        ValidateVariant(processed.Original, extension, contentType, PhotoFileRules.MaxFileBytes, int.MaxValue);
        ValidateVariant(processed.Medium, ".jpg", JpegContentType, PhotoFileRules.MaxMediumBytes, PhotoFileRules.MediumMaxLongEdgePx);
        ValidateVariant(processed.Thumb, ".jpg", JpegContentType, PhotoFileRules.MaxThumbBytes, PhotoFileRules.ThumbMaxLongEdgePx);
    }

    private static void ValidateVariant(
        ProcessedPhotoVariant variant,
        string expectedExtension,
        string expectedContentType,
        long maxBytes,
        int maxLongEdgePx)
    {
        if (variant.Bytes.IsEmpty ||
            variant.Bytes.Length > maxBytes ||
            variant.Width <= 0 ||
            variant.Height <= 0 ||
            Math.Max(variant.Width, variant.Height) > maxLongEdgePx ||
            !string.Equals(variant.Extension, expectedExtension, StringComparison.Ordinal) ||
            !string.Equals(variant.ContentType, expectedContentType, StringComparison.Ordinal))
        {
            throw new UnsupportedMediaTypeException("The processed image failed validation.");
        }

        var format = string.Equals(variant.Extension, ".png", StringComparison.Ordinal)
            ? ImageFormat.Png
            : ImageFormat.Jpeg;

        // Fail-closed re-parse: complete structure, no metadata segment left, header matches the variant.
        if (!TryParse(format, variant.Bytes.Span, out var structure) ||
            structure is null ||
            structure.Format != format ||
            structure.EndOffset != variant.Bytes.Length ||
            structure.Width != variant.Width ||
            structure.Height != variant.Height ||
            structure.Segments.Any(segment => !segment.Keep))
        {
            throw new UnsupportedMediaTypeException("The processed image failed validation.");
        }
    }

    private static SKData CreateData(ReadOnlyMemory<byte> input)
    {
        if (MemoryMarshal.TryGetArray(input, out var segment) && segment.Array is not null)
        {
            return SKData.CreateCopy(segment.Array.AsSpan(segment.Offset, segment.Count));
        }

        return SKData.CreateCopy(input.ToArray());
    }

    private static Stream CreateReadOnlyView(ReadOnlyMemory<byte> input)
    {
        if (MemoryMarshal.TryGetArray(input, out var segment) && segment.Array is not null)
        {
            return new MemoryStream(segment.Array, segment.Offset, segment.Count, writable: false);
        }

        return new MemoryStream(input.ToArray(), writable: false);
    }

    private static bool TryParse(ImageFormat format, ReadOnlySpan<byte> data, out ImageStructure? structure) =>
        format == ImageFormat.Png
            ? ImageStructureValidator.TryParsePng(data, out structure)
            : ImageStructureValidator.TryParseJpeg(data, out structure);

    private static DomainValidationException PixelLimitError(int width, int height) =>
        new(
            $"Photo dimensions {width}x{height} exceed the {PhotoFileRules.MaxDimensionPx} px / {PhotoFileRules.MaxTotalPixels:N0} px limit.",
            ProblemCodes.ValidationFailed);
}
