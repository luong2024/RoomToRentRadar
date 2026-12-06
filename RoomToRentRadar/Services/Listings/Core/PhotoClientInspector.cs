using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadar.Services.Listings.Core;

public sealed record PhotoValidationResult(bool IsValid, string? ErrorKey)
{
    public static PhotoValidationResult Valid { get; } = new(true, null);

    public static PhotoValidationResult Invalid(string errorKey) => new(false, errorKey);
}

/// <summary>
/// Client-side copy of the media rules (BR-MED-02): the format comes from magic bytes, never the file
/// extension, and the size/pixel/panorama limits are the Domain constants. No image is decoded here.
/// </summary>
public static class PhotoClientInspector
{
    public const string JpegContentType = "image/jpeg";
    public const string PngContentType = "image/png";

    /// <summary>JPEG <c>FF D8 FF</c> → <c>image/jpeg</c>, PNG signature → <c>image/png</c>, otherwise null.</summary>
    public static string? DetectContentType(ReadOnlySpan<byte> header) =>
        PhotoFileRules.DetectExtension(header) switch
        {
            ".jpg" => JpegContentType,
            ".png" => PngContentType,
            _ => null
        };

    public static PhotoValidationResult Validate(
        long sizeBytes,
        int width,
        int height,
        string? contentType,
        bool asPanorama)
    {
        if (sizeBytes <= 0)
        {
            return PhotoValidationResult.Invalid("ListingEditor_Err_PhotoEmpty");
        }

        if (sizeBytes > PhotoFileRules.MaxFileBytes)
        {
            return PhotoValidationResult.Invalid("ListingEditor_Err_PhotoTooLarge");
        }

        if (!IsAcceptedContentType(contentType))
        {
            return PhotoValidationResult.Invalid("ListingEditor_Err_PhotoType");
        }

        if (!PhotoFileRules.IsWithinPixelLimits(width, height))
        {
            return PhotoValidationResult.Invalid("ListingEditor_Err_PhotoPixels");
        }

        if (asPanorama && !PhotoFileRules.IsPanoramaRatio(width, height))
        {
            return PhotoValidationResult.Invalid("ListingEditor_Err_PanoramaRatio");
        }

        return PhotoValidationResult.Valid;
    }

    private static bool IsAcceptedContentType(string? contentType) =>
        string.Equals(contentType, JpegContentType, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(contentType, PngContentType, StringComparison.OrdinalIgnoreCase);
}
