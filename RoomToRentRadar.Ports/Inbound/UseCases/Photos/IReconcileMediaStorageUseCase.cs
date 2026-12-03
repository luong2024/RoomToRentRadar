namespace RoomToRentRadar.Ports.Inbound.UseCases.Photos;

/// <summary>
/// Reconciles the physical media store with <c>RoomPhotos</c> (BR-MED-03, ADR-008): deletes old
/// unreferenced <c>rooms/...</c> files (orphans left by a failed cleanup) and reports referenced keys
/// whose file is missing. The database stays the source of truth; referenced rows are never deleted.
/// </summary>
public interface IReconcileMediaStorageUseCase
{
    Task<MediaReconciliationResult> ExecuteAsync(CancellationToken ct = default);
}
