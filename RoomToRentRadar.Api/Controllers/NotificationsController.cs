using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;
using RoomToRentRadar.Ports.Inbound.UseCases.Notifications;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>Device push registration and in-app notification inbox (US07, BR-ALR-06, openapi.yaml).</summary>
[ApiController]
[Authorize]
[Route("api/me")]
public sealed class NotificationsController : ControllerBase
{
    private readonly IRegisterDeviceUseCase _registerDeviceUseCase;
    private readonly IUnregisterDeviceUseCase _unregisterDeviceUseCase;
    private readonly IListMyNotificationsUseCase _listMyNotificationsUseCase;
    private readonly IMarkNotificationsReadUseCase _markNotificationsReadUseCase;

    public NotificationsController(
        IRegisterDeviceUseCase registerDeviceUseCase,
        IUnregisterDeviceUseCase unregisterDeviceUseCase,
        IListMyNotificationsUseCase listMyNotificationsUseCase,
        IMarkNotificationsReadUseCase markNotificationsReadUseCase)
    {
        ArgumentNullException.ThrowIfNull(registerDeviceUseCase);
        ArgumentNullException.ThrowIfNull(unregisterDeviceUseCase);
        ArgumentNullException.ThrowIfNull(listMyNotificationsUseCase);
        ArgumentNullException.ThrowIfNull(markNotificationsReadUseCase);

        _registerDeviceUseCase = registerDeviceUseCase;
        _unregisterDeviceUseCase = unregisterDeviceUseCase;
        _listMyNotificationsUseCase = listMyNotificationsUseCase;
        _markNotificationsReadUseCase = markNotificationsReadUseCase;
    }

    [HttpPut("devices/{installationId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> RegisterDevice(
        string installationId,
        [FromBody] RegisterDeviceRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _registerDeviceUseCase.ExecuteAsync(userId, installationId, request, ct);
        return NoContent();
    }

    [HttpDelete("devices/{installationId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> UnregisterDevice(string installationId, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _unregisterDeviceUseCase.ExecuteAsync(userId, installationId, ct);
        return NoContent();
    }

    [HttpGet("notifications")]
    [ProducesResponseType(typeof(PagedNotifications), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedNotifications>> ListMyNotifications(
        [FromQuery] int? pageNumber,
        [FromQuery] int? pageSize,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var page = RoomToRentRadar.Api.Helpers.PagingHelper.ValidateOrThrow(pageNumber, pageSize);
        var result = await _listMyNotificationsUseCase.ExecuteAsync(userId, page.PageNumber, page.PageSize, ct);
        return Ok(result);
    }

    [HttpPost("notifications/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> MarkNotificationsRead(
        [FromBody] MarkNotificationsReadRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _markNotificationsReadUseCase.ExecuteAsync(userId, request, ct);
        return NoContent();
    }
}
