using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Landlord;

/// <summary>
/// <c>operationId: updateHouseRules</c> — creates a new immutable house-rules version for an owned room
/// (US11 AC3, UC-34, BR-HR-01..02).
/// </summary>
public interface IUpdateHouseRulesUseCase
{
    Task<HouseRulesDto> ExecuteAsync(UpdateHouseRulesCommand command, CancellationToken ct = default);
}
