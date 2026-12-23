using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

public sealed record RoomPhotoUploadPolicy(
    int MaxTotalPhotos = RoomPhoto.MaxPhotosPerRoom,
    int Max360Photos = RoomPhoto.Max360PhotosPerRoom,
    IReadOnlyList<RoomPhoto>? LegacySeedPhotos = null,
    string? ClientUploadId = null);

public sealed record GallerySnapshot(
    IReadOnlyList<RoomPhoto> Photos,
    long StateVersion,
    int MinStandardPhotosRequired,
    bool LegacyUrlsMerged = true,
    string? PendingReplaceSyncId = null,
    string? LastAppliedReplaceSyncId = null);

public interface IRoomPhotoRepository
{
    Task<IReadOnlyList<RoomPhoto>> GetByRoomIdAsync(string roomId, CancellationToken cancellationToken = default);

    Task<RoomPhoto?> GetByIdAsync(string roomId, string photoId, CancellationToken cancellationToken = default);

    Task<int> CountByRoomIdAsync(string roomId, CancellationToken cancellationToken = default);

    Task AddAsync(RoomPhoto photo, CancellationToken cancellationToken = default);

    Task<RoomPhoto> AddWithinQuotaAsync(
        string roomId,
        int maxPhotosPerRoom,
        bool requestCover,
        Func<int, bool, RoomPhoto> photoFactory,
        CancellationToken cancellationToken = default);

    Task<RoomPhoto> AddWithinQuotaAsync(
        string roomId,
        RoomPhotoUploadPolicy policy,
        bool requestCover,
        Func<int, bool, RoomPhoto> photoFactory,
        CancellationToken cancellationToken = default) =>
        AddWithinQuotaAsync(roomId, policy.MaxTotalPhotos, requestCover, photoFactory, cancellationToken);

    Task<IReadOnlyList<RoomPhoto>> ReorderAsync(
        string roomId,
        IReadOnlyList<string> orderedPhotoIds,
        string? coverPhotoId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RoomPhoto>> ReorderAsync(
        string roomId,
        IReadOnlyList<string> orderedPhotoIds,
        string? coverPhotoId,
        IReadOnlyList<RoomPhoto>? legacySeedPhotos,
        CancellationToken cancellationToken = default) =>
        ReorderAsync(roomId, orderedPhotoIds, coverPhotoId, cancellationToken);

    Task<RoomPhoto?> MarkPendingDeletionAsync(
        string roomId,
        string photoId,
        CancellationToken cancellationToken = default);

    Task<RoomPhoto?> MarkPendingDeletionAsync(
        string roomId,
        string photoId,
        int minStandardPhotosRequired,
        IReadOnlyList<RoomPhoto>? legacySeedPhotos = null,
        CancellationToken cancellationToken = default) =>
        MarkPendingDeletionAsync(roomId, photoId, cancellationToken);

    Task<IReadOnlyList<RoomPhoto>> GetPendingDeletionAsync(
        string roomId,
        CancellationToken cancellationToken = default);

    async Task RestorePendingDeletionAsync(
        string roomId,
        string photoId,
        bool restoreAsCover,
        CancellationToken cancellationToken = default)
    {
        var pending = await GetPendingDeletionAsync(roomId, cancellationToken);
        var target = pending.FirstOrDefault(p => string.Equals(p.Id, photoId, StringComparison.Ordinal));
        if (target is null)
        {
            return;
        }

        await DeleteAsync(roomId, photoId, cancellationToken);
        target.SetAsCover(restoreAsCover && !target.Is360);
        await AddAsync(target, cancellationToken);
    }

    Task UpdateAsync(RoomPhoto photo, CancellationToken cancellationToken = default);

    Task DeleteAsync(string roomId, string photoId, CancellationToken cancellationToken = default);

    async Task<GallerySnapshot> GetGallerySnapshotAsync(string roomId, CancellationToken cancellationToken = default)
    {
        var photos = await GetByRoomIdAsync(roomId, cancellationToken);
        return new GallerySnapshot(photos, photos.Count > 0 ? 1 : 0, 0, LegacyUrlsMerged: photos.Count > 0);
    }

    Task<RoomPhoto?> FindByClientUploadIdAsync(string roomId, string clientUploadId, CancellationToken cancellationToken = default) =>
        Task.FromResult<RoomPhoto?>(null);

    async Task<GallerySnapshot> ApplyPublicationGuardAsync(
        string roomId,
        int minStandardPhotosRequired,
        IReadOnlyList<RoomPhoto>? legacySeedPhotos = null,
        string? requestedCoverPhotoId = null,
        CancellationToken cancellationToken = default)
    {
        var photos = await GetByRoomIdAsync(roomId, cancellationToken);
        return new GallerySnapshot(photos, 1, minStandardPhotosRequired);
    }

    async Task<GallerySnapshot> ReplaceGallerySnapshotAsync(
        string roomId,
        IReadOnlyList<RoomPhoto> photos,
        int minStandardPhotosRequired,
        CancellationToken cancellationToken = default)
    {
        var existing = await GetByRoomIdAsync(roomId, cancellationToken);
        foreach (var old in existing)
        {
            await DeleteAsync(roomId, old.Id, cancellationToken);
        }

        foreach (var photo in photos)
        {
            await AddAsync(photo, cancellationToken);
        }

        return new GallerySnapshot(photos, 1, minStandardPhotosRequired, LegacyUrlsMerged: true);
    }

    Task<GallerySnapshot> ReplaceGallerySnapshotAsync(
        string roomId,
        IReadOnlyList<RoomPhoto> photos,
        int minStandardPhotosRequired,
        long? expectedStateVersion,
        CancellationToken cancellationToken = default) =>
        ReplaceGallerySnapshotAsync(roomId, photos, minStandardPhotosRequired, cancellationToken);

    Task<GallerySnapshot> ReplaceGallerySnapshotAsync(
        string roomId,
        IReadOnlyList<RoomPhoto> photos,
        int minStandardPhotosRequired,
        long? expectedStateVersion,
        Guid? reservationSyncId,
        CancellationToken cancellationToken = default) =>
        ReplaceGallerySnapshotAsync(roomId, photos, minStandardPhotosRequired, expectedStateVersion, cancellationToken);

    Task ReserveGalleryReplaceAsync(
        string roomId,
        long expectedStateVersion,
        Guid reservationSyncId,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    Task ReleaseGalleryReplaceReservationAsync(
        string roomId,
        Guid reservationSyncId,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
