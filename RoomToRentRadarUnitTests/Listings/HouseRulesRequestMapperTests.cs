using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Services.Listings.Core;

namespace RoomToRentRadarUnitTests.Listings;

[TestFixture]
public sealed class HouseRulesRequestMapperTests
{
    [Test]
    public void Map_NullState_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => HouseRulesRequestMapper.Map(null!));
    }

    [Test]
    public void Map_ValidFormWithAllFields_MapsEveryContractField()
    {
        var state = new HouseRulesFormState
        {
            HasQuietHours = true,
            QuietHoursStart = new TimeSpan(22, 30, 0),
            QuietHoursEnd = new TimeSpan(6, 15, 0),
            HasCurfew = true,
            CurfewTime = new TimeSpan(23, 45, 0),
            GuestPolicy = GuestPolicy.DaytimeOnly,
            GuestPolicyNote = "No overnight guests",
            CookingPolicy = CookingPolicy.SharedKitchenOnly,
            ParkingAvailable = true,
            ParkingRules = "Max 1 motorbike per tenant",
            PetsAllowed = false,
            SmokingAllowed = false,
            OtherRules = "Keep hallway clean"
        };

        var request = HouseRulesRequestMapper.Map(state);

        Assert.That(request.QuietHoursStart, Is.EqualTo("22:30"));
        Assert.That(request.QuietHoursEnd, Is.EqualTo("06:15"));
        Assert.That(request.CurfewTime, Is.EqualTo("23:45"));
        Assert.That(request.GuestPolicy, Is.EqualTo(GuestPolicy.DaytimeOnly));
        Assert.That(request.GuestPolicyNote, Is.EqualTo("No overnight guests"));
        Assert.That(request.CookingPolicy, Is.EqualTo(CookingPolicy.SharedKitchenOnly));
        Assert.That(request.ParkingAvailable, Is.True);
        Assert.That(request.ParkingRules, Is.EqualTo("Max 1 motorbike per tenant"));
        Assert.That(request.PetsAllowed, Is.False);
        Assert.That(request.SmokingAllowed, Is.False);
        Assert.That(request.OtherRules, Is.EqualTo("Keep hallway clean"));
    }

    [Test]
    public void Map_QuietHoursAndCurfewDisabled_MapsTimeFieldsToNull()
    {
        var state = new HouseRulesFormState
        {
            HasQuietHours = false,
            HasCurfew = false,
            GuestPolicy = GuestPolicy.Allowed,
            CookingPolicy = CookingPolicy.Allowed
        };

        var request = HouseRulesRequestMapper.Map(state);

        Assert.That(request.QuietHoursStart, Is.Null);
        Assert.That(request.QuietHoursEnd, Is.Null);
        Assert.That(request.CurfewTime, Is.Null);
    }

    [Test]
    public void Map_TrimsStrings_AndEmptiesOptionalTextToNull()
    {
        var state = new HouseRulesFormState
        {
            GuestPolicyNote = "   Notify landlord   ",
            ParkingRules = "   ",
            OtherRules = "\t  \n"
        };

        var request = HouseRulesRequestMapper.Map(state);

        Assert.That(request.GuestPolicyNote, Is.EqualTo("Notify landlord"));
        Assert.That(request.ParkingRules, Is.Null);
        Assert.That(request.OtherRules, Is.Null);
    }

    [Test]
    public void Map_UnrecognizedEnum_ThrowsArgumentException()
    {
        var state = new HouseRulesFormState
        {
            GuestPolicy = (GuestPolicy)999
        };

        Assert.Throws<ArgumentException>(() => HouseRulesRequestMapper.Map(state));
    }

    [Test]
    public void LoadFrom_ExistingDto_PrefillsFormState()
    {
        var dto = new HouseRulesDto(
            QuietHoursStart: "22:00",
            QuietHoursEnd: "06:00",
            CurfewTime: "23:30",
            GuestPolicy: GuestPolicy.NotAllowed,
            GuestPolicyNote: "Gate locked",
            CookingPolicy: CookingPolicy.NotAllowed,
            ParkingAvailable: false,
            ParkingRules: "Street only",
            PetsAllowed: true,
            SmokingAllowed: true,
            OtherRules: "No loud music",
            VersionNumber: 3,
            UpdatedAtUtc: new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc));

        var state = new HouseRulesFormState();
        state.LoadFrom(dto);

        Assert.That(state.HasQuietHours, Is.True);
        Assert.That(state.QuietHoursStart, Is.EqualTo(new TimeSpan(22, 0, 0)));
        Assert.That(state.QuietHoursEnd, Is.EqualTo(new TimeSpan(6, 0, 0)));
        Assert.That(state.HasCurfew, Is.True);
        Assert.That(state.CurfewTime, Is.EqualTo(new TimeSpan(23, 30, 0)));
        Assert.That(state.GuestPolicy, Is.EqualTo(GuestPolicy.NotAllowed));
        Assert.That(state.GuestPolicyNote, Is.EqualTo("Gate locked"));
        Assert.That(state.CookingPolicy, Is.EqualTo(CookingPolicy.NotAllowed));
        Assert.That(state.ParkingAvailable, Is.False);
        Assert.That(state.ParkingRules, Is.EqualTo("Street only"));
        Assert.That(state.PetsAllowed, Is.True);
        Assert.That(state.SmokingAllowed, Is.True);
        Assert.That(state.OtherRules, Is.EqualTo("No loud music"));
    }

    [Test]
    public void RequestShape_OnlyWhitelistedContractProperties()
    {
        var expected = new[]
        {
            "QuietHoursStart", "QuietHoursEnd", "CurfewTime",
            "GuestPolicy", "GuestPolicyNote", "CookingPolicy",
            "ParkingAvailable", "ParkingRules", "PetsAllowed",
            "SmokingAllowed", "OtherRules"
        };

        var actual = typeof(UpdateHouseRulesRequest).GetProperties().Select(p => p.Name).ToArray();

        Assert.That(actual, Is.EquivalentTo(expected));
        Assert.That(actual, Does.Not.Contain("VersionNumber"));
        Assert.That(actual, Does.Not.Contain("UpdatedAtUtc"));
        Assert.That(actual, Does.Not.Contain("RoomId"));
    }
}
