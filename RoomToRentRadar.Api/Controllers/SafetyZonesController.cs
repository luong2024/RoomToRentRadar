using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Services;
using RoomToRentRadar.Api.Services.Safety;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>US13 / T13.1 — vùng an ninh &amp; đánh giá khu vực (GeoJSON) cho heatmap 5 mức (MAUI T13.3).</summary>
[ApiController]
[Route("api/v1/map/safety-zones")]
[Produces("application/json")]
public sealed class SafetyZonesController(ISafetyZoneService safetyZoneService) : ControllerBase
{
    /// <summary>GET /api/v1/map/safety-zones?campusId=ictu-main&amp;tier=risk-high&amp;radiusKm=3</summary>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SafetyZoneCollectionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SafetyZoneCollectionDto>> GetZones(
        [FromQuery] string? campusId,
        [FromQuery] string? tier,
        [FromQuery] double? radiusKm,
        CancellationToken cancellationToken) =>
        Ok(await safetyZoneService.GetZonesAsync(campusId, tier, radiusKm, cancellationToken));

    /// <summary>GET /api/v1/map/safety-zones/legend — chú giải 5 mức màu.</summary>
    [HttpGet("legend")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<SafetyZoneTierInfo>), StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<SafetyZoneTierInfo>> GetLegend() => Ok(SafetyZoneTiers.Legend);

    /// <summary>GET /api/v1/map/safety-zones/lookup?lng=105.8066&amp;lat=21.585 — vùng chứa một điểm (vd. vị trí phòng).</summary>
    [HttpGet("lookup")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SafetyZoneFeatureDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SafetyZoneFeatureDto>> Lookup(
        [FromQuery] double? lng,
        [FromQuery] double? lat,
        [FromQuery] string? campusId,
        CancellationToken cancellationToken)
    {
        if (lng is null || lat is null)
        {
            throw RequestValidationException.For(lng is null ? "lng" : "lat", "Cần truyền đủ tọa độ lng và lat.");
        }

        var zone = await safetyZoneService.FindAtAsync(lng.Value, lat.Value, campusId, cancellationToken);
        return zone is null
            ? Problem(
                title: "Chưa có đánh giá khu vực",
                detail: "Vị trí này chưa thuộc vùng đánh giá an ninh nào.",
                statusCode: StatusCodes.Status404NotFound)
            : Ok(zone);
    }

    /// <summary>GET /api/v1/map/safety-zones/{zoneId} — ghi chú đánh giá của một vùng (US13 AC2).</summary>
    [HttpGet("{zoneId}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SafetyZoneFeatureDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SafetyZoneFeatureDto>> GetById(
        string zoneId,
        [FromQuery] string? campusId,
        CancellationToken cancellationToken)
    {
        var zone = await safetyZoneService.GetByIdAsync(zoneId, campusId, cancellationToken);
        return zone is null
            ? Problem(
                title: "Không tìm thấy vùng",
                detail: $"Không tìm thấy vùng an ninh '{zoneId}'.",
                statusCode: StatusCodes.Status404NotFound)
            : Ok(zone);
    }
}
