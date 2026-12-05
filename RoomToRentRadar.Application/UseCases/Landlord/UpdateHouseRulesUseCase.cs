using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Landlord;

/// <summary>
/// <c>operationId: updateHouseRules</c> (US11 AC3, UC-34, BR-HR-01..02):
/// ownership-scoped load (anti-IDOR), appends an immutable house-rules version, and persists via
/// optimistic concurrency.
/// </summary>
public sealed class UpdateHouseRulesUseCase : IUpdateHouseRulesUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IClock _clock;

    public UpdateHouseRulesUseCase(IRoomRepository roomRepository, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(clock);
        _roomRepository = roomRepository;
        _clock = clock;
    }

    public async Task<HouseRulesDto> ExecuteAsync(UpdateHouseRulesCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.LandlordId))
        {
            throw new DomainValidationException("The landlord is required.");
        }

        if (string.IsNullOrWhiteSpace(command.RoomId))
        {
            throw new DomainValidationException("Room id is required.");
        }

        var rules = command.Rules
            ?? throw new DomainValidationException("House rules payload is required.");

        var room = await _roomRepository
            .GetOwnedByIdAsync(command.RoomId, command.LandlordId, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(
                ProblemCodes.RoomNotFound,
                $"Room '{command.RoomId}' was not found.");

        var version = room.AddHouseRuleVersion(
            guestPolicy: rules.GuestPolicy,
            cookingPolicy: rules.CookingPolicy,
            parkingAvailable: rules.ParkingAvailable,
            petsAllowed: rules.PetsAllowed,
            smokingAllowed: rules.SmokingAllowed,
            createdByUserId: command.LandlordId,
            quietHoursStart: rules.QuietHoursStart,
            quietHoursEnd: rules.QuietHoursEnd,
            curfewTime: rules.CurfewTime,
            guestPolicyNote: rules.GuestPolicyNote,
            parkingRules: rules.ParkingRules,
            otherRules: rules.OtherRules,
            utcNow: _clock.UtcNow);

        await _roomRepository.UpdateAsync(room, ct).ConfigureAwait(false);

        return LandlordListingMapper.ToHouseRulesDto(version)!;
    }
}
