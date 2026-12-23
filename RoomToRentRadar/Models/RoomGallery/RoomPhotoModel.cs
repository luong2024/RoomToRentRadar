using CommunityToolkit.Mvvm.ComponentModel;

namespace RoomToRentRadar.Models.RoomGallery;

/// <summary>
/// UI presentation model for a single room gallery photo (standard or 360° panorama).
/// Provides cached UriImageSource instances for progressive loading (AC3).
/// </summary>
public partial class RoomPhotoModel : ObservableObject
{
    public static readonly TimeSpan DefaultCacheValidity = TimeSpan.FromDays(7);

    public string Id { get; init; } = string.Empty;
    public string RoomId { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    /// <summary>
    /// Original URL returned by the backend API before local/emulator host rewriting (e.g. localhost -> 10.0.2.2).
    /// Use this when sending retained URLs back to backend endpoints.
    /// </summary>
    public string RawUrl { get; init; } = string.Empty;
    public string ThumbnailUrl { get; init; } = string.Empty;
    public bool Is360 { get; init; }
    public bool IsCover { get; init; }
    public int DisplayOrder { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string? Caption { get; init; }
    public DateTimeOffset UploadedAtUtc { get; init; }
    public string? ClientUploadId { get; init; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public bool HasCaption => !string.IsNullOrWhiteSpace(Caption);

    public string EffectiveThumbnailUrl =>
        !string.IsNullOrWhiteSpace(ThumbnailUrl) ? ThumbnailUrl : Url;

    public ImageSource? CachedImageSource => CreateCachedSource(Url);

    public ImageSource? CachedThumbnailSource => CreateCachedSource(EffectiveThumbnailUrl);

    private static ImageSource? CreateCachedSource(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        if (Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return new UriImageSource
            {
                Uri = uri,
                CachingEnabled = true,
                CacheValidity = DefaultCacheValidity
            };
        }

        return ImageSource.FromFile(rawUrl.Trim());
    }
}
