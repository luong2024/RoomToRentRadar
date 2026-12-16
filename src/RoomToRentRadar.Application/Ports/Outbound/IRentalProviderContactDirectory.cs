namespace RoomToRentRadar.Application.Ports.Outbound;

public sealed record RentalProviderContact(string ContactId, string PhoneNumber);

public sealed record RentalProviderRoute(
    string PropertyId, string? BuildingId, string? UnitLabel, RentalProviderContact? Contact);

public interface IRentalProviderContactDirectory
{
    RentalProviderRoute? FindByRoomId(string roomId);
}
