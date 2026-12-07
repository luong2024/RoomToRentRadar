using RoomToRentRadar.Ports.Contracts.Requests.Listings;

namespace RoomToRentRadar.Ports.Contracts.Requests.Landlord;

/// <summary>Command for <see cref="Inbound.UseCases.Landlord.IUpdateHouseRulesUseCase"/> (US11 AC3, BR-HR-01..02).</summary>
public sealed record UpdateHouseRulesCommand(
    string LandlordId,
    string RoomId,
    UpdateHouseRulesRequest Rules);
