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
        public static Task<IReadOnlyList<PhotoFileDeleteFailure>> DeleteAsync(
            IPhotoStoragePort storage,
            RoomPhoto photo)
        {
            ArgumentNullException.ThrowIfNull(storage);
            ArgumentNullException.ThrowIfNull(photo);

            return DeleteKeysAsync(storage, new[] { photo.OriginalPath, photo.MediumPath, photo.ThumbPath });
        }

        /// <summary>
        /// Rollback for a partial upload (T03.3): deletes every key already written before the failure,
        /// with <see cref="CancellationToken.None"/> so a cancelled request still leaves no orphan file.
        /// Blank keys are skipped, duplicates collapse and failures are collected, never thrown.
        /// </summary>
        public static async Task<IReadOnlyList<PhotoFileDeleteFailure>> DeleteKeysAsync(
            IPhotoStoragePort storage,
            IEnumerable<string> storageKeys)
        {
            ArgumentNullException.ThrowIfNull(storage);
            ArgumentNullException.ThrowIfNull(storageKeys);

            var failures = new List<PhotoFileDeleteFailure>();
            foreach (var storageKey in storageKeys
                         .Where(key => !string.IsNullOrWhiteSpace(key))
                         .Distinct(StringComparer.Ordinal))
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
    }
}
