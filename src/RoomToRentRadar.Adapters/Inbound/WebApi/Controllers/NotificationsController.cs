using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

[ApiController]
[Route("api/v1/notifications")]
[Route("api/notifications")]
[Authorize(Policy = AuthorizationPolicies.AuthenticatedUser)]
[Produces("application/json")]
public sealed class NotificationsController : ControllerBase
{
    private readonly IGetPushDeviceOwnershipVersionUseCase _getDeviceOwnershipVersionUseCase;
    private readonly IRegisterPushDeviceUseCase _registerDeviceUseCase;
    private readonly IUnregisterPushDeviceUseCase _unregisterDeviceUseCase;
    private readonly IGetNotificationSettingsUseCase _getSettingsUseCase;
    private readonly IUpdateNotificationSettingsUseCase _updateSettingsUseCase;
    private readonly IGetMyAlertHistoryUseCase _getAlertHistoryUseCase;
    private readonly IDispatchListingAlertsUseCase _dispatchListingAlertsUseCase;

    public NotificationsController(
        IGetPushDeviceOwnershipVersionUseCase getDeviceOwnershipVersionUseCase,
        IRegisterPushDeviceUseCase registerDeviceUseCase,
        IUnregisterPushDeviceUseCase unregisterDeviceUseCase,
        IGetNotificationSettingsUseCase getSettingsUseCase,
        IUpdateNotificationSettingsUseCase updateSettingsUseCase,
        IGetMyAlertHistoryUseCase getAlertHistoryUseCase,
        IDispatchListingAlertsUseCase dispatchListingAlertsUseCase)
    {
        _getDeviceOwnershipVersionUseCase = getDeviceOwnershipVersionUseCase ?? throw new ArgumentNullException(nameof(getDeviceOwnershipVersionUseCase));
        _registerDeviceUseCase = registerDeviceUseCase ?? throw new ArgumentNullException(nameof(registerDeviceUseCase));
        _unregisterDeviceUseCase = unregisterDeviceUseCase ?? throw new ArgumentNullException(nameof(unregisterDeviceUseCase));
        _getSettingsUseCase = getSettingsUseCase ?? throw new ArgumentNullException(nameof(getSettingsUseCase));
        _updateSettingsUseCase = updateSettingsUseCase ?? throw new ArgumentNullException(nameof(updateSettingsUseCase));
        _getAlertHistoryUseCase = getAlertHistoryUseCase ?? throw new ArgumentNullException(nameof(getAlertHistoryUseCase));
        _dispatchListingAlertsUseCase = dispatchListingAlertsUseCase ?? throw new ArgumentNullException(nameof(dispatchListingAlertsUseCase));
    }

    [HttpGet("devices/version")]
    [ProducesResponseType(typeof(PushDeviceOwnershipVersionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetDeviceOwnershipVersion(
        [FromQuery] string? token,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            throw new RequestValidationException("token", "Query parameter 'token' is required.");
        }

        var result = await _getDeviceOwnershipVersionUseCase.ExecuteAsync(userId, token, cancellationToken);
        return Ok(result);
    }

    [HttpPost("devices")]
    [ProducesResponseType(typeof(PushDeviceDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RegisterDevice(
        [FromBody] RegisterPushDeviceRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        if (request is null)
        {
            throw new RequestValidationException("device", "Request body is required.");
        }

        var result = await _registerDeviceUseCase.ExecuteAsync(
            userId,
            new RegisterPushDeviceCommand(
                request.Token,
                request.Platform,
                request.DeviceName,
                request.ExpectedOwnershipVersion),
            cancellationToken);

        return Ok(result);
    }

    [HttpDelete("devices")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> UnregisterDevice(
        [FromQuery] string? token,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            throw new RequestValidationException("token", "Query parameter 'token' is required.");
        }

        await _unregisterDeviceUseCase.ExecuteAsync(userId, token, cancellationToken);
        return NoContent();
    }

    [HttpGet("settings")]
    [ProducesResponseType(typeof(UserNotificationSettingsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetSettings(CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        var result = await _getSettingsUseCase.ExecuteAsync(userId, cancellationToken);
        return Ok(result);
    }

    [HttpPut("settings")]
    [ProducesResponseType(typeof(UserNotificationSettingsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> UpdateSettings(
        [FromBody] UpdateNotificationSettingsRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        if (request is null)
        {
            throw new RequestValidationException("settings", "Request body is required.");
        }

        var result = await _updateSettingsUseCase.ExecuteAsync(
            userId,
            new UpdateNotificationSettingsCommand(request.PushEnabled),
            cancellationToken);

        return Ok(result);
    }

    [HttpGet("alerts")]
    [ProducesResponseType(typeof(AlertHistoryListResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetMyAlerts(
        [FromQuery] int maxItems = 50,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        var result = await _getAlertHistoryUseCase.ExecuteAsync(userId, maxItems, cancellationToken);
        return Ok(result);
    }

    [HttpPost("dispatch/{roomId}")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(typeof(DispatchListingAlertsResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DispatchListingAlerts(
        [FromRoute] string roomId,
        CancellationToken cancellationToken)
    {
        var result = await _dispatchListingAlertsUseCase.ExecuteByRoomIdAsync(roomId, cancellationToken);
        return Ok(result);
    }

    private bool TryGetCurrentUserId(out Guid userId, out IActionResult? failureResult)
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value;

        if (string.IsNullOrWhiteSpace(claim) || !Guid.TryParse(claim, out userId) || userId == Guid.Empty)
        {
            userId = Guid.Empty;
            failureResult = Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Unauthorized",
                Detail = "A valid user identifier (GUID) is missing or malformed in the security token.",
                Instance = HttpContext.Request.Path
            });
            return false;
        }

        failureResult = null;
        return true;
    }
}
