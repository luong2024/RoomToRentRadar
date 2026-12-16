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
    private readonly IPublishListingUseCase? _publishListing;
    private readonly ISelectListingCoverUseCase? _selectCover;

    public LandlordListingsController(
        ICreateListingUseCase createListing,
        IUpdateListingUseCase updateListing,
        IUnpublishListingUseCase unpublishListing,
        IGetListingCoordinatesUseCase getCoordinates,
        IGetLandlordListingsUseCase getLandlordListings,
        IGetLandlordListingDetailUseCase getLandlordListingDetail,
        IPublishListingUseCase? publishListing = null,
        ISelectListingCoverUseCase? selectCover = null)
    {
        _createListing = createListing ?? throw new ArgumentNullException(nameof(createListing));
        _updateListing = updateListing ?? throw new ArgumentNullException(nameof(updateListing));
        _unpublishListing = unpublishListing ?? throw new ArgumentNullException(nameof(unpublishListing));
        _getCoordinates = getCoordinates ?? throw new ArgumentNullException(nameof(getCoordinates));
        _getLandlordListings = getLandlordListings ?? throw new ArgumentNullException(nameof(getLandlordListings));
        _getLandlordListingDetail = getLandlordListingDetail ?? throw new ArgumentNullException(nameof(getLandlordListingDetail));
        _publishListing = publishListing;
        _selectCover = selectCover;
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
            item.Location?.Longitude,
            item.CanPublish)).ToList();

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
            item.AvailableRoomCount,
            item.MaxOccupants,
            item.AvailableFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ListingDetailDtoMapper.ToDto(item.RentalFees),
            ListingDetailDtoMapper.ToDto(item.AdministrativeAddress),
            ListingDetailDtoMapper.ToDto(item.ContactInformation),
            item.Amenities,
            ListingDetailDtoMapper.ToDto(item.Facilities),
            ListingDetailDtoMapper.ToDto(item.RentalRules),
            item.CoverImageId,
            item.CoverImageUrl,
            item.Images));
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
    [RequestFormLimits(MultipartBodyLengthLimit = ListingPhotoLimits.MaxBytesPerPhoto)]
    [ProducesResponseType(typeof(ListingWriteResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Create([FromForm] ListingFormRequest request, CancellationToken cancellationToken)
    {
        if (!TryGetLandlordId(out var ownerId)) return Unauthorized();
        var result = await _createListing.ExecuteAsync(ownerId, ToCommand(request, []), cancellationToken);
        var response = ToResponse(result);
        return Created($"/api/rooms/{result.ListingId}", response);
    }

    [HttpPut("{listingId}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = ListingPhotoLimits.MaxBytesPerPhoto)]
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

        if (request.ReplaceGallery && request.PanoramaUrlsToRetain is { Count: > 0 })
        {
            throw new RequestValidationException("panoramaUrlsToRetain", "Do not send retained panorama images when replacing the gallery.");
        }

        if (request.ReplacePanoramas && request.PanoramaUrlsToRetain is { Count: > 0 })
        {
            throw new RequestValidationException("panoramaUrlsToRetain", "Do not send retained panorama images when replacing panoramas.");
        }

        IReadOnlyList<string>? retainedUrls = request.ReplaceGallery ? [] : request.ImageUrlsToRetain;
        IReadOnlyList<string>? retainedPanoramaUrls = request.ReplaceGallery || request.ReplacePanoramas
            ? []
            : request.PanoramaUrlsToRetain;
        var result = await _updateListing.ExecuteAsync(ownerId, listingId, ToCommand(request, retainedUrls, retainedPanoramaUrls), cancellationToken);
        return Ok(ToResponse(result));
    }

    [HttpPost("{listingId}/publish")]
    [ProducesResponseType(typeof(ListingWriteResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Publish(
        string listingId,
        [FromBody] PublishListingRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetLandlordId(out var ownerId)) return Unauthorized();
        if (_publishListing is null) return StatusCode(StatusCodes.Status503ServiceUnavailable);

        var result = await _publishListing.ExecuteAsync(ownerId, listingId, request?.CoverImageId, cancellationToken);
        return Ok(ToResponse(result));
    }

    [HttpPatch("{listingId}/cover")]
    [ProducesResponseType(typeof(ListingWriteResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> SelectCover(
        string listingId,
        [FromBody] SelectListingCoverRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetLandlordId(out var ownerId)) return Unauthorized();
        if (_selectCover is null) return StatusCode(StatusCodes.Status503ServiceUnavailable);

        var result = await _selectCover.ExecuteAsync(ownerId, listingId, request?.CoverImageId ?? string.Empty, cancellationToken);
        return Ok(ToResponse(result));
    }

    [HttpPost("{listingId}/unpublish")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Unpublish(string listingId, CancellationToken cancellationToken)
    {
        if (!TryGetLandlordId(out var ownerId)) return Unauthorized();
        await _unpublishListing.ExecuteAsync(ownerId, listingId, cancellationToken);
        return NoContent();
    }

    private ListingWriteRequest ToCommand(
        ListingFormRequest request,
        IReadOnlyList<string>? retainedUrls,
        IReadOnlyList<string>? retainedPanoramaUrls = null)
    {
        var photos = request.Photos.Select(file => new ListingImageUpload(
            file.OpenReadStream,
            file.FileName,
            file.ContentType,
            file.Length)).ToList();
        var panoramaPhotos = request.PanoramaPhotos.Select(file => new ListingImageUpload(
            file.OpenReadStream,
            file.FileName,
            file.ContentType,
            file.Length)).ToList();
        var idempotencyKey = Request.Headers.TryGetValue("Idempotency-Key", out var rawKey)
            ? rawKey.ToString().Trim()
            : null;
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
            request.CampusId)
        {
            AvailableRoomCount = ListingFormJsonParser.ParseOptionalInt(Request, "availableRoomCount", request.AvailableRoomCount),
            MaxOccupants = ListingFormJsonParser.ParseOptionalInt(Request, "maxOccupants", request.MaxOccupants),
            AvailableFrom = ListingFormJsonParser.ParseOptionalDate(Request, "availableFrom", request.AvailableFrom),
            ProvinceCode = ListingFormJsonParser.ParseOptionalText(Request, "provinceCode", request.ProvinceCode),
            WardCode = ListingFormJsonParser.ParseOptionalText(Request, "wardCode", request.WardCode),
            StreetAddress = ListingFormJsonParser.ParseOptionalText(Request, "streetAddress", request.StreetAddress),
            Fees = ListingFormJsonParser.ParseFees(Request, request.Fees),
            OtherFees = ListingFormJsonParser.ParseOtherFees(Request, request.OtherFees),
            ContactInformation = ListingFormJsonParser.ParseContactInformation(Request, request.ContactInformation),
            Amenities = ListingFormJsonParser.ParseAmenities(Request, request.Amenities),
            Facilities = ListingFormJsonParser.ParseFacilities(Request, request.Facilities),
            RentalRules = ListingFormJsonParser.ParseRentalRules(Request, request.RentalRules),
            PublishImmediately = ParseOptionalBoolean("publishImmediately", request.PublishImmediately),
            PanoramaPhotos = panoramaPhotos.Count > 0 ? panoramaPhotos : null,
            PanoramaUrlsToRetain = retainedPanoramaUrls,
            CoverImageId = string.IsNullOrWhiteSpace(request.CoverImageId) ? null : request.CoverImageId.Trim(),
            CoverPhotoIndex = ParseOptionalInt("coverPhotoIndex", request.CoverPhotoIndex),
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey
        };
    }

    private static bool? ParseOptionalBoolean(string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (bool.TryParse(value.Trim(), out var parsed)) return parsed;
        throw new RequestValidationException(field, $"{field} must be 'true' or 'false'.");
    }

    private static int? ParseOptionalInt(string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        throw new RequestValidationException(field, $"{field} must be an integer.");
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
        result.ListingId,
        result.ListingId,
        result.Status,
        result.ImageUrls,
        result.Location?.Latitude,
        result.Location?.Longitude,
        result.IsPublished,
        result.IsVerified,
        result.IsPubliclyVisible,
        result.CoverImageId,
        result.CoverImageUrl,
        result.Images);

    private bool TryGetLandlordId(out Guid ownerId)
    {
        var value = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
        return Guid.TryParse(value, out ownerId) && ownerId != Guid.Empty;
    }
}
