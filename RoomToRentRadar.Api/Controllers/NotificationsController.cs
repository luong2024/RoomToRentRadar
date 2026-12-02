using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Services.Notifications;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// US07 / T07.2 — Danh sách thông báo đẩy đã gửi cho sinh viên từ tìm kiếm đã lưu.
/// </summary>
[ApiController]
[Route("api/v1/notifications")]
[Produces("application/json")]
public sealed class NotificationsController(IPushNotificationStore notificationStore) : ControllerBase
{
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<PushNotificationDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<PushNotificationDto>>> GetMine(
        CancellationToken cancellationToken = default)
    {
        if (!ControllerIdentityHelper.TryResolveUserId(this, out var userId, out var authError))
        {
            return authError!;
        }

        return Ok(await notificationStore.GetByUserAsync(userId, cancellationToken));
    }
}
