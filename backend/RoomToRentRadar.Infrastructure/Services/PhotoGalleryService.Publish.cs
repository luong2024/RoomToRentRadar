namespace RoomToRentRadar.Services;

public sealed record ListingPhoto(string Extension, byte[] Bytes);

public sealed partial class PhotoGalleryService
{
    public static async Task<ListingPhoto?> PrepareListingPhotoAsync(Stream stream, CancellationToken cancellationToken)
    {
        var bytes = await ReadLimitedAsync(stream, cancellationToken);
        var image = bytes is null ? null : ImageInspector.Inspect(bytes);
        return image is { Extension: "jpg" or "png", Width: >= PhotoGalleryLimits.MinImageSide, Height: >= PhotoGalleryLimits.MinImageSide }
            ? new ListingPhoto(image.Extension, image.CleanBytes)
            : null;
    }
}
