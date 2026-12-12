using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Api.Auth;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.Api.Controllers
{
    /// <summary>
    /// US04 / T04.1 — "C" of the MVC Web API: photo gallery and 360° photo of a room.
    /// AC1: up to 20 photos per room (at least 8 always possible); the response says whether 8 are reached.
    /// AC2: the 360° photo is returned separately with IsPanorama = true for the viewer.
    /// AC3: photo files never change (new key per upload), so they are sent with a one-year immutable cache
    ///      and support HTTP range requests for progressive loading.
    /// AC4: HasPhotos = false tells the client to show a placeholder.
    /// Viewing is public; changes need a Landlord/Admin JWT, and a landlord may only change their own rooms
    /// (checked in PhotoGalleryService with the caller read from the token).
    /// </summary>
    [ApiController]
    [Route("api/rooms/{roomId:int}/photos")]
    [Produces("application/json")]
    public sealed class PhotoGalleryController : ControllerBase
    {
        private const string RoomNotFoundMessage = "Không tìm thấy phòng trọ.";
        private const string UploadedPrefix = "u/";

        private readonly IPhotoGalleryService _gallery;
        private readonly IRoomListingRepository _rooms;

        public PhotoGalleryController(IPhotoGalleryService gallery, IRoomListingRepository rooms)
        {
            _gallery = gallery;
            _rooms = rooms;
        }

        /// <summary>GET /api/rooms/{roomId}/photos → 200 gallery | 404 room not found.</summary>
        [HttpGet]
        [AllowAnonymous]
        [ProducesResponseType<PhotoGalleryResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetGallery(int roomId, CancellationToken cancellationToken)
        {
            var isPublic = await GetPublicPhotoAccessAsync(roomId);
            if (isPublic is null) return NotFound(new ErrorResponse(RoomNotFoundMessage));

            var gallery = await _gallery.GetGalleryAsync(roomId, cancellationToken);
            if (gallery is null)
            {
                return NotFound(new ErrorResponse(RoomNotFoundMessage));
            }

            Response.Headers[HeaderNames.CacheControl] = isPublic.Value ? "public, max-age=60" : "private, no-store";
            return Ok(new PhotoGalleryResponse(
                gallery.RoomId,
                gallery.Photos.Select(photo => ToResponse(roomId, photo)).ToList(),
                gallery.Panorama is null ? null : ToResponse(roomId, gallery.Panorama),
                gallery.HasPhotos,
                gallery.MeetsMinimumPhotoCount,
                PhotoGalleryLimits.MaxPhotosPerRoom));
        }

        /// <summary>
        /// GET /api/rooms/{roomId}/photos/files/{fileName} → 200 image | 404.
        /// Serves uploaded files with a long immutable cache (AC3).
        /// </summary>
        [HttpGet("files/{fileName}", Name = nameof(GetPhotoFile))]
        [AllowAnonymous]
        [Produces("image/jpeg", "image/png", "image/webp")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetPhotoFile(int roomId, string fileName, CancellationToken cancellationToken)
        {
            var isPublic = await GetPublicPhotoAccessAsync(roomId);
            if (isPublic is null) return NotFound();

            var file = await _gallery.OpenPhotoAsync(roomId, UploadedPrefix + fileName, cancellationToken);
            if (file is null)
            {
                return NotFound();
            }

            Response.Headers[HeaderNames.CacheControl] = isPublic.Value
                ? "public, max-age=31536000, immutable"
                : "private, no-store";
            // Public images: the 360° viewer (Pannellum in a WebView, origin "null") loads them with
            // crossOrigin = "anonymous" and needs this header to draw them on its WebGL canvas.
            if (isPublic.Value) Response.Headers[HeaderNames.AccessControlAllowOrigin] = "*";
            // The file name is unique per upload, so it doubles as a strong ETag.
            var etag = new EntityTagHeaderValue($"\"{Path.GetFileNameWithoutExtension(fileName)}\"");
            return File(file.Content, file.ContentType, file.LastModified, etag, enableRangeProcessing: true);
        }

        /// <summary>
        /// POST /api/rooms/{roomId}/photos (multipart/form-data: file, isPanorama)
        /// → 201 photo | 400 | 401 | 403 | 404 | 409 limit | 413 too large | 415 not an image.
        /// </summary>
        [HttpPost]
        [Authorize(Roles = $"{Constants.UserRoles.Landlord},{Constants.UserRoles.Admin}")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(PhotoGalleryRules.MaxFileSizeBytes + 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = PhotoGalleryRules.MaxFileSizeBytes + 1024 * 1024)]
        [ProducesResponseType<PhotoOperationResponse>(StatusCodes.Status201Created)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status413PayloadTooLarge)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status415UnsupportedMediaType)]
        public async Task<IActionResult> Upload(int roomId, [FromForm] UploadPhotoRequest request, CancellationToken cancellationToken)
        {
            if (!TryGetCaller(out var caller))
            {
                return Unauthorized(new ErrorResponse("Token không hợp lệ."));
            }

            if (request.File is null || request.File.Length == 0)
            {
                return BadRequest(new ErrorResponse("Chưa chọn ảnh để tải lên."));
            }

            if (request.File.Length > PhotoGalleryRules.MaxFileSizeBytes)
            {
                return StatusCode(StatusCodes.Status413PayloadTooLarge, new ErrorResponse("Ảnh vượt quá 10 MB."));
            }

            await using var stream = request.File.OpenReadStream();
            var result = await _gallery.AddPhotoAsync(
                roomId, caller, stream, request.File.FileName, request.IsPanorama, cancellationToken);

            if (!result.Succeeded)
            {
                return ToError(result);
            }

            var photo = result.Photo is null ? null : ToResponse(roomId, result.Photo);
            return Created($"/api/rooms/{roomId}/photos", new PhotoOperationResponse(result.Message, photo));
        }

        /// <summary>DELETE /api/rooms/{roomId}/photos?key=... → 200 | 400 | 401 | 403 | 404.</summary>
        [HttpDelete]
        [Authorize(Roles = $"{Constants.UserRoles.Landlord},{Constants.UserRoles.Admin}")]
        [ProducesResponseType<PhotoOperationResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Remove(int roomId, [FromQuery] string? key, CancellationToken cancellationToken)
        {
            if (!TryGetCaller(out var caller))
            {
                return Unauthorized(new ErrorResponse("Token không hợp lệ."));
            }

            var result = await _gallery.RemovePhotoAsync(roomId, caller, key ?? string.Empty, cancellationToken);
            return result.Succeeded ? Ok(new PhotoOperationResponse(result.Message)) : ToError(result);
        }

        /// <summary>PUT /api/rooms/{roomId}/photos/order → 200 | 400 | 401 | 403 | 404.</summary>
        [HttpPut("order")]
        [Authorize(Roles = $"{Constants.UserRoles.Landlord},{Constants.UserRoles.Admin}")]
        [Consumes("application/json")]
        [ProducesResponseType<PhotoOperationResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Reorder(int roomId, [FromBody] ReorderPhotosRequest request, CancellationToken cancellationToken)
        {
            if (!TryGetCaller(out var caller))
            {
                return Unauthorized(new ErrorResponse("Token không hợp lệ."));
            }

            var result = await _gallery.ReorderPhotosAsync(roomId, caller, request.Keys, cancellationToken);
            return result.Succeeded ? Ok(new PhotoOperationResponse(result.Message)) : ToError(result);
        }

        // ---------------------------------------------------------------- helpers

        private async Task<bool?> GetPublicPhotoAccessAsync(int roomId)
        {
            var room = await _rooms.GetByIdAsync(roomId);
            if (room is null) return null;
            if (room.IsVerified) return true;
            if (AuthController.TryGetUserId(User, out var userId) &&
                (userId == room.LandlordId || User.IsInRole(Constants.UserRoles.Admin)))
                return false;
            return null;
        }

        /// <summary>Caller from the JWT only ("sub" + "role"), never from IAuthService.CurrentUser.</summary>
        private bool TryGetCaller(out PhotoCaller caller)
        {
            caller = null!;
            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return false;
            }

            var role = User.FindFirst(JwtTokenService.RoleClaim)?.Value;
            if (string.IsNullOrWhiteSpace(role))
            {
                return false;
            }

            caller = new PhotoCaller(userId, role);
            return true;
        }

        private PhotoResponse ToResponse(int roomId, RoomPhoto photo)
        {
            string url = photo.Source;
            if (photo.IsUploaded)
            {
                string fileName = photo.Key[UploadedPrefix.Length..];
                url = Url.Link(nameof(GetPhotoFile), new { roomId, fileName }) ?? url;
            }

            return new PhotoResponse(photo.Key, url, photo.IsPanorama, photo.SortOrder);
        }

        private ObjectResult ToError(PhotoOperationResult result)
        {
            int status = result.ErrorCode switch
            {
                PhotoErrorCode.InvalidInput => StatusCodes.Status400BadRequest,
                PhotoErrorCode.Forbidden => StatusCodes.Status403Forbidden,
                PhotoErrorCode.NotFound => StatusCodes.Status404NotFound,
                PhotoErrorCode.FileTooLarge => StatusCodes.Status413PayloadTooLarge,
                PhotoErrorCode.UnsupportedType => StatusCodes.Status415UnsupportedMediaType,
                PhotoErrorCode.LimitReached => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status500InternalServerError,
            };

            return StatusCode(status, new ErrorResponse(result.Message));
        }
    }
}
