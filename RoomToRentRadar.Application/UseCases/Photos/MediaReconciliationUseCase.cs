using Microsoft.Extensions.Logging;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Inbound.UseCases.Photos;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Photos;

/// <summary>
/// BR-MED-03 / ADR-008 disk ↔ DB reconciliation without a schema migration. Unreferenced files under
/// <c>rooms/</c> older than the grace period are deleted; referenced keys whose file is missing are
/// logged and counted. The database is the source of truth, so no photo row is ever deleted here.
/// </summary>
public sealed class MediaReconciliationUseCase : IReconcileMediaStorageUseCase
{
    private const string ManagedPrefix = "rooms/";

    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IMediaInventoryPort _inventory;
    private readonly IPhotoStoragePort _storage;
    private readonly ILogger<MediaReconciliationUseCase> _logger;

    public MediaReconciliationUseCase(
        IRoomPhotoRepository photoRepository,
        IMediaInventoryPort inventory,
        IPhotoStoragePort storage,
        ILogger<MediaReconciliationUseCase> logger)
    {
        ArgumentNullException.ThrowIfNull(photoRepository);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(logger);

        _photoRepository = photoRepository;
        _inventory = inventory;
        _storage = storage;
        _logger = logger;
    }

    public async Task<MediaReconciliationResult> ExecuteAsync(CancellationToken ct = default)
    {
        var referencedKeys = new HashSet<string>(
            await _photoRepository.ListReferencedStorageKeysAsync(ct).ConfigureAwait(false),
            StringComparer.Ordinal);

        var cutoffUtc = DateTime.UtcNow - PhotoFileRules.MediaReconciliationGracePeriod;
        var inventoryKeys = new HashSet<string>(StringComparer.Ordinal);

        var scannedFiles = 0;
        var orphanCandidates = 0;
        var deletedFiles = 0;
        var deleteFailures = 0;

        await foreach (var file in _inventory.ListAsync(ct).ConfigureAwait(false))
        {
            scannedFiles++;

            if (!file.StorageKey.StartsWith(ManagedPrefix, StringComparison.Ordinal))
            {
                continue; // SeedMedia and anything else outside the managed media root.
            }

            inventoryKeys.Add(file.StorageKey);

            if (referencedKeys.Contains(file.StorageKey))
            {
                continue;
            }

            orphanCandidates++;

            if (file.LastWriteTimeUtc >= cutoffUtc)
            {
                continue; // Grace period: never delete a file that may belong to an in-flight upload.
            }

            try
            {
                await _storage.DeleteAsync(file.StorageKey, ct).ConfigureAwait(false);
                deletedFiles++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                deleteFailures++;
                _logger.LogWarning(
                    "Failed to delete orphan media file {StorageKey}: {ExceptionType}",
                    file.StorageKey,
                    ex.GetType().Name);
            }
        }

        var missingFiles = 0;
        foreach (var storageKey in referencedKeys)
        {
            if (!storageKey.StartsWith(ManagedPrefix, StringComparison.Ordinal) ||
                inventoryKeys.Contains(storageKey))
            {
                continue;
            }

            missingFiles++;
            _logger.LogWarning("Referenced media file is missing: {StorageKey}", storageKey);
        }

        return new MediaReconciliationResult(
            ScannedFiles: scannedFiles,
            ReferencedKeys: referencedKeys.Count,
            OrphanCandidates: orphanCandidates,
            DeletedFiles: deletedFiles,
            DeleteFailures: deleteFailures,
            MissingFiles: missingFiles);
    }
}
