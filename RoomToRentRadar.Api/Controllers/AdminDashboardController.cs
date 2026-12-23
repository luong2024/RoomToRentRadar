using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Admin operational KPI dashboard endpoints (US21 AC1, BR-ADM-05,
/// <c>operationId: getAdminDashboardSummary</c>).
/// Enforces <see cref="AuthorizationPolicies.AdminPolicy"/>.
/// </summary>
[ApiController]
[Route("api/admin/dashboard")]
[Authorize(Policy = AuthorizationPolicies.AdminPolicy)]
public sealed class AdminDashboardController : ControllerBase
{
    private readonly IGetAdminDashboardSummaryUseCase _getSummaryUseCase;

    public AdminDashboardController(IGetAdminDashboardSummaryUseCase getSummaryUseCase)
    {
        ArgumentNullException.ThrowIfNull(getSummaryUseCase);
        _getSummaryUseCase = getSummaryUseCase;
    }

    [HttpGet("summary")]
    [ProducesResponseType(typeof(AdminDashboardSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AdminDashboardSummaryDto>> GetSummary(CancellationToken ct = default)
    {
        var summary = await _getSummaryUseCase.ExecuteAsync(ct);
        return Ok(summary);
    }
}
