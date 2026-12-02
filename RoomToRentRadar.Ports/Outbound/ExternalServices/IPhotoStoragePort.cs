namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>
/// Local-disk media store behind a port (ADR-008). Keys are relative paths such as
/// <c>rooms/2026/11/{photoId}/original.jpg</c>; <see cref="GetPublicUrl"/> turns a key into the
/// absolute URL returned in DTOs. <see cref="SaveAsync"/> must never overwrite an existing key and
/// must not leave a final file behind when it fails.
/// </summary>
public interface IPhotoStoragePort
{
    Task SaveAsync(string storageKey, Stream content, CancellationToken ct = default);

    Task DeleteAsync(string storageKey, CancellationToken ct = default);

    string GetPublicUrl(string storageKey);
}
