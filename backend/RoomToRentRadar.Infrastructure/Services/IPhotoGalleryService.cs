namespace RoomToRentRadar.Services
{
    /// <summary>
    /// TASK OWNER: T04.1 (Nguyễn Đăng Quang — US04: Build photo upload pipeline and gallery API).
    /// Photo upload pipeline and gallery, served by PhotoGalleryController (route /api/rooms/{roomId}/photos)
    /// and consumed by T04.2 (ApiPhotoGalleryClient → PhotoGallery360Page).
    /// Storage follows the shared schema: 2D photos live in RoomListing.PhotosJson (JSON array of keys)
    /// and the single 360° photo lives in RoomListing.Panorama360Url. No new tables are created.
    /// The caller is always passed in from the JWT (<see cref="PhotoCaller"/>); never read IAuthService.CurrentUser here.
    /// </summary>
    public interface IPhotoGalleryService
    {
        /// <summary>Returns the gallery of a room (anyone may view). Returns null if the room does not exist.</summary>
        Task<RoomGallery?> GetGalleryAsync(int roomId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Validates the file (size, JPEG/PNG/WebP signature, pixel size), strips JPEG metadata (EXIF/GPS)
        /// and stores it. Only the room's landlord or an Admin may upload.
        /// When <paramref name="isPanorama"/> is true the image must be 2:1 and replaces the existing 360° photo.
        /// </summary>
        /// <param name="fileName">Original name, used only for logging; never used as a path.</param>
        Task<PhotoOperationResult> AddPhotoAsync(
            int roomId, PhotoCaller caller, Stream content, string fileName, bool isPanorama,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Removes a 2D photo or the 360° photo identified by <see cref="RoomPhoto.Key"/>.
        /// Only the room's landlord or an Admin may remove.
        /// </summary>
        Task<PhotoOperationResult> RemovePhotoAsync(
            int roomId, PhotoCaller caller, string photoKey, CancellationToken cancellationToken = default);

        /// <summary>
        /// Reorders 2D photos. <paramref name="orderedKeys"/> must contain exactly the current photo keys.
        /// Only the room's landlord or an Admin may reorder.
        /// </summary>
        Task<PhotoOperationResult> ReorderPhotosAsync(
            int roomId, PhotoCaller caller, IReadOnlyList<string> orderedKeys,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Opens a stored photo file for download, or returns null if the key is unknown or the file is missing.
        /// Keys are validated so a request can never read outside the photo folder.
        /// </summary>
        Task<StoredPhotoFile?> OpenPhotoAsync(int roomId, string photoKey, CancellationToken cancellationToken = default);
    }

    /// <summary>Who is calling, read by the controller from the JWT (user id and role claims).</summary>
    public sealed record PhotoCaller(int UserId, string Role);

    /// <summary>A stored photo opened for streaming; the caller disposes <see cref="Content"/>.</summary>
    public sealed record StoredPhotoFile(Stream Content, string ContentType, DateTimeOffset LastModified);

    /// <summary>Limits agreed for US04 (AC1 requires at least 8 photos per listing).</summary>
    public static class PhotoGalleryLimits
    {
        public const int MinRecommendedPhotos = 8;
        public const int MaxPhotosPerRoom = 20;
        public const long MaxFileSizeBytes = 10L * 1024 * 1024;
        public const int MinImageSide = 200;

        /// <summary>Equirectangular 360° images are 2:1; small tolerance for rounding by cameras.</summary>
        public const double PanoramaAspectRatio = 2.0;
        public const double PanoramaAspectTolerance = 0.02;
    }

    /// <summary>All photos of one room, ready for the gallery UI.</summary>
    /// <param name="Photos">2D photos in display order (for CarouselView).</param>
    /// <param name="Panorama">The 360° photo for the Pannellum viewer, or null if the room has none.</param>
    public sealed record RoomGallery(int RoomId, IReadOnlyList<RoomPhoto> Photos, RoomPhoto? Panorama)
    {
        /// <summary>False when the room has no photo at all, so the client shows a placeholder (AC4).</summary>
        public bool HasPhotos => Photos.Count > 0 || Panorama is not null;

        /// <summary>True if the gallery meets AC1 (at least 8 photos).</summary>
        public bool MeetsMinimumPhotoCount => Photos.Count >= PhotoGalleryLimits.MinRecommendedPhotos;
    }

    /// <summary>One photo of a room.</summary>
    /// <param name="Key">Value stored in PhotosJson / Panorama360Url; pass it back to Remove/Reorder.</param>
    /// <param name="Source">
    /// Uploaded photos: the key itself (the controller turns it into an absolute download URL).
    /// Seed photos: the original value (bundled image name or external URL).
    /// </param>
    /// <param name="IsUploaded">True if the file is stored by this service and served by the API.</param>
    /// <param name="IsPanorama">True for the 360° photo, so the client opens the interactive viewer (AC2).</param>
    /// <param name="SortOrder">0-based display order; the panorama uses -1.</param>
    public sealed record RoomPhoto(string Key, string Source, bool IsUploaded, bool IsPanorama, int SortOrder);

    /// <summary>Why a photo operation failed (comments show the HTTP status the controller returns).</summary>
    public enum PhotoErrorCode
    {
        None = 0,
        InvalidInput,     // 400
        Forbidden,        // 403
        NotFound,         // 404 (room or photo key)
        FileTooLarge,     // 413
        UnsupportedType,  // 415
        LimitReached,     // 409: room already has MaxPhotosPerRoom photos
        StorageFailed,    // 500: disk or database error, details are logged
    }

    /// <summary>Result of an upload/remove/reorder, with a Vietnamese message ready for the UI.</summary>
    public sealed record PhotoOperationResult(
        bool Succeeded, PhotoErrorCode ErrorCode, string Message, RoomPhoto? Photo = null)
    {
        public static PhotoOperationResult Success(string message, RoomPhoto? photo = null) =>
            new(true, PhotoErrorCode.None, message, photo);

        public static PhotoOperationResult Failure(PhotoErrorCode errorCode, string message) =>
            new(false, errorCode, message);
    }
}
