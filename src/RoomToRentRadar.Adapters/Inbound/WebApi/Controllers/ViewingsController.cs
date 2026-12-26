using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Inbound.WebApi.RateLimiting;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

[ApiController]
[EnableRateLimiting(RateLimitingPolicies.ViewingAppointments)]
[Produces("application/json")]
public sealed class ViewingsController : ControllerBase
{
    private readonly IRequestViewingUseCase _requestViewingUseCase;
    private readonly IGetTenantViewingsUseCase _getTenantViewingsUseCase;
    private readonly IGetLandlordViewingsUseCase _getLandlordViewingsUseCase;
    private readonly IConfirmViewingUseCase _confirmViewingUseCase;
    private readonly IDeclineViewingUseCase _declineViewingUseCase;
    private readonly ICancelViewingUseCase _cancelViewingUseCase;
    private readonly IGetViewingByIdUseCase _getViewingByIdUseCase;
    private readonly IGetRoomViewingSlotsUseCase _getRoomViewingSlotsUseCase;
    private readonly IGetLandlordViewingSummaryUseCase _getLandlordViewingSummaryUseCase;
    private readonly ICancelViewingByLandlordUseCase _cancelViewingByLandlordUseCase;

    public ViewingsController(
        IRequestViewingUseCase requestViewingUseCase,
        IGetTenantViewingsUseCase getTenantViewingsUseCase,
        IGetLandlordViewingsUseCase getLandlordViewingsUseCase,
        IConfirmViewingUseCase confirmViewingUseCase,
        IDeclineViewingUseCase declineViewingUseCase,
        ICancelViewingUseCase cancelViewingUseCase,
        IGetViewingByIdUseCase getViewingByIdUseCase,
        IGetRoomViewingSlotsUseCase getRoomViewingSlotsUseCase,
        IGetLandlordViewingSummaryUseCase getLandlordViewingSummaryUseCase,
        ICancelViewingByLandlordUseCase cancelViewingByLandlordUseCase)
    {
        _requestViewingUseCase = requestViewingUseCase ?? throw new ArgumentNullException(nameof(requestViewingUseCase));
        _getTenantViewingsUseCase = getTenantViewingsUseCase ?? throw new ArgumentNullException(nameof(getTenantViewingsUseCase));
        _getLandlordViewingsUseCase = getLandlordViewingsUseCase ?? throw new ArgumentNullException(nameof(getLandlordViewingsUseCase));
        _confirmViewingUseCase = confirmViewingUseCase ?? throw new ArgumentNullException(nameof(confirmViewingUseCase));
        _declineViewingUseCase = declineViewingUseCase ?? throw new ArgumentNullException(nameof(declineViewingUseCase));
        _cancelViewingUseCase = cancelViewingUseCase ?? throw new ArgumentNullException(nameof(cancelViewingUseCase));
        _getViewingByIdUseCase = getViewingByIdUseCase ?? throw new ArgumentNullException(nameof(getViewingByIdUseCase));
        _getRoomViewingSlotsUseCase = getRoomViewingSlotsUseCase ?? throw new ArgumentNullException(nameof(getRoomViewingSlotsUseCase));
        _getLandlordViewingSummaryUseCase = getLandlordViewingSummaryUseCase ?? throw new ArgumentNullException(nameof(getLandlordViewingSummaryUseCase));
        _cancelViewingByLandlordUseCase = cancelViewingByLandlordUseCase ?? throw new ArgumentNullException(nameof(cancelViewingByLandlordUseCase));
    }

