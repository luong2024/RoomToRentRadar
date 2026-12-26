using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Services.Places;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>US18 / T18.1 — địa điểm Thái Nguyên cho bản đồ OSM (MAUI gọi qua <c>IMapPlacesApiService</c>).</summary>
[ApiController]
[Route("api/v1/map/places")]
[Produces("application/json")]
public sealed class PlacesController(IMapPlacesService placesService) : ControllerBase
{
    /// <summary>GET /api/v1/map/places?category=market&amp;campusId=ictu-main</summary>
    /// <param name="category">Lọc theo loại: campus, supermarket, market, square. Bỏ trống để lấy cả 20 địa điểm.</param>
    /// <param name="campusId">Tính khoảng cách từ campus này tới từng địa điểm; POI gần nhất xếp trước.</param>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(MapPlacesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public ActionResult<MapPlacesResponse> Get([FromQuery] string? category, [FromQuery] string? campusId) =>
        Ok(placesService.GetPlaces(category, campusId));
}
