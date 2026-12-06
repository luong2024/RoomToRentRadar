using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// UC-34 / US11 AC3: <see cref="LandlordHouseRulesController"/> forwards authenticated landlord identity
/// (anti-IDOR) and enforces <see cref="AuthorizationPolicies.LandlordPolicy"/>.
/// </summary>
[TestFixture]
public class LandlordHouseRulesControllerTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);

    private IUpdateHouseRulesUseCase _updateUseCase = null!;
    private IListHouseRulesVersionsUseCase _listUseCase = null!;
    private LandlordHouseRulesController _controller = null!;

    [SetUp]
    public void SetUp()
    {
        _updateUseCase = Substitute.For<IUpdateHouseRulesUseCase>();
        _listUseCase = Substitute.For<IListHouseRulesVersionsUseCase>();
        _controller = new LandlordHouseRulesController(_updateUseCase, _listUseCase)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, "landlord-1")],
                        "Test"))
                }
            }
        };
    }

    [Test]
    public void Controller_RequiresLandlordPolicy()
    {
        var authorize = typeof(LandlordHouseRulesController).GetCustomAttribute<AuthorizeAttribute>();
        Assert.That(authorize, Is.Not.Null);
        Assert.That(authorize!.Policy, Is.EqualTo(AuthorizationPolicies.LandlordPolicy));
    }

    [Test]
    public async Task UpdateHouseRules_ForwardsCallerAndBody_Returns200Ok()
    {
        var request = new UpdateHouseRulesRequest(
            "22:00", "06:00", "23:00",
            GuestPolicy.DaytimeOnly, "Daytime only",
            CookingPolicy.SharedKitchenOnly,
            ParkingAvailable: true, "Basement",
            PetsAllowed: false, SmokingAllowed: false,
            OtherRules: "Keep quiet");
        var expected = new HouseRulesDto(
            "22:00", "06:00", "23:00",
            GuestPolicy.DaytimeOnly, "Daytime only",
            CookingPolicy.SharedKitchenOnly,
            ParkingAvailable: true, "Basement",
            PetsAllowed: false, SmokingAllowed: false,
            OtherRules: "Keep quiet",
            VersionNumber: 1,
            UpdatedAtUtc: FixedNow);

        UpdateHouseRulesCommand? captured = null;
        _updateUseCase.ExecuteAsync(
                Arg.Do<UpdateHouseRulesCommand>(c => captured = c),
                Arg.Any<CancellationToken>())
            .Returns(expected);

        var action = await _controller.UpdateHouseRules("room-1", request, CancellationToken.None);

        var ok = action.Result as OkObjectResult;
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.Not.Null);
            Assert.That(ok!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(ok.Value, Is.SameAs(expected));
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.LandlordId, Is.EqualTo("landlord-1"));
            Assert.That(captured.RoomId, Is.EqualTo("room-1"));
            Assert.That(captured.Rules, Is.SameAs(request));
        });
    }

    [Test]
    public async Task ListHouseRulesVersions_ForwardsCallerAndRoomId_Returns200Ok()
    {
        IReadOnlyList<HouseRulesDto> expected =
        [
            new HouseRulesDto(
                null, null, null,
                GuestPolicy.Allowed, null,
                CookingPolicy.Allowed,
                ParkingAvailable: true, null,
                PetsAllowed: false, SmokingAllowed: false, null,
                VersionNumber: 2, UpdatedAtUtc: FixedNow)
        ];

        _listUseCase.ExecuteAsync("landlord-1", "room-1", Arg.Any<CancellationToken>())
            .Returns(expected);

        var action = await _controller.ListHouseRulesVersions("room-1", CancellationToken.None);

        var ok = action.Result as OkObjectResult;
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.Not.Null);
            Assert.That(ok!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(ok.Value, Is.SameAs(expected));
        });
    }
}
