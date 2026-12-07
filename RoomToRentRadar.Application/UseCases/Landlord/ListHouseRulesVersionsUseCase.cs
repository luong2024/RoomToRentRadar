using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Landlord;

/// <summary>
/// <c>operationId: listHouseRulesVersions</c> (US11 AC3, UC-34, BR-HR-02):
/// ownership-scoped load (anti-IDOR) returning all immutable house-rules versions, newest first.
/// </summary>
public sealed class ListHouseRulesVersionsUseCase : IListHouseRulesVersionsUseCase
{
    private readonly IRoomRepository _roomRepository;

    public ListHouseRulesVersionsUseCase(IRoomRepository roomRepository)
    {
        ArgumentNullException.ThrowIfNull(roomRepository);
        _roomRepository = roomRepository;
    }

    public async Task<IReadOnlyList<HouseRulesDto>> ExecuteAsync(
        string landlordId,
        string roomId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(landlordId))
        {
            throw new DomainValidationException("The landlord is required.");
        }

        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new DomainValidationException("Room id is required.");
        }

        var room = await _roomRepository
            .GetOwnedByIdAsync(roomId, landlordId, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(
                ProblemCodes.RoomNotFound,
                $"Room '{roomId}' was not found.");

        return room.HouseRuleHistory
            .OrderByDescending(v => v.VersionNumber)
            .Select(v => LandlordListingMapper.ToHouseRulesDto(v)!)
            .ToArray();
    }
}
