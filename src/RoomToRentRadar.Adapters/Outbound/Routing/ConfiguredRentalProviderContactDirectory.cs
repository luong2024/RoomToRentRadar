using Microsoft.Extensions.Options;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Outbound.Routing;

public sealed class ConfiguredRentalProviderContactDirectory(
    IOptionsMonitor<RentalConfirmationRoutingOptions> options) : IRentalProviderContactDirectory
{
    public RentalProviderRoute? FindByRoomId(string roomId)
    {
        var registry = options.CurrentValue;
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

        return new(room.PropertyId, room.BuildingId, room.UnitLabel, ToAuthorizedContact(contact));
    }

    private static RentalProviderContact? ToAuthorizedContact(RentalConfirmationRegisteredContact? contact)
    {
        if (contact is not { Authorized: true } || string.IsNullOrWhiteSpace(contact.ContactId))
            return null;

        var phone = contact.PhoneNumber?.Trim();
        // International format can represent both mobile and landline numbers.
        if (phone is null || phone.Length is < 3 or > 16 || phone[0] != '+' || phone[1] == '0' ||
            phone.Skip(1).Any(character => !char.IsAsciiDigit(character)))
            return null;

        return new(contact.ContactId, phone);
    }
}
