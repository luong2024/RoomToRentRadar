using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Services.HouseRules;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// US11 / T11.1 — Xem và cập nhật nội quy phòng trọ kèm version &amp; lịch sử.
/// </summary>
[ApiController]
[Route("api/v1/listings/{id}/house-rules")]
[Produces("application/json")]
public sealed class HouseRulesController(IHouseRulesService houseRulesService) : ControllerBase
{
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(HouseRulesResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<HouseRulesResponseDto>> GetHouseRules(
        string id,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await houseRulesService.GetByListingIdAsync(id, cancellationToken));
        }
        catch (HouseRulesValidationException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest, title: "Yêu cầu không hợp lệ");
        }
        catch (HouseRulesNotFoundException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status404NotFound, title: "Không tìm thấy phòng");
        }
    }

    [HttpPut]
    [AllowAnonymous]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(HouseRulesResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<HouseRulesResponseDto>> UpdateHouseRules(
        string id,
        [FromBody] UpdateHouseRulesRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (!ControllerIdentityHelper.TryResolveLandlord(this, out var landlordId, out var authError))
        {
            return authError!;
        }

        try
        {
            return Ok(await houseRulesService.UpdateHouseRulesAsync(id, landlordId, request, cancellationToken));
        }
        catch (HouseRulesValidationException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest, title: "Nội quy không hợp lệ");
        }
        catch (HouseRulesForbiddenException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status403Forbidden, title: "Không có quyền thao tác");
        }
        catch (HouseRulesNotFoundException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status404NotFound, title: "Không tìm thấy phòng");
        }
    }
}
