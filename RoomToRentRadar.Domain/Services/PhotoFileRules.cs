namespace RoomToRentRadar.Domain.Services;

/// <summary>
/// Media rules of BR-MED-01..04: accepted formats and size (magic bytes, never file extension),
/// per-listing photo counts and the 24 h lifetime of unattached uploads.
/// </summary>
public static class PhotoFileRules
{
    /// <summary>BR-MED-02: ≤ 10 MB per file.</summary>
    public const long MaxFileBytes = 10L * 1024 * 1024;

    /// <summary>BR-MED-03: unattached uploads expire after 24 h.</summary>
    public static readonly TimeSpan UnattachedPhotoLifetime = TimeSpan.FromHours(24);

    /// <summary>BR-MED-02: maximum width or height of an accepted image in pixels.</summary>
    public const int MaxDimensionPx = 16_384;

    /// <summary>BR-MED-02: maximum total pixels (width × height) of an accepted image.</summary>
    public const long MaxTotalPixels = 80_000_000L;

    /// <summary>NFR-03 / T03.3: long-edge ceiling of the stored medium rendition in pixels.</summary>
    public const int MediumMaxLongEdgePx = 1280;

    /// <summary>NFR-03 / T03.3: long-edge ceiling of the stored thumbnail rendition in pixels.</summary>
    public const int ThumbMaxLongEdgePx = 400;

    /// <summary>NFR-03 / T03.3: byte budget of the stored medium rendition.</summary>
    public const int MaxMediumBytes = 300_000;

    /// <summary>NFR-03 / T03.3: byte budget of the stored thumbnail rendition.</summary>
    public const int MaxThumbBytes = 60_000;

    /// <summary>
    /// BR-MED-03 / ADR-008: orphan media files younger than this grace period are left alone by
    /// the disk ↔ DB reconciliation job so an in-flight upload is never deleted.
    /// </summary>
    public static readonly TimeSpan MediaReconciliationGracePeriod = TimeSpan.FromHours(1);

    /// <summary>BR-MED-01: 3–20 standard photos per listing.</summary>
    public const int MinStandardPhotos = 3;
    public const int MaxStandardPhotos = 20;

    /// <summary>BR-MED-01: 0–3 panoramas per listing.</summary>
    public const int MaxPanoramaPhotos = 3;

    private static ReadOnlySpan<byte> JpegMagic => [0xFF, 0xD8, 0xFF];

    private static ReadOnlySpan<byte> PngMagic => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// Detects the real image format from magic bytes (BR-MED-02): JPEG <c>FF D8 FF</c> → ".jpg",
    /// PNG <c>89 50 4E 47 0D 0A 1A 0A</c> → ".png"; anything else → null.
    /// </summary>
    public static string? DetectExtension(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith(JpegMagic))
        {
            return ".jpg";
        }

        if (header.StartsWith(PngMagic))
        {
            return ".png";
        }

        return null;
    }

    /// <summary>
    /// BR-MED-02: pixel caps. Both sides must be 1..16,384 and the total must be ≤ 80,000,000.
    /// Uses <see cref="long"/> multiplication so large dimensions cannot overflow.
    /// </summary>
    public static bool IsWithinPixelLimits(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        if (width > MaxDimensionPx || height > MaxDimensionPx)
        {
            return false;
        }

        return (long)width * height <= MaxTotalPixels;
    }

    /// <summary>BR-MED-02: a panorama must have a 2:1 aspect ratio with ±2% tolerance.</summary>
    public static bool IsPanoramaRatio(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        return Math.Abs(width - 2.0 * height) <= 0.04 * height;
    }

    /// <summary>
    /// NFR-03 / T03.3: proportional downscale that never upscales. The long edge lands exactly on
    /// <paramref name="maxLongEdgePx"/> when a scale is needed and the short edge keeps the aspect
    /// ratio (rounded away from zero, at least 1 px). An already-small image is returned unchanged.
    /// </summary>
    public static (int Width, int Height) CalculateScaledDimensions(
        int sourceWidth,
        int sourceHeight,
        int maxLongEdgePx)
    {
        if (sourceWidth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceWidth));
        }

        if (sourceHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceHeight));
        }

        if (maxLongEdgePx <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLongEdgePx));
        }

        var longEdge = Math.Max(sourceWidth, sourceHeight);
        if (longEdge <= maxLongEdgePx)
        {
            return (sourceWidth, sourceHeight); // no upscale
        }

        var scale = (double)maxLongEdgePx / longEdge;
        if (sourceWidth >= sourceHeight)
        {
            return (maxLongEdgePx, Math.Max(1, (int)Math.Round(sourceHeight * scale, MidpointRounding.AwayFromZero)));
        }

        return (Math.Max(1, (int)Math.Round(sourceWidth * scale, MidpointRounding.AwayFromZero)), maxLongEdgePx);
    }
}