    [HttpGet("api/v1/rooms/{roomId}/viewings/slots")]
    [Authorize]
    [ProducesResponseType(typeof(IReadOnlyList<ViewingSlotResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRoomSlots(
        string roomId,
        [FromQuery] DateOnly date,
        CancellationToken cancellationToken = default)
    {
        Guid? requesterId = null;
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value;
        if (Guid.TryParse(claim, out var parsedId) && parsedId != Guid.Empty)
        {
            requesterId = parsedId;
        }

        var slots = await _getRoomViewingSlotsUseCase.ExecuteAsync(
            new GetRoomViewingSlotsQuery(roomId, date, requesterId),
            cancellationToken);

        return Ok(slots.Select(s => new ViewingSlotResponse(s.StartUtc, s.EndUtc, s.IsAvailable)).ToList());
    }

    [HttpGet("api/v1/viewings/{id}")]
    [Authorize]
    [ProducesResponseType(typeof(ViewingAppointmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetViewingById(
        string id,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        var role = User.FindFirst(ClaimTypes.Role)?.Value ?? User.FindFirst("role")?.Value ?? string.Empty;
        var dto = await _getViewingByIdUseCase.ExecuteAsync(
            new GetViewingByIdQuery(userId, role, id),
            cancellationToken);

        return Ok(ViewingAppointmentResponse.FromDto(dto));
    }

    [HttpPost("api/v1/rooms/{roomId}/viewings")]
    [Authorize(Policy = AuthorizationPolicies.StudentOnly)]
    [ProducesResponseType(typeof(ViewingAppointmentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RequestViewing(
        string roomId,
        [FromBody] RequestViewingRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var tenantId, out var authError))
        {
            return authError!;
        }

        if (request is null)
        {
            throw new RequestValidationException("request", "Request body is required.");
        }

        var idempotencyKey = Request.Headers["Idempotency-Key"].FirstOrDefault();

        var dto = await _requestViewingUseCase.ExecuteAsync(
            new RequestViewingCommand(
                TenantId: tenantId,
                RoomId: roomId,
                ScheduledStartUtc: request.ScheduledStartUtc,
                Note: request.Note,
                IdempotencyKey: idempotencyKey),
            cancellationToken);

        var response = ViewingAppointmentResponse.FromDto(dto);
        return CreatedAtAction(nameof(GetViewingById), new { id = response.Id }, response);
    }

    [HttpGet("api/v1/tenant/viewings")]
    [Authorize(Policy = AuthorizationPolicies.StudentOnly)]
    [ProducesResponseType(typeof(PagedViewingAppointmentsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetTenantViewings(
        [FromQuery] ViewingAppointmentStatus? status = null,
        [FromQuery] string? roomId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetCurrentUserId(out var tenantId, out var authError))
        {
            return authError!;
        }

        var result = await _getTenantViewingsUseCase.ExecuteAsync(
            new GetViewingAppointmentsQuery(
                UserId: tenantId,
                Status: status,
                Page: page,
                PageSize: pageSize,
                RoomId: roomId),
            cancellationToken);

        return Ok(ToPagedResponse(result));
    }

    [HttpPost("api/v1/tenant/viewings/{id}/cancel")]
    [Authorize(Policy = AuthorizationPolicies.StudentOnly)]
    [ProducesResponseType(typeof(ViewingAppointmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelViewing(
        string id,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var tenantId, out var authError))
        {
            return authError!;
        }

        var dto = await _cancelViewingUseCase.ExecuteAsync(
            new CancelViewingCommand(TenantId: tenantId, AppointmentId: id),
            cancellationToken);

        return Ok(ViewingAppointmentResponse.FromDto(dto));
    }

    [HttpGet("api/v1/landlord/viewings/summary")]
    [Authorize(Policy = AuthorizationPolicies.LandlordOnly)]
    [ProducesResponseType(typeof(LandlordViewingSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetLandlordSummary(CancellationToken cancellationToken = default)
    {
        if (!TryGetCurrentUserId(out var landlordId, out var authError))
        {
            return authError!;
        }

        var summary = await _getLandlordViewingSummaryUseCase.ExecuteAsync(landlordId, cancellationToken);
        return Ok(new LandlordViewingSummaryResponse(
            summary.PendingCount,
            summary.ConfirmedTodayCount,
            summary.UpcomingCount));
    }

    [HttpGet("api/v1/landlord/viewings")]
    [Authorize(Policy = AuthorizationPolicies.LandlordOnly)]
    [ProducesResponseType(typeof(PagedViewingAppointmentsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetLandlordViewings(
        [FromQuery] ViewingAppointmentStatus? status = null,
        [FromQuery] string? roomId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetCurrentUserId(out var landlordId, out var authError))
        {
            return authError!;
        }

        var result = await _getLandlordViewingsUseCase.ExecuteAsync(
            new GetViewingAppointmentsQuery(
                UserId: landlordId,
                Status: status,
                Page: page,
                PageSize: pageSize,
                RoomId: roomId),
            cancellationToken);

        return Ok(ToPagedResponse(result));
    }

    [HttpPost("api/v1/landlord/viewings/{id}/confirm")]
    [Authorize(Policy = AuthorizationPolicies.LandlordOnly)]
    [ProducesResponseType(typeof(ViewingAppointmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ConfirmViewing(
        string id,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var landlordId, out var authError))
        {
            return authError!;
        }

        var dto = await _confirmViewingUseCase.ExecuteAsync(
            new ConfirmViewingCommand(LandlordId: landlordId, AppointmentId: id),
            cancellationToken);

        return Ok(ViewingAppointmentResponse.FromDto(dto));
    }

    [HttpPost("api/v1/landlord/viewings/{id}/decline")]
    [Authorize(Policy = AuthorizationPolicies.LandlordOnly)]
    [ProducesResponseType(typeof(ViewingAppointmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeclineViewing(
        string id,
        [FromBody] DeclineViewingRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var landlordId, out var authError))
        {
            return authError!;
        }

        var dto = await _declineViewingUseCase.ExecuteAsync(
            new DeclineViewingCommand(
                LandlordId: landlordId,
                AppointmentId: id,
                Reason: request?.Reason),
            cancellationToken);

        return Ok(ViewingAppointmentResponse.FromDto(dto));
    }

    [HttpPost("api/v1/landlord/viewings/{id}/cancel")]
    [Authorize(Policy = AuthorizationPolicies.LandlordOnly)]
    [ProducesResponseType(typeof(ViewingAppointmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelViewingByLandlord(
        string id,
        [FromBody] CancelViewingByLandlordRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var landlordId, out var authError))
        {
            return authError!;
        }

        if (request is null)
        {
            throw new RequestValidationException("request", "Request body is required.");
        }

        var dto = await _cancelViewingByLandlordUseCase.ExecuteAsync(
            new CancelViewingByLandlordCommand(
                LandlordId: landlordId,
                AppointmentId: id,
                Reason: request.Reason),
            cancellationToken);

        return Ok(ViewingAppointmentResponse.FromDto(dto));
    }

    private static PagedViewingAppointmentsResponse ToPagedResponse(PagedResult<ViewingAppointmentDto> result) =>
        new(
            Items: result.Items.Select(ViewingAppointmentResponse.FromDto).ToList(),
            Page: result.Page,
            PageSize: result.PageSize,
            TotalCount: result.TotalCount);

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
