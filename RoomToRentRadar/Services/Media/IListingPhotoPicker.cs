namespace RoomToRentRadar.Services.Media;

public sealed record PickedListingPhoto(string FileName, string ContentType, string Path);

public sealed record ListingPhotoPickResult(
    IReadOnlyList<PickedListingPhoto> Photos,
    string Error);

public interface IListingPhotoPicker
{
    /// <summary>
    /// Opens the device file picker, validates the chosen images and stores them
    /// in the cache directory. <paramref name="existingPhotoCount"/> is the number
    /// of photos already attached to the listing.
    /// </summary>
    Task<ListingPhotoPickResult> PickAsync(
        int existingPhotoCount,
        CancellationToken cancellationToken = default);
}
