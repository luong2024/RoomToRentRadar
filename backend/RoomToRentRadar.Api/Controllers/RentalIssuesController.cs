using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Infrastructure.Repositories.Reports;

namespace RoomToRentRadar.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/maps/rental-issues")]
public sealed class RentalIssuesController(IRentalIssueRepository issues) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Submit(SubmitRentalIssue request, CancellationToken cancellationToken)
    {
        if (!AuthController.TryGetUserId(User, out var userId)) return Unauthorized();
        var reason = request.Reason.Trim();
        if (reason.Length < 5) return BadRequest(new ErrorResponse("Nhập ít nhất 5 ký tự mô tả vấn đề."));
        var id = await issues.SubmitAsync(userId, request.RoomId, reason, cancellationToken);
        return id is null ? NotFound(new ErrorResponse("Không tìm thấy phòng đã xác thực.")) : NoContent();
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RentalIssueNotice>>> Mine(CancellationToken cancellationToken)
    {
        if (!AuthController.TryGetUserId(User, out var userId)) return Unauthorized();
        var reports = await issues.ListForUserAsync(userId, cancellationToken);
        return Ok(reports.Select(report => new RentalIssueNotice(
            report.Id, report.RoomId, report.Reason, report.Status, report.CreatedAt)).ToArray());
    }
}
