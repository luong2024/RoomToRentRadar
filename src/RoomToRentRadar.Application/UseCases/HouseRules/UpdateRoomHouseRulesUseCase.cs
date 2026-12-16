using System.Globalization;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.UseCases.HouseRules;

public sealed class UpdateRoomHouseRulesUseCase : IUpdateRoomHouseRulesUseCase
{
    private static readonly string[] CurfewTimeFormats = ["HH:mm", "H:mm"];
    private const int MaxRoomSyncAttempts = 3;

    private readonly IRoomRepository _roomRepository;
    private readonly IHouseRulesRepository _houseRulesRepository;
    private readonly TimeProvider _timeProvider;

    public UpdateRoomHouseRulesUseCase(
        IRoomRepository roomRepository,
        IHouseRulesRepository houseRulesRepository,
        TimeProvider timeProvider)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _houseRulesRepository = houseRulesRepository ?? throw new ArgumentNullException(nameof(houseRulesRepository));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<RoomHouseRulesDto> ExecuteAsync(UpdateHouseRulesCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.RoomId))
        {
            throw new RequestValidationException("roomId", "Room ID is required.");
        }

        var trimmedRoomId = command.RoomId.Trim();
        var room = await _roomRepository.GetByIdAsync(trimmedRoomId, cancellationToken)
            ?? throw new NotFoundException($"Room '{trimmedRoomId}' was not found.");

        var parsedCurfewTime = ParseCurfewTime(command.CurfewTime);

        var policy = HouseRulesPolicy.Create(
            quietHours: command.QuietHours,
            guestPolicy: command.GuestPolicy,
            cookingRules: command.CookingRules,
            parkingRules: command.ParkingRules,
            additionalRules: command.AdditionalRules,
            accessHoursType: command.AccessHoursType,
            curfewTime: parsedCurfewTime,
            livesWithLandlord: command.LivesWithLandlord,
            allowsPets: command.AllowsPets,
            allowsCooking: command.AllowsCooking,
            visitorPolicy: command.VisitorPolicy,
            visitorConditions: command.VisitorConditions,
            tenantGenderPreference: command.TenantGenderPreference,
            minimumLeaseMonths: command.MinimumLeaseMonths,
            paymentCycleMonths: command.PaymentCycleMonths,
            hasRentalContract: command.HasRentalContract);

        var isAdmin = string.Equals(command.ActorRole, UserRoleExtensions.AdminRoleName, StringComparison.OrdinalIgnoreCase);
        var utcNow = _timeProvider.GetUtcNow();

        var existing = await _houseRulesRepository.GetByRoomIdAsync(room.Id, cancellationToken);

        RoomHouseRules updatedRules;
        HouseRulesRevision newRevision;

        if (existing is null)
        {
            if (command.ExpectedVersion is not null and not 0)
            {
                throw new ConcurrencyConflictException(
                    $"House rules version conflict for room '{room.Id}'. Expected version {command.ExpectedVersion.Value}, but no versioned rules exist yet.");
            }

            (updatedRules, newRevision) = RoomHouseRules.CreateInitial(
                room.Id,
                room.LandlordId,
                policy,
                command.ActorUserId,
                isAdmin,
                command.ChangeNote,
                utcNow);
        }
        else
        {
            existing.EnsureCanModify(room.LandlordId, command.ActorUserId, isAdmin);

            if (command.ExpectedVersion.HasValue && command.ExpectedVersion.Value != existing.CurrentVersion)
            {
                throw new ConcurrencyConflictException(
                    $"House rules version conflict for room '{room.Id}'. Expected version {command.ExpectedVersion.Value}, current version is {existing.CurrentVersion}.");
            }

            if (existing.CurrentPolicy.HasSameRules(policy))
            {
                if (policy.ToRentalRules() is { } expectedRentalRules && !Equals(room.RentalRules, expectedRentalRules))
                {
                    await SyncRoomRentalRulesAsync(room, expectedRentalRules, cancellationToken);
                }

                return existing.ToDto(room.LandlordId);
            }

            newRevision = existing.UpdatePolicy(
                policy,
                room.LandlordId,
                command.ActorUserId,
                isAdmin,
                command.ChangeNote,
                utcNow);
            updatedRules = existing;
        }

        await _houseRulesRepository.SaveAsync(updatedRules, newRevision, cancellationToken);

        var nextRentalRules = policy.ToRentalRules();
        if (nextRentalRules is not null)
        {
            await SyncRoomRentalRulesAsync(room, nextRentalRules, cancellationToken);
        }

        return updatedRules.ToDto(room.LandlordId);
    }

    private async Task SyncRoomRentalRulesAsync(
        Room initialRoom,
        RentalRules nextRentalRules,
        CancellationToken cancellationToken)
    {
        var currentRoom = initialRoom;
        for (var attempt = 0; attempt < MaxRoomSyncAttempts; attempt++)
        {
            if (attempt > 0)
            {
                var reloaded = await _roomRepository.GetByIdAsync(initialRoom.Id, cancellationToken);
                if (reloaded is null)
                {
                    return;
                }

                currentRoom = reloaded;
            }

            if (Equals(currentRoom.RentalRules, nextRentalRules))
            {
                return;
            }

            currentRoom.UpdateRentalRules(nextRentalRules);
            try
            {
                await _roomRepository.UpdateAsync(currentRoom, cancellationToken: cancellationToken);
                return;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxRoomSyncAttempts - 1)
            {
                // Room document was updated concurrently; reload latest ETag and re-apply RentalRules.
            }
        }
    }

    private static TimeOnly? ParseCurfewTime(string? rawCurfewTime)
    {
        if (string.IsNullOrWhiteSpace(rawCurfewTime))
        {
            return null;
        }

        if (TimeOnly.TryParseExact(
                rawCurfewTime.Trim(),
                CurfewTimeFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            return parsed;
        }

        throw new HouseRulesValidationException("CurfewTime must be in HH:mm format (e.g., 23:00).");
    }
}
