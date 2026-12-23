using Microsoft.Extensions.Options;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Outbound.Routing;

public sealed class ConfiguredRentalProviderContactDirectory(
    IOptionsMonitor<RentalConfirmationRoutingOptions> options) : IRentalProviderContactDirectory
{
    public RentalProviderRoute? FindByRoomId(string roomId) => FindByRoomId(options.CurrentValue, roomId);

    public IReadOnlyList<string> FindRoomIds(Guid landlordUserId)
    {
        var registry = options.CurrentValue;
        return registry.Rooms.Keys
            .Where(roomId => FindByRoomId(registry, roomId)?.LandlordUserId == landlordUserId)
            .ToArray();
    }

    private static RentalProviderRoute? FindByRoomId(RentalConfirmationRoutingOptions registry, string roomId)
    {
        if (!registry.Rooms.TryGetValue(roomId, out var room) || string.IsNullOrWhiteSpace(room.PropertyId))
            return null;

        RentalConfirmationRegisteredContact? contact = null;
        if (registry.Properties.TryGetValue(room.PropertyId, out var property))
        {
            // A building entry overrides the property contact, including when its authorization is revoked.
            contact = room.BuildingId is { } buildingId && property.Buildings.TryGetValue(buildingId, out var building)
                ? building
                : property.PropertyContact;
        }

        var landlord = contact is { Authorized: true } && contact.LandlordUserId != Guid.Empty
            ? contact.LandlordUserId : (Guid?)null;
        return new(room.PropertyId, room.BuildingId, room.UnitLabel?.Trim(), landlord);
    }
}
