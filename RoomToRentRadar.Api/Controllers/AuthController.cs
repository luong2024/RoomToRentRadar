using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Services.Auth;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// US17 / T17.1 — Đăng ký, đăng nhập và lấy thông tin tài khoản hiện tại kèm JWT + vai trò RBAC.
/// </summary>
[ApiController]
[Route("api/v1/auth")]
[Produces("application/json")]
public sealed class AuthController(IAuthService authService) : ControllerBase
{
    [HttpPost("register")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthResponseDto>> Register(
        [FromBody] RegisterRequestDto request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await authService.RegisterAsync(request, cancellationToken);
            return StatusCode(StatusCodes.Status201Created, result);
        }
        catch (AuthValidationException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest, title: "Đăng ký không hợp lệ");
        }
        catch (AuthConflictException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict, title: "Tài khoản đã tồn tại");
        }
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<AuthResponseDto>> Login(
        [FromBody] LoginRequestDto request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await authService.LoginAsync(request, cancellationToken);
            return Ok(result);
        }
        catch (AuthValidationException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest, title: "Thông tin đăng nhập không hợp lệ");
        }
        catch (AuthUnauthorizedException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status401Unauthorized, title: "Đăng nhập thất bại");
        }
        catch (AuthLockedOutException ex)
        {
            Response.Headers.RetryAfter = ((int)Math.Ceiling(ex.RetryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status429TooManyRequests, title: "Tạm khoá đăng nhập");
        }
    }

    [HttpGet("me")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthUserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AuthUserDto>> GetMe(CancellationToken cancellationToken = default)
    {
        // Hồ sơ chứa email/SĐT: chỉ trả về cho chủ JWT, không chấp nhận header X-User-Id (chống IDOR).
        var userId = ControllerIdentityHelper.IsJwtAuthenticated(this)
            ? ControllerIdentityHelper.GetExplicitUserId(this)
            : null;
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Problem(
                detail: "Vui lòng đăng nhập để xem thông tin tài khoản.",
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Chưa xác thực người dùng");
        }

        var user = await authService.GetCurrentUserAsync(userId.Trim(), cancellationToken);
        return user is null
            ? Problem(detail: "Không tìm thấy tài khoản tương ứng.", statusCode: StatusCodes.Status404NotFound, title: "Không tìm thấy tài khoản")
            : Ok(user);
    }
}
