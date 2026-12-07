using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Api.Models;
using RoomListing = RoomToRentRadar.Models.RoomListing;

namespace RoomToRentRadar.Api.Controllers
{
    /// <summary>
    /// US09 / T09.2 — MVC Controller for Landlord listing creation, editing, and status management.
    /// Secured with JWT Bearer authentication; caller identity is read from JWT claims only.
    /// </summary>
    [ApiController]
    [Route("api/rooms")]
    [Produces("application/json")]
    public sealed class RoomPublishController : ControllerBase
    {
        private const int MinimumPhotosRequired = 3;

        private readonly IRoomListingRepository _rooms;
        private readonly ILogger<RoomPublishController> _logger;

        public RoomPublishController(IRoomListingRepository rooms, ILogger<RoomPublishController> logger)
        {
            _rooms = rooms;
            _logger = logger;
        }

        /// <summary>
        /// POST /api/rooms → 201 Created with Status = PendingReview, IsVerified = false (US09 AC1 &amp; AC2).
        /// </summary>
        [HttpPost]
        [Authorize(Roles = $"{Constants.UserRoles.Landlord},{Constants.UserRoles.Admin}")]
        [ProducesResponseType<PublishListingResponse>(StatusCodes.Status201Created)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> Create(PublishListingRequest request)
        {
            if (!AuthController.TryGetUserId(User, out var landlordId))
            {
                return Unauthorized(new ErrorResponse("Token không hợp lệ."));
            }

            var photos = NormalizePhotos(request.PhotoUrls);
            if (photos.Count < MinimumPhotosRequired)
            {
                return BadRequest(new ErrorResponse($"Tin đăng phải có ít nhất {MinimumPhotosRequired} ảnh phòng."));
            }

            var listing = new RoomListing
            {
                Title = request.Title.Trim(),
                Description = request.Description?.Trim() ?? string.Empty,
                MonthlyRent = request.MonthlyRent,
                Deposit = request.Deposit,
                Area = request.Area,
                RoomType = request.RoomType.Trim(),
                Address = request.Address.Trim(),
                Ward = string.IsNullOrWhiteSpace(request.Ward) ? "Quyết Thắng" : request.Ward.Trim(),
                Latitude = request.Latitude == 0 ? Constants.IctuLatitude : request.Latitude,
                Longitude = request.Longitude == 0 ? Constants.IctuLongitude : request.Longitude,
                AmenitiesCsv = request.AmenitiesCsv?.Trim() ?? string.Empty,
                ThumbnailUrl = photos[0],
                PhotosJson = JsonSerializer.Serialize(photos),
                Panorama360Url = request.Panorama360Url?.Trim() ?? string.Empty,
                LandlordId = landlordId,
                Status = Constants.ListingStatuses.PendingReview,
                IsVerified = false
            };

            var id = await _rooms.SaveListingAsync(listing);
            _logger.LogInformation("Landlord {LandlordId} created listing {RoomId} (PendingReview).", landlordId, id);

            var response = ToResponse(listing);
            return Created($"/api/rooms/{id}", response);
        }

        /// <summary>
        /// PUT /api/rooms/{id} → 200 OK (US09 AC3: Landlord can edit their own listing).
        /// </summary>
        [HttpPut("{id:int}")]
        [Authorize(Roles = $"{Constants.UserRoles.Landlord},{Constants.UserRoles.Admin}")]
        [ProducesResponseType<PublishListingResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Update(int id, PublishListingRequest request)
        {
            if (!AuthController.TryGetUserId(User, out var callerId))
            {
                return Unauthorized(new ErrorResponse("Token không hợp lệ."));
            }

            var existing = await _rooms.GetByIdAsync(id);
            if (existing is null)
            {
                return NotFound(new ErrorResponse("Không tìm thấy tin đăng."));
            }

            if (!IsAdmin(User) && existing.LandlordId != callerId)
            {
                return Forbid();
            }

            var photos = NormalizePhotos(request.PhotoUrls);
            if (photos.Count < MinimumPhotosRequired)
            {
                return BadRequest(new ErrorResponse($"Tin đăng phải có ít nhất {MinimumPhotosRequired} ảnh phòng."));
            }

            existing.Title = request.Title.Trim();
            existing.Description = request.Description?.Trim() ?? string.Empty;
            existing.MonthlyRent = request.MonthlyRent;
            existing.Deposit = request.Deposit;
            existing.Area = request.Area;
            existing.RoomType = request.RoomType.Trim();
            existing.Address = request.Address.Trim();
            if (!string.IsNullOrWhiteSpace(request.Ward))
            {
                existing.Ward = request.Ward.Trim();
            }
            if (request.Latitude != 0) existing.Latitude = request.Latitude;
            if (request.Longitude != 0) existing.Longitude = request.Longitude;
            existing.AmenitiesCsv = request.AmenitiesCsv?.Trim() ?? string.Empty;
            existing.ThumbnailUrl = photos[0];
            existing.PhotosJson = JsonSerializer.Serialize(photos);
            existing.Panorama360Url = request.Panorama360Url?.Trim() ?? string.Empty;

            await _rooms.SaveListingAsync(existing);
            return Ok(ToResponse(existing));
        }

        /// <summary>
        /// PATCH /api/rooms/{id}/status → 200 OK (US09 AC2 &amp; AC3: unpublish or Admin verification).
        /// </summary>
        [HttpPatch("{id:int}/status")]
        [Authorize(Roles = $"{Constants.UserRoles.Landlord},{Constants.UserRoles.Admin}")]
        [ProducesResponseType<PublishListingResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> UpdateStatus(int id, UpdateListingStatusRequest request)
        {
            if (!AuthController.TryGetUserId(User, out var callerId))
            {
                return Unauthorized(new ErrorResponse("Token không hợp lệ."));
            }

            var existing = await _rooms.GetByIdAsync(id);
            if (existing is null)
            {
                return NotFound(new ErrorResponse("Không tìm thấy tin đăng."));
            }

            var isAdmin = IsAdmin(User);
            if (!isAdmin && existing.LandlordId != callerId)
            {
                return Forbid();
            }

            // Landlords cannot self-verify or publish directly without Admin review.
            if (!isAdmin && request.IsVerified)
            {
                return Forbid();
            }

            var updated = await _rooms.UpdateStatusAsync(id, request.Status.Trim(), request.IsVerified);
            if (!updated)
            {
                return BadRequest(new ErrorResponse("Trạng thái không hợp lệ. Chỉ chấp nhận: Available, PendingReview, Unavailable."));
            }

            existing.Status = request.Status.Trim();
            existing.IsVerified = request.IsVerified;
            return Ok(ToResponse(existing));
        }

        private static bool IsAdmin(ClaimsPrincipal user) =>
            user.IsInRole(Constants.UserRoles.Admin);

        private static List<string> NormalizePhotos(List<string>? photoUrls) =>
            photoUrls?.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToList() ?? [];

        private static PublishListingResponse ToResponse(RoomListing listing) =>
            new(listing.Id, listing.Title, listing.Status, listing.IsVerified, listing.LandlordId, listing.UpdatedAt);
    }
}
