namespace RoomToRentRadar.Application.Ports.Outbound;

public sealed record RentalProviderRoute(
    string PropertyId, string? BuildingId, string? UnitLabel, Guid? LandlordUserId);

public interface IRentalProviderContactDirectory
{
    RentalProviderRoute? FindByRoomId(string roomId);
    IReadOnlyList<string> FindRoomIds(Guid landlordUserId);
}
