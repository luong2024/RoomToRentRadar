using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Data;
using RoomToRentRadar.Models;
using RoomListing = RoomToRentRadar.Models.RoomListing;

namespace RoomToRentRadar.Api.Controllers
{
    /// <summary>
    /// US05 / T05.1 — "C" of the MVC Web API: GET /api/rooms/search.
    /// Public endpoint supporting combinable price, area, room type, keyword, and distance filters (AC1-AC4).
    /// </summary>
    [ApiController]
    [Route("api/rooms")]
    [Produces("application/json")]
    [AllowAnonymous]
    public sealed class RoomSearchController : ControllerBase
    {
        private static readonly string[] SupportedSorts =
        [
            RoomListingRepository.SortDistanceAsc,
            RoomListingRepository.SortPriceAsc,
            RoomListingRepository.SortPriceDesc,
        ];

        private readonly IRoomListingRepository _rooms;

        public RoomSearchController(IRoomListingRepository rooms)
        {
            _rooms = rooms;
        }

        /// <summary>
        /// GET /api/rooms/search?keyword=...&amp;minPrice=...&amp;maxPrice=...&amp;minArea=...&amp;maxArea=...&amp;roomType=...&amp;maxDistanceKm=...&amp;sortBy=DistanceAsc
        /// → 200 results | 400 invalid range or unknown sortBy (DistanceAsc, PriceAsc, PriceDesc).
        /// </summary>
        [HttpGet("search")]
        [ProducesResponseType<RoomSearchResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Search(
            [FromQuery] string? keyword = null,
            [FromQuery] decimal? minPrice = null,
            [FromQuery] decimal? maxPrice = null,
            [FromQuery] double? minArea = null,
            [FromQuery] double? maxArea = null,
            [FromQuery] string? roomType = null,
            [FromQuery] double? maxDistanceKm = null,
            [FromQuery] string sortBy = RoomListingRepository.SortDistanceAsc)
        {
            if (ValidateBounds(minPrice, maxPrice, minArea, maxArea, maxDistanceKm) is { } validationError)
            {
                return BadRequest(new ErrorResponse(validationError));
            }

            // Same rule as GET /api/rooms (T02.1): an unknown sort is a client error, not silently ignored.
            if (ResolveSort(sortBy) is not { } effectiveSort)
            {
                return BadRequest(new ErrorResponse($"sortBy không hợp lệ. Chỉ hỗ trợ: {string.Join(", ", SupportedSorts)}."));
            }

            var criteria = new RoomFilterCriteria
            {
                Keyword = string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim(),
                MinPrice = minPrice,
                MaxPrice = maxPrice,
                MinArea = minArea,
                MaxArea = maxArea,
                RoomType = string.IsNullOrWhiteSpace(roomType) ? null : roomType.Trim(),
                MaxDistanceKm = maxDistanceKm,
                SortBy = effectiveSort,
            };

            var matches = await _rooms.SearchAsync(criteria);
            var cards = matches.Select(ToCard).ToList();

            return Ok(new RoomSearchResponse(
                cards.Count,
                criteria.ActiveFilterCount,
                effectiveSort,
                criteria,
                cards));
        }

        private static string? ValidateBounds(
            decimal? minPrice,
            decimal? maxPrice,
            double? minArea,
            double? maxArea,
            double? maxDistanceKm)
        {
            if (minPrice < 0 || maxPrice < 0)
            {
                return "Khoảng giá thuê không được nhỏ hơn 0.";
            }

            if (minPrice.HasValue && maxPrice.HasValue && minPrice > maxPrice)
            {
                return "Giá tối thiểu không được lớn hơn giá tối đa.";
            }

            if (minArea < 0 || maxArea < 0)
            {
                return "Khoảng diện tích không được nhỏ hơn 0.";
            }

            if (minArea.HasValue && maxArea.HasValue && minArea > maxArea)
            {
                return "Diện tích tối thiểu không được lớn hơn diện tích tối đa.";
            }

            if (maxDistanceKm < 0)
            {
                return "Khoảng cách tối đa tới trường không được nhỏ hơn 0.";
            }

            return null;
        }

        /// <summary>Canonical sort name (case-insensitive match), DistanceAsc when empty, or null when unknown.</summary>
        private static string? ResolveSort(string? sortBy)
        {
            if (string.IsNullOrWhiteSpace(sortBy))
            {
                return RoomListingRepository.SortDistanceAsc;
            }

            return SupportedSorts.FirstOrDefault(s =>
                string.Equals(s, sortBy.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private static RoomCardResponse ToCard(RoomListing room) => new(
            room.Id,
            room.Title,
            room.MonthlyRent,
            room.Area,
            room.DistanceToCampusKm,
            room.IsVerified,
            room.ThumbnailUrl,
            room.RoomType,
            room.Address,
            room.Ward,
            room.WalkMinutes,
            room.BusMinutes,
            room.MotorbikeMinutes);
    }
}
