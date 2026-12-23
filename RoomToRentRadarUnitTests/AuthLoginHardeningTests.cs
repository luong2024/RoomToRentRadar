using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Auth;
using RoomToRentRadar.Shared.Dtos;
using Xunit;

namespace RoomToRentRadarUnitTests;

/// <summary>US17 / T17.1 — chống dò mật khẩu và lạm dụng endpoint đăng nhập.</summary>
public sealed class AuthLoginHardeningTests
{
    private sealed class MutableTimeProvider(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly JwtOptions JwtOptions = new()
    {
        Issuer = "TestIssuer",
        Audience = "TestAudience",
        SigningKey = "ThisIsATestSigningKeyThatIsDefinitelyLongEnough123!"
    };

    private static (AuthController Controller, MutableTimeProvider Clock) CreateController()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero));
        var service = new AuthService(
            new InMemoryUserAccountRepository(),
            new JwtTokenService(JwtOptions, clock),
            clock,
            new InMemoryLoginAttemptTracker(clock));
        var controller = new AuthController(service)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        return (controller, clock);
    }

    private static int? StatusOf(ActionResult<AuthResponseDto> result) => result.Result switch
    {
        ObjectResult o => o.StatusCode ?? StatusCodes.Status200OK,
        _ => null
    };

    [Fact]
    public async Task Login_FiveWrongPasswords_LocksAccountWith429AndRetryAfter()
    {
        var (controller, _) = CreateController();
        var wrong = new LoginRequestDto { Email = "student@tn.edu.vn", Password = "sai-mat-khau" };

        for (var i = 0; i < InMemoryLoginAttemptTracker.MaxFailedAttempts; i++)
        {
            StatusOf(await controller.Login(wrong)).Should().Be(StatusCodes.Status401Unauthorized);
        }

        // Kể cả mật khẩu đúng cũng bị chặn trong thời gian khoá.
        var locked = await controller.Login(new LoginRequestDto { Email = "STUDENT@tn.edu.vn", Password = "123456" });
        StatusOf(locked).Should().Be(StatusCodes.Status429TooManyRequests);
        controller.Response.Headers.RetryAfter.ToString().Should().Be("900");
    }

    [Fact]
    public async Task Login_AfterLockoutExpires_AllowsCorrectPasswordAndResetsCounter()
    {
        var (controller, clock) = CreateController();
        var wrong = new LoginRequestDto { Email = "student@tn.edu.vn", Password = "sai-mat-khau" };
        for (var i = 0; i < InMemoryLoginAttemptTracker.MaxFailedAttempts; i++)
        {
            await controller.Login(wrong);
        }

        clock.Now += InMemoryLoginAttemptTracker.LockoutDuration + TimeSpan.FromSeconds(1);

        StatusOf(await controller.Login(new LoginRequestDto { Email = "student@tn.edu.vn", Password = "123456" }))
            .Should().Be(StatusCodes.Status200OK);
        StatusOf(await controller.Login(wrong)).Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public async Task Login_UnknownEmail_IsCountedSoLockoutDoesNotRevealRegisteredEmails()
    {
        var (controller, _) = CreateController();
        var unknown = new LoginRequestDto { Email = "khongton@tai.vn", Password = "abcdef" };

        for (var i = 0; i < InMemoryLoginAttemptTracker.MaxFailedAttempts; i++)
        {
            StatusOf(await controller.Login(unknown)).Should().Be(StatusCodes.Status401Unauthorized);
        }

        StatusOf(await controller.Login(unknown)).Should().Be(StatusCodes.Status429TooManyRequests);
    }

    [Fact]
    public void PasswordHasher_VerifyAgainstDummy_AlwaysFailsForAnyPassword()
    {
        PasswordHasher.VerifyAgainstDummy("RoomToRentRadar-timing-dummy").Should().BeFalse();
        PasswordHasher.VerifyAgainstDummy("123456").Should().BeFalse();
        PasswordHasher.VerifyAgainstDummy(string.Empty).Should().BeFalse();
    }

    [Fact]
    public async Task LoginAndRegister_OversizedPassword_Rejected400BeforeHashing()
    {
        var (controller, _) = CreateController();
        var huge = new string('a', AuthService.MaxPasswordLength + 1);

        StatusOf(await controller.Login(new LoginRequestDto { Email = "student@tn.edu.vn", Password = huge }))
            .Should().Be(StatusCodes.Status400BadRequest);
        StatusOf(await controller.Register(new RegisterRequestDto
        {
            FullName = "Sinh Viên", Email = "moi@tn.edu.vn", Password = huge, Role = UserRoles.Student
        })).Should().Be(StatusCodes.Status400BadRequest);

        // Không bị tính là lần sai mật khẩu => tài khoản không bị khoá oan.
        StatusOf(await controller.Login(new LoginRequestDto { Email = "student@tn.edu.vn", Password = "123456" }))
            .Should().Be(StatusCodes.Status200OK);
    }
}
