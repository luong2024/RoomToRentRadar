namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>
/// One picked listing photo, already copied into the private cache folder of the wizard (UC-30 step 1).
/// <see cref="ContentType"/> comes from the magic bytes, never the file extension (BR-MED-02);
/// <see cref="Width"/> and <see cref="Height"/> are 0 when the header could not be read, so
/// <see cref="PhotoClientInspector.Validate"/> rejects the file (ListingEditor_Err_PhotoPixels).
/// </summary>
public sealed record PickedPhotoFile(
    string LocalFilePath,
    string FileName,
    string ContentType,
    long SizeBytes,
    int Width,
    int Height);

/// <summary>
/// Takes listing photos from the device into a private cache copy (UC-30 step 1). Nothing here
/// decodes a bitmap: only the file header is read (BR-MED-02).
/// </summary>
public interface IListingPhotoPickerService
{
    /// <summary>
    /// Picks one or more JPEG/PNG photos. Returns an empty list when the user cancels; a file that
    /// cannot be copied or read is skipped instead of ending the wizard.
    /// </summary>
    Task<IReadOnlyList<PickedPhotoFile>> PickPhotosAsync(CancellationToken ct = default);
}
