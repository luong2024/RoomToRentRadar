using Microsoft.Extensions.Logging;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Inbound.UseCases.Photos;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Photos;

/// <summary>
/// BR-MED-03 hourly sweep: unattached uploads older than 24 h are deleted from <c>RoomPhotos</c> and
/// their files removed. Returns the number of photos actually removed; a row that was attached in the
/// meantime is skipped by the repository's conditional delete. One failing photo is logged and the
/// sweep continues with the rest.
/// </summary>
public sealed class CleanupExpiredPhotosUseCase : ICleanupExpiredPhotosUseCase
{
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IPhotoStoragePort _storage;
    private readonly ILogger<CleanupExpiredPhotosUseCase> _logger;

    public CleanupExpiredPhotosUseCase(
        IRoomPhotoRepository photoRepository,
        IPhotoStoragePort storage,
        ILogger<CleanupExpiredPhotosUseCase> logger)
    {
        ArgumentNullException.ThrowIfNull(photoRepository);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(logger);

        _photoRepository = photoRepository;
        _storage = storage;
        _logger = logger;
    }

    public async Task<int> ExecuteAsync(CancellationToken ct = default)
    {
        var cutoffUtc = DateTime.UtcNow - PhotoFileRules.UnattachedPhotoLifetime;
        var expiredPhotos = await _photoRepository.ListExpiredUnattachedAsync(cutoffUtc, ct).ConfigureAwait(false);

        var removed = 0;
        foreach (var photo in expiredPhotos)
        {
            try
            {
                var attempt = await _photoRepository
                    .DeleteUnattachedAsync(photo.Id, photo.UploadedByUserId, ct)
                    .ConfigureAwait(false);

                if (attempt.Outcome != PhotoDeleteOutcome.Deleted)
                {
                    continue;
                }

                if (attempt.Photo is not null)
                {
                    var failures = await PhotoFileCleanup.DeleteAsync(_storage, attempt.Photo).ConfigureAwait(false);
                    foreach (var failure in failures)
                    {
                        _logger.LogWarning(
                            "Failed to delete media file {StorageKey} for photo {PhotoId}: {ExceptionType}",
                            failure.StorageKey,
                            photo.Id,
                            failure.ExceptionType);
                    }
                }

                removed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One broken photo must not abort the whole sweep; the next run retries it.
                _logger.LogWarning(
                    ex,
                    "Failed to clean up expired photo {PhotoId}: {ExceptionType}",
                    photo.Id,
                    ex.GetType().Name);
            }
        }

        return removed;
    }
}
