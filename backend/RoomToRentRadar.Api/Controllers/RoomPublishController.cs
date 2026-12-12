using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Data;
using RoomToRentRadar.Services;
using RoomListing = RoomToRentRadar.Models.RoomListing;

namespace RoomToRentRadar.Api.Controllers;

[ApiController]
[Route("api/rooms")]
[Authorize(Roles = $"{Constants.UserRoles.Landlord},{Constants.UserRoles.Admin}")]
public sealed class RoomPublishController(
    IMapRoomPublisher publisher, IRoomListingRepository rooms, UserRepository users, PhotoStorageOptions photoStorage)
    : ControllerBase
{
    private const long RequestLimit = PublishListingForm.MaxPhotos * PhotoGalleryLimits.MaxFileSizeBytes + 1024 * 1024;
    private static readonly string[] ListingLabels =
        ["Chung chủ", "Ở ghép", "Pass lại", "Qua trung gian", "Được nuôi thú cưng"];

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(RequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestLimit)]
    public Task<ActionResult<PublishRoomResponse>> Publish([FromForm] PublishListingForm form, CancellationToken cancellationToken) =>
        SaveAsync(0, form, cancellationToken);

    [HttpPut("{id:int}/publication")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(RequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestLimit)]
    public Task<ActionResult<PublishRoomResponse>> Edit(int id, [FromForm] PublishListingForm form, CancellationToken cancellationToken) =>
        SaveAsync(id, form, cancellationToken);

    private async Task<ActionResult<PublishRoomResponse>> SaveAsync(int id, PublishListingForm form, CancellationToken cancellationToken)
    {
        if (!AuthController.TryGetUserId(User, out var userId)) return Unauthorized();
        var user = await users.GetByIdAsync(userId);
        if (user is null) return Unauthorized();

        if (form.RequestId == Guid.Empty || form.Latitude is null || form.Longitude is null ||
            !double.IsFinite(form.Area) || !double.IsFinite(form.Latitude.Value) || !double.IsFinite(form.Longitude.Value) ||
            (form.Latitude.Value == 0 && form.Longitude.Value == 0))
            return BadRequest(new ErrorResponse("Hãy chọn vị trí phòng trên bản đồ."));

        if ((id == 0 || form.Photos.Count != 0) &&
            form.Photos.Count is < PublishListingForm.MinPhotos or > PublishListingForm.MaxPhotos)
            return BadRequest(new ErrorResponse($"Tin đăng cần từ {PublishListingForm.MinPhotos} đến {PublishListingForm.MaxPhotos} ảnh JPG hoặc PNG."));
        if (form.Labels.Any(label => !ListingLabels.Contains(label, StringComparer.Ordinal)))
            return BadRequest(new ErrorResponse("Nhãn phòng không hợp lệ."));

        if (id > 0)
        {
            if (string.IsNullOrWhiteSpace(form.Version)) return BadRequest(new ErrorResponse("Thiếu phiên bản tin đăng."));
            var existing = await rooms.GetByIdAsync(id);
            if (existing is null) return NotFound();
            if (existing.LandlordId != userId) return Forbid();
        }

        var photos = new List<ListingPhoto>(form.Photos.Count);
        foreach (var file in form.Photos)
        {
            if (file.Length is <= 0 or > PhotoGalleryLimits.MaxFileSizeBytes)
                return BadRequest(new ErrorResponse("Mỗi ảnh phải có dữ liệu và không vượt quá 10 MB."));
            await using var stream = file.OpenReadStream();
            var photo = await PhotoGalleryService.PrepareListingPhotoAsync(stream, cancellationToken);
            if (photo is null)
                return BadRequest(new ErrorResponse("Chỉ nhận ảnh JPG hoặc PNG từ 200 × 200 pixel."));
            if (photos.Any(existing => existing.Bytes.AsSpan().SequenceEqual(photo.Bytes)))
                return BadRequest(new ErrorResponse("Vui lòng chọn các ảnh khác nhau."));
            photos.Add(photo);
        }

        var amenities = (form.Amenities ?? string.Empty)
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Concat(form.Labels).Distinct(StringComparer.OrdinalIgnoreCase);
        var listing = new RoomListing
        {
            Id = id,
            Title = form.Title.Trim(), Description = form.Description?.Trim() ?? string.Empty,
            MonthlyRent = form.MonthlyRent, Deposit = form.Deposit ?? 0, Area = form.Area,
            RoomType = form.RoomType.Trim(), Address = form.Address.Trim(), Ward = form.Ward?.Trim() ?? string.Empty,
            Latitude = form.Latitude.Value, Longitude = form.Longitude.Value,
            DistanceToCampusKm = DistanceToCampus(form.Latitude.Value, form.Longitude.Value),
            AmenitiesCsv = string.Join(", ", amenities), LandlordId = user.Id,
            LandlordName = user.FullName, LandlordPhone = user.Phone
        };
        var details = new RoomPublicationDetails(form.Electricity?.Trim() ?? string.Empty, form.Water?.Trim() ?? string.Empty);
        var savedId = await publisher.PublishAsync(listing, details, photos, form.RequestId, form.Version, photoStorage, cancellationToken);
        if (savedId == 0) return Conflict(new ErrorResponse("Tin đã thay đổi hoặc thiếu ảnh. Hãy tải lại tin rồi thử lại."));

        var saved = await rooms.GetByIdAsync(savedId);
        var response = new PublishRoomResponse(savedId, saved?.Status ?? Constants.ListingStatuses.PendingReview);
        return id == 0 ? Created($"/api/rooms/{savedId}/publication", response) : Ok(response);
    }

    [HttpGet("my-listings")]
    public async Task<ActionResult<IReadOnlyList<ManagedRoomResponse>>> Mine(int pageIndex = 0, CancellationToken cancellationToken = default)
    {
        if (!AuthController.TryGetUserId(User, out var userId)) return Unauthorized();
        if (pageIndex < 0) return BadRequest();
        return Ok((await publisher.ListPublicationsAsync(userId, null, pageIndex, cancellationToken)).Select(ToManagedRoom).ToArray());
    }

    [HttpGet("moderation")]
    [Authorize(Roles = Constants.UserRoles.Admin)]
    public async Task<ActionResult<IReadOnlyList<ManagedRoomResponse>>> Moderation(int pageIndex = 0, CancellationToken cancellationToken = default)
    {
        if (pageIndex < 0) return BadRequest();
        var queue = await publisher.ListPublicationsAsync(null, Constants.ListingStatuses.PendingReview, pageIndex, cancellationToken);
        return Ok(queue.Select(ToManagedRoom).ToArray());
    }

    [HttpGet("{id:int}/publication")]
    public async Task<ActionResult<ManagedRoomResponse>> Read(int id, CancellationToken cancellationToken)
    {
        if (!AuthController.TryGetUserId(User, out var userId)) return Unauthorized();
        var publication = await publisher.ReadPublicationAsync(id, cancellationToken);
        if (publication is null) return NotFound();
        if (!User.IsInRole(Constants.UserRoles.Admin) && publication.Listing.LandlordId != userId) return Forbid();
        return Ok(ToManagedRoom(publication));
    }

    [HttpPatch("{id:int}/status")]
    public async Task<ActionResult<PublishRoomResponse>> UpdateStatus(
        int id, ChangeMapListingStatusRequest request, CancellationToken cancellationToken)
    {
        if (!AuthController.TryGetUserId(User, out var userId)) return Unauthorized();
        var room = await rooms.GetByIdAsync(id);
        if (room is null) return NotFound();
        var admin = User.IsInRole(Constants.UserRoles.Admin);
        var moderation = request.Status is Constants.ListingStatuses.Available
            or RoomListingRepository.RejectedMapStatus or RoomListingRepository.ChangesRequestedStatus;
        if ((moderation && !admin) || (!admin && room.LandlordId != userId))
            return Forbid();
        if (!moderation && request.Status is not (RoomListingRepository.RentedMapStatus or Constants.ListingStatuses.Unavailable))
            return BadRequest(new ErrorResponse("Trạng thái không hợp lệ."));
        var note = request.Note?.Trim() ?? string.Empty;
        if (request.Status is (RoomListingRepository.RejectedMapStatus or RoomListingRepository.ChangesRequestedStatus) && note.Length == 0)
            return BadRequest(new ErrorResponse("Cần nhập lý do để người đăng biết cách xử lý."));
        if (!await publisher.UpdatePublicStatusAsync(id, userId, admin, request.Status, request.Version, note, cancellationToken))
            return Conflict(new ErrorResponse("Tin đã thay đổi hoặc chưa đủ điều kiện. Hãy tải lại hàng chờ."));
        return Ok(new PublishRoomResponse(id, request.Status));
    }

    private static ManagedRoomResponse ToManagedRoom(RoomPublication publication)
    {
        var room = publication.Listing;
        var details = publication.Details;
        string[] photos;
        try { photos = JsonSerializer.Deserialize<string[]>(room.PhotosJson) ?? []; }
        catch (JsonException) { photos = []; }
        return new ManagedRoomResponse(room.Id, room.Title, room.Address, room.Ward, room.MonthlyRent, room.Deposit,
            room.Area, room.RoomType, room.Description, room.AmenitiesCsv, room.Latitude, room.Longitude,
            details.Electricity, details.Water, room.Status, room.UpdatedAt, details.ModerationNote, room.LandlordName, photos);
    }

    private static double DistanceToCampus(double latitude, double longitude)
    {
        const double radians = Math.PI / 180;
        var lat = Math.Sin((latitude - Constants.IctuLatitude) * radians / 2);
        var lng = Math.Sin((longitude - Constants.IctuLongitude) * radians / 2);
        var h = lat * lat + Math.Cos(latitude * radians) * Math.Cos(Constants.IctuLatitude * radians) * lng * lng;
        return 12742 * Math.Asin(Math.Sqrt(Math.Clamp(h, 0, 1)));
    }
}
