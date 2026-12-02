namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>
/// One file of the physical media store. <see cref="StorageKey"/> is relative and slash-separated
/// (for example <c>rooms/2026/12/{photoId}/original.jpg</c>); absolute filesystem paths are never
/// exposed outside Infrastructure (ADR-008).
/// </summary>
public sealed record MediaFileInfo(string StorageKey, long LengthBytes, DateTime LastWriteTimeUtc);

/// <summary>
/// Read-only inventory of the files behind <see cref="IPhotoStoragePort"/>. The reconciliation job
/// uses it to find files that no <c>RoomPhotos</c> row references (BR-MED-03).
/// </summary>
public interface IMediaInventoryPort
{
    IAsyncEnumerable<MediaFileInfo> ListAsync(CancellationToken ct = default);
}
