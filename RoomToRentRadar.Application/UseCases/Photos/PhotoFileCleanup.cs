using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Application
{
    /// <summary>
    /// One physical-file delete that failed during best-effort cleanup (BR-MED-03). Both fields are
    /// non-sensitive: <see cref="StorageKey"/> is relative and <see cref="ExceptionType"/> is a class name.
    /// </summary>
    public sealed record PhotoFileDeleteFailure(string StorageKey, string ExceptionType);
}

namespace RoomToRentRadar.Application.UseCases.Photos
{
    /// <summary>
    /// Best-effort removal of the physical files behind a deleted <see cref="RoomPhoto"/> row
    /// (BR-MED-03). The database is the source of truth: a storage failure must not turn a committed
    /// delete into an error, so failures are returned to the caller to log instead of being thrown.
    /// </summary>
    internal static class PhotoFileCleanup
    {
        public static async Task<IReadOnlyList<PhotoFileDeleteFailure>> DeleteAsync(
            IPhotoStoragePort storage,
            RoomPhoto photo)
        {
            ArgumentNullException.ThrowIfNull(storage);
            ArgumentNullException.ThrowIfNull(photo);

            var failures = new List<PhotoFileDeleteFailure>();
            foreach (var storageKey in DistinctKeys(photo))
            {
                try
                {
                    await storage.DeleteAsync(storageKey, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    failures.Add(new PhotoFileDeleteFailure(storageKey, ex.GetType().Name));
                }
            }

            return failures;
        }

        public static async Task<IReadOnlyList<PhotoFileDeleteFailure>> DeleteManyAsync(
            IPhotoStoragePort storage,
            IEnumerable<RoomPhoto> photos)
        {
            ArgumentNullException.ThrowIfNull(storage);
            ArgumentNullException.ThrowIfNull(photos);

            var failures = new List<PhotoFileDeleteFailure>();
            foreach (var photo in photos)
            {
                failures.AddRange(await DeleteAsync(storage, photo).ConfigureAwait(false));
            }

            return failures;
        }

        private static IEnumerable<string> DistinctKeys(RoomPhoto photo) =>
            new[] { photo.OriginalPath, photo.MediumPath, photo.ThumbPath }
                .Distinct(StringComparer.Ordinal);
    }
}
