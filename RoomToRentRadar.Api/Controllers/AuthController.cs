using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Inbound.UseCases.Auth;

namespace RoomToRentRadar.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly IRegisterUserUseCase _registerUserUseCase;
    private readonly IVerifyEmailUseCase _verifyEmailUseCase;
    private readonly IResendEmailVerificationUseCase _resendEmailVerificationUseCase;
    private readonly ILoginUserUseCase _loginUserUseCase;
    private readonly ILoginWithGoogleUseCase _loginWithGoogleUseCase;
    private readonly IRefreshTokenUseCase _refreshTokenUseCase;
    private readonly IRevokeTokenUseCase _revokeTokenUseCase;
    private readonly IGetCurrentUserProfileUseCase _getCurrentUserProfileUseCase;
    private readonly IApproveLandlordUseCase _approveLandlordUseCase;

    public AuthController(
        IRegisterUserUseCase registerUserUseCase,
        IVerifyEmailUseCase verifyEmailUseCase,
        IResendEmailVerificationUseCase resendEmailVerificationUseCase,
        ILoginUserUseCase loginUserUseCase,
        ILoginWithGoogleUseCase loginWithGoogleUseCase,
        IRefreshTokenUseCase refreshTokenUseCase,
        IRevokeTokenUseCase revokeTokenUseCase,
        IGetCurrentUserProfileUseCase getCurrentUserProfileUseCase,
        IApproveLandlordUseCase approveLandlordUseCase)
    {
        _registerUserUseCase = registerUserUseCase;
        _verifyEmailUseCase = verifyEmailUseCase;
        _resendEmailVerificationUseCase = resendEmailVerificationUseCase;
        _loginUserUseCase = loginUserUseCase;
        _loginWithGoogleUseCase = loginWithGoogleUseCase;
        _refreshTokenUseCase = refreshTokenUseCase;
        _revokeTokenUseCase = revokeTokenUseCase;
        _getCurrentUserProfileUseCase = getCurrentUserProfileUseCase;
        _approveLandlordUseCase = approveLandlordUseCase;
    }

    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-otp")]
    [ProducesResponseType(typeof(RegisterResultDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<RegisterResultDto>> Register(
        [FromBody] RegisterUserRequest request,
        CancellationToken ct)
    {
        var result = await _registerUserUseCase.ExecuteAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpPost("verify-email")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-otp")]
    [ProducesResponseType(typeof(AuthTokensDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<AuthTokensDto>> VerifyEmail(
        [FromBody] VerifyEmailRequest request,
        CancellationToken ct)
    {
        var result = await _verifyEmailUseCase.ExecuteAsync(request, ct);
        return Ok(result);
    }

    [HttpPost("resend-verification")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-otp")]
    [ProducesResponseType(typeof(ResendVerificationResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ResendVerificationResultDto>> ResendVerification(
        [FromBody] ResendEmailVerificationRequest request,
        CancellationToken ct)
    {
        var result = await _resendEmailVerificationUseCase.ExecuteAsync(request, ct);
        return Ok(result);
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthTokensDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AuthTokensDto>> Login(
        [FromBody] LoginRequest request,
        CancellationToken ct)
    {
        var result = await _loginUserUseCase.ExecuteAsync(request, ct);
        return Ok(result);
    }

    [HttpPost("google")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(GoogleLoginResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(GoogleLoginResultDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<GoogleLoginResultDto>> LoginWithGoogle(
        [FromBody] GoogleLoginRequest request,
        CancellationToken ct)
    {
        var result = await _loginWithGoogleUseCase.ExecuteAsync(request, ct);
        return result.IsNewlyRegistered
            ? CreatedAtAction(nameof(GetMe), new { }, result)
            : Ok(result);
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthTokensDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AuthTokensDto>> Refresh(
        [FromBody] RefreshTokenRequest request,
        CancellationToken ct)
    {
        var result = await _refreshTokenUseCase.ExecuteAsync(request, ct);
        return Ok(result);
    }

    [HttpPost("revoke")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Revoke(
        [FromBody] RevokeTokenRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _revokeTokenUseCase.ExecuteAsync(userId, request, ct);
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserProfileDto>> GetMe(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var profile = await _getCurrentUserProfileUseCase.ExecuteAsync(userId, ct);
        return Ok(profile);
    }

    [HttpPatch("admin/landlords/{userId}/approve")]
    [Authorize(Policy = AuthorizationPolicies.AdminPolicy)]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UserProfileDto>> ApproveLandlord(
        [FromRoute] string userId,
        CancellationToken ct)
    {
        var adminUserId = User.GetRequiredUserId();
        var profile = await _approveLandlordUseCase.ExecuteAsync(
            adminUserId,
            new ApproveLandlordRequest(userId),
            ct);
        return Ok(profile);
    }
}
