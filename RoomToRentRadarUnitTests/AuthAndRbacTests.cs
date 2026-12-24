using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using RoomToRentRadar.Api.DependencyInjection;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services;
using RoomToRentRadar.Api.Services.Auth;
using RoomToRentRadar.Api.Services.HouseRules;
using RoomToRentRadar.Api.Services.Moderation;
using RoomToRentRadar.Api.Services.Notifications;
using RoomToRentRadar.Shared.Dtos;
using Xunit;

namespace RoomToRentRadarUnitTests;

public sealed class AuthAndRbacTests
{
    private static JwtOptions CreateTestJwtOptions() => new()
    {
        Issuer = "TestIssuer",
        Audience = "TestAudience",
        SigningKey = "ThisIsATestSigningKeyThatIsDefinitelyLongEnough123!",
        ExpirationHours = 2
    };

    private static ControllerContext CreateControllerContext(ClaimsPrincipal? user = null) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = user ?? new ClaimsPrincipal(new ClaimsIdentity())
        }
    };

    [Fact]
    public void JwtTokenService_CreateAndValidate_ReturnsExpectedClaims()
    {
        var jwt = new JwtTokenService(CreateTestJwtOptions());
        var account = new UserAccountDocument
        {
            Id = "usr-test-1",
            Email = "sv@tn.edu.vn",
            FullName = "Nguyễn SV",
            Role = UserRoles.Student
        };

        var (token, expiresAt) = jwt.CreateToken(account);
        expiresAt.Should().BeAfter(DateTimeOffset.UtcNow);

        var principal = jwt.ValidateToken(token);
        principal.Should().NotBeNull();
        principal!.Identity!.IsAuthenticated.Should().BeTrue();
        principal.FindFirstValue(ClaimTypes.NameIdentifier).Should().Be("usr-test-1");
        principal.FindFirstValue(ClaimTypes.Role).Should().Be(UserRoles.Student);
        principal.FindFirstValue("sub").Should().Be("usr-test-1");
    }

    [Fact]
    public void JwtTokenService_TamperedOrExpiredToken_ReturnsNull()
    {
        var options = CreateTestJwtOptions();
        var jwt = new JwtTokenService(options);
        var (token, _) = jwt.CreateToken(new UserAccountDocument
        {
            Id = "usr-1",
            Email = "a@b.com",
            FullName = "Test",
            Role = UserRoles.Landlord
        });

        // Tamper signature
        var tampered = token[..^2] + (token.EndsWith("aa", StringComparison.Ordinal) ? "bb" : "aa");
        jwt.ValidateToken(tampered).Should().BeNull();

        // Wrong issuer
        var otherIssuer = new JwtTokenService(new JwtOptions
        {
            Issuer = "OtherIssuer",
            Audience = options.Audience,
            SigningKey = options.SigningKey,
            ExpirationHours = 2
        });
        otherIssuer.ValidateToken(token).Should().BeNull();
    }

    [Fact]
    public async Task AuthController_RegisterLoginAndMe_EnforceValidationAndRoles()
    {
        var repo = new InMemoryUserAccountRepository();
        var jwt = new JwtTokenService(CreateTestJwtOptions());
        var service = new AuthService(repo, jwt);
        var controller = new AuthController(service) { ControllerContext = CreateControllerContext() };

        // Reject Moderator self-registration (400)
        var modReg = await controller.Register(new RegisterRequestDto
        {
            FullName = "Fake Mod",
            Email = "fakemod@tn.edu.vn",
            Password = "password123",
            Role = UserRoles.Moderator
        });
        (modReg.Result as ObjectResult)?.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        // Register Landlord (201)
        var landlordReg = await controller.Register(new RegisterRequestDto
        {
            FullName = "Chủ Trọ Mới",
            Email = "newlandlord@tn.edu.vn",
            Phone = "0988111222",
            Password = "password123",
            Role = UserRoles.Landlord
        });
        var created = landlordReg.Result.Should().BeOfType<ObjectResult>().Subject;
        created.StatusCode.Should().Be(StatusCodes.Status201Created);
        var authPayload = created.Value.Should().BeOfType<AuthResponseDto>().Subject;
        authPayload.User.Role.Should().Be(UserRoles.Landlord);

        // Duplicate email (409)
        var dupReg = await controller.Register(new RegisterRequestDto
        {
            FullName = "Duplicate",
            Email = "newlandlord@tn.edu.vn",
            Password = "password123",
            Role = UserRoles.Student
        });
        (dupReg.Result as ObjectResult)?.StatusCode.Should().Be(StatusCodes.Status409Conflict);

        // Wrong password (401)
        var badLogin = await controller.Login(new LoginRequestDto
        {
            Email = "newlandlord@tn.edu.vn",
            Password = "wrong"
        });
        (badLogin.Result as ObjectResult)?.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);

        // Valid demo Student login (200)
        var okLogin = await controller.Login(new LoginRequestDto
        {
            Email = "student@tn.edu.vn",
            Password = "123456"
        });
        var loginRes = okLogin.Result.Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<AuthResponseDto>().Subject;
        loginRes.User.Role.Should().Be(UserRoles.Student);

        // /me without auth (401)
        (await controller.GetMe()).Result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);

        // /me with valid JWT principal (200)
        var principal = jwt.ValidateToken(loginRes.AccessToken)!;
        controller.ControllerContext = CreateControllerContext(principal);
        var me = (await controller.GetMe()).Result.Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<AuthUserDto>().Subject;
        me.Email.Should().Be("student@tn.edu.vn");
    }

    [Fact]
    public async Task Rbac_StudentBlockedFromLandlordEndpoints_LandlordAllowed_ModeratorAllowedOnQueue()
    {
        var listingRepo = new InMemoryListingRepository();
        var auditRepo = new InMemoryModerationAuditRepository();
        var alertQueue = new InMemoryVerifiedListingAlertQueue();
        var moderationService = new ListingModerationService(listingRepo, auditRepo, alertQueue);
        var houseRulesService = new HouseRulesService(listingRepo, new InMemoryHouseRulesHistoryRepository(), TimeProvider.System);
        var jwt = new JwtTokenService(CreateTestJwtOptions());

        var studentPrincipal = jwt.ValidateToken(jwt.CreateToken(new UserAccountDocument
        {
            Id = "student-tn-01", Email = "student@tn.edu.vn", FullName = "SV", Role = UserRoles.Student
        }).Token)!;
        var landlordPrincipal = jwt.ValidateToken(jwt.CreateToken(new UserAccountDocument
        {
            Id = "usr-landlord-01", Email = "landlord@tn.edu.vn", FullName = "CT", Role = UserRoles.Landlord
        }).Token)!;
        var modPrincipal = jwt.ValidateToken(jwt.CreateToken(new UserAccountDocument
        {
            Id = "mod-tn-01", Email = "mod@tn.edu.vn", FullName = "MOD", Role = UserRoles.Moderator
        }).Token)!;

        // LandlordListingsController: Student -> 403, Landlord -> 200
        var landlordController = new LandlordListingsController(moderationService)
        {
            ControllerContext = CreateControllerContext(studentPrincipal)
        };
        (await landlordController.GetMyListings()).Result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        landlordController.ControllerContext = CreateControllerContext(landlordPrincipal);
        (await landlordController.GetMyListings()).Result.Should().BeOfType<OkObjectResult>();

        // HouseRulesController: Student -> 403
        var houseRulesController = new HouseRulesController(houseRulesService)
        {
            ControllerContext = CreateControllerContext(studentPrincipal)
        };
        var updateRes = await houseRulesController.UpdateHouseRules("room-2026-001", new UpdateHouseRulesRequestDto
        {
            QuietHours = "23:00 - 06:00",
            GuestPolicy = "Không qua đêm",
            CookingRules = "Được nấu ăn",
            ParkingRules = "Miễn phí"
        });
        updateRes.Result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        // ModerationController: Landlord -> 403, Moderator -> 200
        var modController = new ModerationController(moderationService)
        {
            ControllerContext = CreateControllerContext(landlordPrincipal)
        };
        (await modController.GetQueue()).Result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        modController.ControllerContext = CreateControllerContext(modPrincipal);
        (await modController.GetQueue()).Result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task ListingsController_GetById_MasksPhoneForGuest_ShowsPhoneForAuthenticatedJwt()
    {
        var repo = new InMemoryListingRepository();
        var listingService = new ListingService(repo);
        var detailService = new ListingDetailService(repo);
        var searchService = new ListingSearchService(repo);
        var jwt = new JwtTokenService(CreateTestJwtOptions());

        var controller = new ListingsController(listingService, detailService, searchService)
        {
            ControllerContext = CreateControllerContext()
        };

        var guestDto = (await controller.GetById("room-2026-001", CancellationToken.None))
            .Result.Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<ListingDetailDto>().Subject;
        guestDto.Landlord!.Phone.Should().Contain("***");

        var studentPrincipal = jwt.ValidateToken(jwt.CreateToken(new UserAccountDocument
        {
            Id = "student-tn-01", Email = "student@tn.edu.vn", FullName = "SV", Role = UserRoles.Student
        }).Token)!;
        controller.ControllerContext = CreateControllerContext(studentPrincipal);

        var authDto = (await controller.GetById("room-2026-001", CancellationToken.None))
            .Result.Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<ListingDetailDto>().Subject;
        authDto.Landlord!.Phone.Should().NotContain("***");
    }

    [Fact]
    public async Task Rbac_StudentJwtWithSpoofedModeratorHeader_IsForbidden()
    {
        var moderationService = new ListingModerationService(
            new InMemoryListingRepository(),
            new InMemoryModerationAuditRepository(),
            new InMemoryVerifiedListingAlertQueue());
        var jwt = new JwtTokenService(CreateTestJwtOptions());
        var studentPrincipal = jwt.ValidateToken(jwt.CreateToken(new UserAccountDocument
        {
            Id = "student-tn-01", Email = "student@tn.edu.vn", FullName = "SV", Role = UserRoles.Student
        }).Token)!;

        var context = CreateControllerContext(studentPrincipal);
        context.HttpContext.Request.Headers[ControllerIdentityHelper.UserRoleHeader] = UserRoles.Moderator;
        context.HttpContext.Request.Headers[ControllerIdentityHelper.UserIdHeader] = "mod-tn-01";

        var modController = new ModerationController(moderationService) { ControllerContext = context };
        (await modController.GetQueue()).Result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        var landlordController = new LandlordListingsController(moderationService) { ControllerContext = context };
        context.HttpContext.Request.Headers[ControllerIdentityHelper.UserRoleHeader] = UserRoles.Landlord;
        (await landlordController.GetMyListings()).Result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        ControllerIdentityHelper.GetExplicitUserId(modController).Should().Be("student-tn-01");
    }

    [Fact]
    public async Task AuthController_Me_IgnoresUserIdHeaderWithoutJwt()
    {
        var service = new AuthService(new InMemoryUserAccountRepository(), new JwtTokenService(CreateTestJwtOptions()));
        var context = CreateControllerContext();
        context.HttpContext.Request.Headers[ControllerIdentityHelper.UserIdHeader] = "student-tn-01";
        var controller = new AuthController(service) { ControllerContext = context };

        (await controller.GetMe()).Result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public void AddRadarAuth_OutsideDevelopment_RequiresSigningKey()
    {
        var emptyConfig = new ConfigurationBuilder().Build();

        var act = () => new ServiceCollection().AddRadarAuth(emptyConfig, new TestHostEnvironment(Environments.Production));
        act.Should().Throw<InvalidOperationException>().WithMessage("*Jwt__SigningKey*");

        var devAct = () => new ServiceCollection().AddRadarAuth(emptyConfig, new TestHostEnvironment(Environments.Development));
        devAct.Should().NotThrow();
    }

    [Fact]
    public async Task AddRadarAuth_OutsideDevelopment_DoesNotSeedDemoAccounts()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SigningKey"] = "Production-Signing-Key-For-Unit-Test-Only-0123456789"
            })
            .Build();

        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddRadarAuth(config, new TestHostEnvironment(Environments.Production))
            .BuildServiceProvider();

        var repo = provider.GetRequiredService<IUserAccountRepository>();
        (await repo.GetByEmailAsync("mod@tn.edu.vn")).Should().BeNull();
    }

    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "RoomToRentRadar.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
