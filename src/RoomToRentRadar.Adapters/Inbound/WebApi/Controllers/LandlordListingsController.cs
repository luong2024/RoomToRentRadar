namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Domain.Entities;

[ApiController]
[Route("api/v1/landlord/listings")]
[Authorize(Policy = AuthorizationPolicies.LandlordOnly)]
[Produces("application/json")]
public sealed class LandlordListingsController : ControllerBase
{
    // Leave room for multipart fields and boundaries beyond the photo payload.
    private const long MaxRequestSizeBytes = ListingPhotoLimits.MaxCount * ListingPhotoLimits.MaxBytesPerPhoto + 10L * 1024 * 1024;
    private readonly IGetListingCoordinatesUseCase _getCoordinates;
    private readonly ICreateListingUseCase _createListing;
    private readonly IUpdateListingUseCase _updateListing;
    private readonly IUnpublishListingUseCase _unpublishListing;
    private readonly IGetLandlordListingsUseCase _getLandlordListings;
    private readonly IGetLandlordListingDetailUseCase _getLandlordListingDetail;
    private readonly IUploadRoomPhotoUseCase? _uploadRoomPhoto;
    private readonly IGetRoomGalleryUseCase? _getRoomGallery;

    public LandlordListingsController(
        ICreateListingUseCase createListing,
        IUpdateListingUseCase updateListing,
        IUnpublishListingUseCase unpublishListing,
        IGetListingCoordinatesUseCase getCoordinates,
        IGetLandlordListingsUseCase getLandlordListings,
        IGetLandlordListingDetailUseCase getLandlordListingDetail,
        IUploadRoomPhotoUseCase? uploadRoomPhoto = null,
        IGetRoomGalleryUseCase? getRoomGallery = null)
    {
        _createListing = createListing ?? throw new ArgumentNullException(nameof(createListing));
        _updateListing = updateListing ?? throw new ArgumentNullException(nameof(updateListing));
        _unpublishListing = unpublishListing ?? throw new ArgumentNullException(nameof(unpublishListing));
        _getCoordinates = getCoordinates ?? throw new ArgumentNullException(nameof(getCoordinates));
        _getLandlordListings = getLandlordListings ?? throw new ArgumentNullException(nameof(getLandlordListings));
        _getLandlordListingDetail = getLandlordListingDetail ?? throw new ArgumentNullException(nameof(getLandlordListingDetail));
        _uploadRoomPhoto = uploadRoomPhoto;
        _getRoomGallery = getRoomGallery;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<LandlordListingSummaryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetMyListings(CancellationToken cancellationToken)
    {
        if (!TryGetLandlordId(out var ownerId)) return Unauthorized();

        var items = await _getLandlordListings.ExecuteAsync(ownerId, cancellationToken);
        var response = items.Select(item => new LandlordListingSummaryResponse(
            item.ListingId,
            item.Title,
            item.Address,
            item.MonthlyRentVnd,
            item.DepositVnd,
            item.AreaM2,
            item.RoomType,
            item.Status,
            item.ModerationState,
            item.IsVerified,
            item.IsPubliclyVisible,
            item.ThumbnailUrl,
            item.PhotoCount,
            item.CreatedAtUtc,
            item.LastUpdatedUtc,
            item.Location?.Latitude,
            item.Location?.Longitude)).ToList();

        return Ok(response);
    }

    [HttpGet("{listingId}/detail")]
    [ProducesResponseType(typeof(LandlordListingDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetListingDetail(string listingId, CancellationToken cancellationToken)
    {
        if (!TryGetLandlordId(out var ownerId)) return Unauthorized();

        var item = await _getLandlordListingDetail.ExecuteAsync(ownerId, listingId, cancellationToken);
        return Ok(new LandlordListingDetailResponse(
            item.ListingId,
            item.Title,
            item.Address,
            item.MonthlyRentVnd,
            item.DepositVnd,
            item.AreaM2,
            item.RoomType,
            item.Description,
            item.Status,
            item.ModerationState,
            item.IsVerified,
            item.IsPubliclyVisible,
            item.ImageUrls,
            item.CreatedAtUtc,
            item.LastUpdatedUtc,
            item.Location?.Latitude,
            item.Location?.Longitude,
            item.Images?.Select(image => new ListingImageResponse(
                image.Id,
                image.Url,
                image.Is360,
                image.IsCover,
                image.DisplayOrder)).ToList() ?? []));
    }

    [HttpGet("{listingId}")]
    [ProducesResponseType(typeof(ListingCoordinatesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetCoordinates(string listingId, CancellationToken cancellationToken)
    {
        if (!TryGetLandlordId(out var ownerId)) return Unauthorized();
        var result = await _getCoordinates.ExecuteAsync(ownerId, listingId, cancellationToken);
        return Ok(new ListingCoordinatesResponse(result.ListingId, result.Location?.Latitude, result.Location?.Longitude));
    }

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestSizeBytes)]
    [ProducesResponseType(typeof(ListingWriteResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Create([FromForm] ListingFormRequest request, CancellationToken cancellationToken)
    {
        if (!TryGetLandlordId(out var ownerId)) return Unauthorized();
        var panoramaError = await ValidatePanoramaUploadAsync(
            resultingListingId: null,
            ownerId,
            request.PanoramaPhotos,
            request.Photos.Count + request.PanoramaPhotos.Count,
            cancellationToken);
        if (panoramaError is not null) return panoramaError;

        var result = await _createListing.ExecuteAsync(ownerId, ToCommand(request, []), cancellationToken);
        await UploadPanoramaPhotosAsync(result.ListingId, ownerId, request.PanoramaPhotos, cancellationToken);
        var response = ToResponse(result);
        return Created($"/api/rooms/{result.ListingId}", response);
    }

    [HttpPut("{listingId}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestSizeBytes)]
    [ProducesResponseType(typeof(ListingWriteResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(string listingId, [FromForm] ListingFormRequest request, CancellationToken cancellationToken)
    {
        if (!TryGetLandlordId(out var ownerId)) return Unauthorized();
        if (request.ReplaceGallery && request.ImageUrlsToRetain is { Count: > 0 })
        {
            throw new RequestValidationException("imageUrlsToRetain", "Do not send retained images when replacing the gallery.");
        }

        var panoramaError = await ValidatePanoramaUploadAsync(
            listingId,
            ownerId,
            request.PanoramaPhotos,
            (request.ReplaceGallery ? 0 : request.ImageUrlsToRetain?.Count ?? 0) + request.Photos.Count + request.PanoramaPhotos.Count,
            cancellationToken);
        if (panoramaError is not null) return panoramaError;

        IReadOnlyList<string>? retainedUrls = request.ReplaceGallery ? [] : request.ImageUrlsToRetain;
        var result = await _updateListing.ExecuteAsync(ownerId, listingId, ToCommand(request, retainedUrls), cancellationToken);
        await UploadPanoramaPhotosAsync(result.ListingId, ownerId, request.PanoramaPhotos, cancellationToken);
        return Ok(ToResponse(result));
    }

    [HttpPost("{listingId}/unpublish")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Unpublish(string listingId, CancellationToken cancellationToken)
    {
        if (!TryGetLandlordId(out var ownerId)) return Unauthorized();
        await _unpublishListing.ExecuteAsync(ownerId, listingId, cancellationToken);
        return NoContent();
    }

    private ListingWriteRequest ToCommand(ListingFormRequest request, IReadOnlyList<string>? retainedUrls)
    {
        var photos = request.Photos.Select(file => new ListingImageUpload(
            file.OpenReadStream,
            file.FileName,
            file.ContentType,
            file.Length)).ToList();
        return new ListingWriteRequest(
            request.Title,
            request.Address,
            request.MonthlyRentVnd,
            request.DepositVnd,
            request.AreaM2,
            request.RoomType,
            request.Description,
            photos,
            retainedUrls,
            ParseCoordinate("latitude", request.Latitude),
            ParseCoordinate("longitude", request.Longitude),
            request.CampusId);
    }

    private double? ParseCoordinate(string field, string? value)
    {
        // The scalar model binder can select the first value of a repeated multipart field.
        if (Request.HasFormContentType &&
            (Request.Form[field].Count > 1 || Request.Form.Files.GetFile(field) is not null))
        {
            throw new RequestValidationException(field, $"Send {field} once as a text field.");
        }

        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value.Contains('\0') || !double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var coordinate))
        {
            throw new RequestValidationException(field, $"Enter {field} as a number with a period as the decimal separator.");
        }

        return coordinate;
    }

    private static ListingWriteResponse ToResponse(ListingWriteResult result) => new(
        result.ListingId, result.ListingId, result.Status, result.ImageUrls,
        result.Location?.Latitude, result.Location?.Longitude);

    private async Task<IActionResult?> ValidatePanoramaUploadAsync(
        string? resultingListingId,
        Guid ownerId,
        IReadOnlyList<IFormFile>? panoramaPhotos,
        int plannedTotalPhotoCount,
        CancellationToken cancellationToken)
    {
        if (panoramaPhotos is null || panoramaPhotos.Count == 0)
        {
            return null;
        }

        if (_uploadRoomPhoto is null || _getRoomGallery is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Panorama uploads are unavailable."
            });
        }

        if (panoramaPhotos.Count > RoomPhoto.MaxPhotosPerRoom ||
            plannedTotalPhotoCount > RoomPhoto.MaxPhotosPerRoom ||
            panoramaPhotos.Any(photo =>
                photo.Length <= 0 ||
                photo.Length > RoomPhoto.MaxFileSizeBytes ||
                Path.GetExtension(photo.FileName).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png")))
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid panorama upload.",
                Detail = $"A room can contain at most {RoomPhoto.MaxPhotosPerRoom} photos. Each panorama must be a non-empty JPG or PNG no larger than {RoomPhoto.MaxFileSizeBytes / (1024 * 1024)} MB."
            });
        }

        var existingCount = 0;
        if (resultingListingId is not null)
        {
            var gallery = await _getRoomGallery.ExecuteForManagerAsync(
                resultingListingId,
                ownerId,
                cancellationToken: cancellationToken);
            existingCount = gallery.TotalCount;
        }

        if (existingCount + panoramaPhotos.Count > RoomPhoto.MaxPhotosPerRoom)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Room photo quota exceeded.",
                Detail = $"This room has {existingCount} photos; at most {RoomPhoto.MaxPhotosPerRoom - existingCount} additional photos can be uploaded."
            });
        }

        return null;
    }

    private async Task UploadPanoramaPhotosAsync(
        string listingId,
        Guid ownerId,
        IReadOnlyList<IFormFile>? panoramaPhotos,
        CancellationToken cancellationToken)
    {
        if (_uploadRoomPhoto is null || panoramaPhotos is null || panoramaPhotos.Count == 0)
        {
            return;
        }

        foreach (var file in panoramaPhotos)
        {
            if (file.Length <= 0)
            {
                continue;
            }

            using var buffer = new MemoryStream(file.Length <= int.MaxValue ? (int)file.Length : 0);
            await file.CopyToAsync(buffer, cancellationToken);
            var command = new UploadRoomPhotoCommand(
                RoomId: listingId,
                UploadedByUserId: ownerId,
                FileName: file.FileName,
                ContentType: string.IsNullOrWhiteSpace(file.ContentType) ? "image/jpeg" : file.ContentType,
                FileBytes: buffer.ToArray(),
                Is360: true,
                IsCover: false,
                Caption: null,
                IsAdmin: false);

            await _uploadRoomPhoto.ExecuteAsync(command, cancellationToken);
        }
    }

    private bool TryGetLandlordId(out Guid ownerId)
    {
        var value = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
        return Guid.TryParse(value, out ownerId) && ownerId != Guid.Empty;
    }
}
