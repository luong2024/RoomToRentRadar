namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>
/// Local draft storage of SCR-LL-02 (UC-30 A1): one JSON file and a photo folder per user.
/// Primitives only, so the PageModel, the draft store and the unit tests share no picker type.
/// </summary>
public interface IListingDraftStore
{
    Task<ListingDraftModel?> LoadAsync(string userId, CancellationToken cancellationToken = default);

    Task SaveAsync(string userId, ListingDraftModel draft, CancellationToken cancellationToken = default);

    Task DeleteAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>Copies a picked file into the user's draft photo folder and returns the stored path.</summary>
    Task<string> ImportPhotoAsync(string userId, string sourceFilePath, CancellationToken cancellationToken = default);

    /// <summary>Removes one copied draft photo; paths outside the drafts folder are ignored.</summary>
    Task DeletePhotoFileAsync(string storedFilePath, CancellationToken cancellationToken = default);

    string GetPhotoDirectory(string userId);
}
