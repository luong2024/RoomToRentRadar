namespace RoomToRentRadar.Ports.Inbound.UseCases.Photos;

/// <summary>Counts returned by <see cref="IReconcileMediaStorageUseCase"/> and logged by its job.</summary>
public sealed record MediaReconciliationResult(
    int ScannedFiles,
    int ReferencedKeys,
    int OrphanCandidates,
    int DeletedFiles,
    int DeleteFailures,
    int MissingFiles);
