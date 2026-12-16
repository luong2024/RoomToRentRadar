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
                    PropertyContact = Contact("property"),
                    Buildings = new() { ["east"] = Contact("east"), ["revoked"] = Contact("old", authorized: false) }
                },
                ["p2"] = new()
                {
                    Buildings = new() { ["west"] = Contact("other-property") }
                }
            }
        };
        var directory = Directory(options);

        Assert.Multiple(() =>
        {
            Assert.That(directory.FindByRoomId("room-a")?.Contact?.ContactId, Is.EqualTo("east"));
            Assert.That(directory.FindByRoomId("room-a")?.Contact?.PhoneNumber, Is.EqualTo("+842812345678"));
            Assert.That(directory.FindByRoomId("room-b")?.Contact?.ContactId, Is.EqualTo("property"));
            Assert.That(directory.FindByRoomId("room-c")?.Contact, Is.Null);
            Assert.That(directory.FindByRoomId("room-d")?.Contact, Is.Null);
            Assert.That(directory.FindByRoomId("unknown-room"), Is.Null);
        });
    }

    [TestCase(null)]
    [TestCase("02812345678")]
    [TestCase("+04812345678")]
    [TestCase("+842812345678 ext 4")]
    public void FindByRoomId_DoesNotReturnAnInvalidRegisteredNumber(string? phone)
    {
        var contact = Contact("property");
        contact.PhoneNumber = phone;
        var directory = Directory(new()
        {
            Rooms = new() { ["room-a"] = new() { PropertyId = "p1" } },
            Properties = new() { ["p1"] = new() { PropertyContact = contact } }
        });

        Assert.That(directory.FindByRoomId("room-a")?.Contact, Is.Null);
    }

    private static ConfiguredRentalProviderContactDirectory Directory(RentalConfirmationRoutingOptions options)
    {
        var monitor = new Mock<IOptionsMonitor<RentalConfirmationRoutingOptions>>();
        monitor.SetupGet(source => source.CurrentValue).Returns(options);
        return new(monitor.Object);
    }

    private static RentalConfirmationRegisteredContact Contact(string id, bool authorized = true) =>
        new() { ContactId = id, PhoneNumber = "+842812345678", Authorized = authorized };
}
