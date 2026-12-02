namespace RoomToRentRadar.Services.RoomGallery;

/// <summary>
/// Validates 360° panorama image URLs and builds self-contained viewer HTML markup.
/// </summary>
public interface IPanoramaViewerHtmlBuilder
{
    bool IsValidImageUrl(string? imageUrl);

    string Build(string imageUrl, string? caption = null);
}
