using Microsoft.Extensions.Options;
using Moq;
using RoomToRentRadar.Adapters.Outbound.Routing;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public sealed class ConfiguredRentalProviderContactDirectoryTests
{
    [Test]
    public void FindByRoomId_RespectsBuildingAndPropertyBoundaries()
    {
        var property = Guid.NewGuid();
        var east = Guid.NewGuid();
        var options = new RentalConfirmationRoutingOptions
        {
            Rooms = new()
            {
                ["room-a"] = new() { PropertyId = "p1", BuildingId = "east", UnitLabel = "101" },
                ["room-b"] = new() { PropertyId = "p1", BuildingId = "west", UnitLabel = "101" },
                ["room-c"] = new() { PropertyId = "p2", BuildingId = "east", UnitLabel = "101" },
                ["room-d"] = new() { PropertyId = "p1", BuildingId = "revoked", UnitLabel = "101" }
            },
            Properties = new()
            {
                ["p1"] = new()
                {
                    PropertyContact = new() { LandlordUserId = property, Authorized = true },
                    Buildings = new()
                    {
                        ["east"] = new() { LandlordUserId = east, Authorized = true },
                        ["revoked"] = new() { LandlordUserId = property, Authorized = false }
                    }
                },
                ["p2"] = new()
                {
                    Buildings = new() { ["west"] = new() { LandlordUserId = east, Authorized = true } }
                }
            }
        };
        var monitor = new Mock<IOptionsMonitor<RentalConfirmationRoutingOptions>>();
        monitor.SetupGet(source => source.CurrentValue).Returns(options);
        var directory = new ConfiguredRentalProviderContactDirectory(monitor.Object);

        Assert.Multiple(() =>
        {
            Assert.That(directory.FindByRoomId("room-a")?.LandlordUserId, Is.EqualTo(east));
            Assert.That(directory.FindByRoomId("room-b")?.LandlordUserId, Is.EqualTo(property));
            Assert.That(directory.FindByRoomId("room-c")?.LandlordUserId, Is.Null);
            Assert.That(directory.FindByRoomId("room-d")?.LandlordUserId, Is.Null);
            Assert.That(directory.FindByRoomId("unknown-room"), Is.Null);
            Assert.That(directory.FindRoomIds(east), Is.EqualTo(new[] { "room-a" }));
        });
    }
}
