using System.ComponentModel.DataAnnotations;

namespace RoomToRentRadar.Api.Models
{
    // ============================================================================
    // US04 / T04.1 — "M" of the MVC Web API: request/response models for PhotoGalleryController.
    // Route: /api/rooms/{roomId}/photos. Consumed by T04.2 (ApiPhotoGalleryClient).
    // Errors use the shared ErrorResponse (AuthModels.cs).
    // ============================================================================

    /// <summary>
    /// Form fields of POST /api/rooms/{roomId}/photos (multipart/form-data).
    /// Not a record: [FromForm] binding needs settable properties.
    /// </summary>
    public sealed class UploadPhotoRequest
    {
        /// <summary>The image file (JPEG, PNG or WebP, at most 10 MB).</summary>
        [Required(ErrorMessage = "Chưa chọn ảnh để tải lên.")]
        public IFormFile? File { get; set; }

        /// <summary>True to upload the room's 360° photo (2:1); it replaces the current one.</summary>
        public bool IsPanorama { get; set; }
    }

    /// <summary>Body of PUT /api/rooms/{roomId}/photos/order.</summary>
    public sealed record ReorderPhotosRequest(
        [Required(ErrorMessage = "Thiếu danh sách ảnh.")]
        [MinLength(1, ErrorMessage = "Danh sách ảnh trống.")]
        [MaxLength(PhotoGalleryRules.MaxPhotosPerRoom, ErrorMessage = "Danh sách ảnh quá dài.")]
        IReadOnlyList<string> Keys);

    /// <summary>One photo as the gallery UI needs it.</summary>
    /// <param name="Key">Pass back to DELETE /photos?key=... and PUT /photos/order.</param>
    /// <param name="Url">Absolute URL for uploaded photos; seed values (bundled image name or URL) as stored.</param>
    /// <param name="IsPanorama">True: open in the 360° viewer (AC2).</param>
    public sealed record PhotoResponse(string Key, string Url, bool IsPanorama, int SortOrder);

    /// <summary>Body of GET /api/rooms/{roomId}/photos.</summary>
    /// <param name="HasPhotos">False: the client shows a placeholder (AC4).</param>
    /// <param name="MeetsMinimumPhotoCount">True when the room has at least 8 photos (AC1).</param>
    /// <param name="MaxPhotos">Upload limit, so the UI can disable the add button.</param>
    public sealed record PhotoGalleryResponse(
        int RoomId,
        IReadOnlyList<PhotoResponse> Photos,
        PhotoResponse? Panorama,
        bool HasPhotos,
        bool MeetsMinimumPhotoCount,
        int MaxPhotos);

    /// <summary>Body returned after a successful upload, remove or reorder.</summary>
    public sealed record PhotoOperationResponse(string Message, PhotoResponse? Photo = null);

    /// <summary>Limits mirrored from Infrastructure so DataAnnotations can use constants.</summary>
    public static class PhotoGalleryRules
    {
        public const int MaxPhotosPerRoom = RoomToRentRadar.Services.PhotoGalleryLimits.MaxPhotosPerRoom;
        public const long MaxFileSizeBytes = RoomToRentRadar.Services.PhotoGalleryLimits.MaxFileSizeBytes;
    }
}
