using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Landlord deposit receipt listing (<c>operationId: listLandlordDepositReceipts</c>, UC-56, BR-PAY-15):
/// thin controller scoped to the authenticated landlord with no business rules.
/// </summary>
[ApiController]
[Route("api/landlord/payment-orders")]
[Authorize(Policy = AuthorizationPolicies.LandlordPolicy)]
[EnableRateLimiting("payments")]
public sealed class LandlordPaymentsController : ControllerBase
{
    private readonly IListLandlordDepositReceiptsUseCase _listLandlordDepositReceiptsUseCase;

    public LandlordPaymentsController(
        IListLandlordDepositReceiptsUseCase listLandlordDepositReceiptsUseCase)
    {
        ArgumentNullException.ThrowIfNull(listLandlordDepositReceiptsUseCase);
        _listLandlordDepositReceiptsUseCase = listLandlordDepositReceiptsUseCase;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<LandlordDepositReceiptDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<PagedResult<LandlordDepositReceiptDto>>> ListLandlordDepositReceipts(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var query = new ListLandlordDepositReceiptsQuery(
            User.GetRequiredUserId(),
            pageNumber,
            pageSize);
        var result = await _listLandlordDepositReceiptsUseCase.ExecuteAsync(query, ct);
        return Ok(result);
    }
}
