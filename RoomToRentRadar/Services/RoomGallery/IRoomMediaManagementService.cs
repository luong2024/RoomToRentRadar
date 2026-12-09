using RoomToRentRadar.Models.RoomGallery;

namespace RoomToRentRadar.Services.RoomGallery;

public sealed record RoomMediaOperationResult<T>(
    bool IsSuccess,
    T? Data = default,
    string? ErrorMessage = null)
{
    public static RoomMediaOperationResult<T> Success(T data) => new(true, data, null);
    public static RoomMediaOperationResult<T> Failure(string errorMessage) => new(false, default, errorMessage);
}

public sealed record RoomMediaOperationResult(
    bool IsSuccess,
    string? ErrorMessage = null,
    bool IsNotFound = false)
{
    public static RoomMediaOperationResult Success() => new(true, null, false);
    public static RoomMediaOperationResult Failure(string errorMessage) => new(false, errorMessage, false);
    public static RoomMediaOperationResult NotFound(string errorMessage) => new(false, errorMessage, true);
}

/// <summary>
/// Authenticated Landlord/Admin media management service for uploading and deleting 360° panoramas.
/// </summary>
public interface IRoomMediaManagementService
{
    Task<RoomMediaOperationResult<RoomGalleryModel>> GetManagedGalleryAsync(
        string roomId,
        CancellationToken cancellationToken = default);

    Task<RoomMediaOperationResult<RoomPhotoModel>> UploadPhotoAsync(
        string roomId,
        Stream fileStream,
        string fileName,
        string contentType,
        bool is360,
        string? caption = null,
        CancellationToken cancellationToken = default,
        string? clientUploadId = null);

    Task<RoomMediaOperationResult> DeletePhotoAsync(
        string roomId,
        string photoId,
        CancellationToken cancellationToken = default);
}
