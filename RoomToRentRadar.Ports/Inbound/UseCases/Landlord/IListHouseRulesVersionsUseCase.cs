using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Landlord;

/// <summary>
/// <c>operationId: listHouseRulesVersions</c> — lists all immutable house-rules versions of an owned room,
/// newest first (US11 AC3, UC-34, BR-HR-02).
/// </summary>
public interface IListHouseRulesVersionsUseCase
{
    Task<IReadOnlyList<HouseRulesDto>> ExecuteAsync(string landlordId, string roomId, CancellationToken ct = default);
}
