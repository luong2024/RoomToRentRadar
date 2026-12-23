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

        var isAdmin = string.Equals(command.ActorRole, UserRoleExtensions.AdminRoleName, StringComparison.OrdinalIgnoreCase);
        if (!isAdmin)
        {
            room.EnsureEditableByLandlord();
        }

        var parsedCurfewTime = ParseCurfewTime(command.CurfewTime);

        var utcNow = _timeProvider.GetUtcNow();

        var existing = await _houseRulesRepository.GetByRoomIdAsync(room.Id, cancellationToken);
        var baselineRentalRules = MergeRentalRulesBaseline(existing?.CurrentPolicy.ToRentalRules(), room.RentalRules);

        var (policy, modifiedMask) = BuildMergedPolicy(command, parsedCurfewTime, baselineRentalRules);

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
                var expectedRentalRules = policy.ToRentalRules();
                var isPartialSyncRetry =
                    command.ExpectedVersion.Value == existing.CurrentVersion - 1 &&
                    existing.CurrentPolicy.HasSameRules(policy) &&
                    !Equals(room.RentalRules, expectedRentalRules);

                if (!isPartialSyncRetry)
                {
                    throw new ConcurrencyConflictException(
                        $"House rules version conflict for room '{room.Id}'. Expected version {command.ExpectedVersion.Value}, current version is {existing.CurrentVersion}.");
                }

                await SyncRoomRentalRulesAsync(
                    room,
                    expectedRentalRules,
                    modifiedMask,
                    existing.CurrentVersion,
                    isAdmin,
                    cancellationToken);

                return existing.ToDto(room.LandlordId);
            }

            if (existing.CurrentPolicy.HasSameRules(policy))
            {
                var expectedRentalRules = policy.ToRentalRules();
                if (!Equals(room.RentalRules, expectedRentalRules))
                {
                    await SyncRoomRentalRulesAsync(
                        room,
                        expectedRentalRules,
                        modifiedMask,
                        existing.CurrentVersion,
                        isAdmin,
                        cancellationToken);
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
        if (!Equals(room.RentalRules, nextRentalRules))
        {
            await SyncRoomRentalRulesAsync(
                room,
                nextRentalRules,
                modifiedMask,
                updatedRules.CurrentVersion,
                isAdmin,
                cancellationToken);
        }

        return updatedRules.ToDto(room.LandlordId);
    }

    private static (HouseRulesPolicy Policy, RentalRuleFieldMask ModifiedMask) BuildMergedPolicy(
        UpdateHouseRulesCommand command,
        TimeOnly? parsedCurfewTime,
        RentalRules? baseline)
    {
        var modifiedMask = RentalRuleFieldMask.None;
        if (command.AccessHoursType.HasValue) modifiedMask |= RentalRuleFieldMask.AccessHoursType;
        if (parsedCurfewTime.HasValue) modifiedMask |= RentalRuleFieldMask.CurfewTime;
        if (command.LivesWithLandlord.HasValue) modifiedMask |= RentalRuleFieldMask.LivesWithLandlord;
        if (command.AllowsPets.HasValue) modifiedMask |= RentalRuleFieldMask.AllowsPets;
        if (command.AllowsCooking.HasValue) modifiedMask |= RentalRuleFieldMask.AllowsCooking;
        if (command.VisitorPolicy.HasValue) modifiedMask |= RentalRuleFieldMask.VisitorPolicy;
        if (!string.IsNullOrWhiteSpace(command.VisitorConditions)) modifiedMask |= RentalRuleFieldMask.VisitorConditions;
        if (command.TenantGenderPreference.HasValue) modifiedMask |= RentalRuleFieldMask.TenantGenderPreference;
        if (command.MinimumLeaseMonths.HasValue) modifiedMask |= RentalRuleFieldMask.MinimumLeaseMonths;
        if (command.PaymentCycleMonths.HasValue) modifiedMask |= RentalRuleFieldMask.PaymentCycleMonths;
        if (command.HasRentalContract.HasValue) modifiedMask |= RentalRuleFieldMask.HasRentalContract;

        var accessHoursType = command.AccessHoursType ?? baseline?.AccessHoursType;
        if (parsedCurfewTime.HasValue &&
            accessHoursType != AccessHoursType.Curfew &&
            command.AccessHoursType != AccessHoursType.Unrestricted)
        {
            throw new HouseRulesValidationException("CurfewTime requires AccessHoursType to be Curfew.");
        }

        TimeOnly? curfewTime;
        if (command.AccessHoursType == AccessHoursType.Unrestricted)
        {
            curfewTime = null;
            modifiedMask |= RentalRuleFieldMask.CurfewTime;
        }
        else if (command.AccessHoursType == AccessHoursType.Curfew && baseline?.AccessHoursType != AccessHoursType.Curfew)
        {
            // Switching into Curfew requires an explicit CurfewTime from the command.
            curfewTime = parsedCurfewTime;
        }
        else
        {
            curfewTime = parsedCurfewTime ?? baseline?.CurfewTime;
        }

        var visitorPolicy = command.VisitorPolicy ?? baseline?.VisitorPolicy;
        string? visitorConditions;
        if (command.VisitorPolicy is VisitorPolicy.Allowed or VisitorPolicy.NotAllowed)
        {
            visitorConditions = null;
            modifiedMask |= RentalRuleFieldMask.VisitorConditions;
        }
        else if (command.VisitorPolicy == VisitorPolicy.Conditional && baseline?.VisitorPolicy != VisitorPolicy.Conditional)
        {
            visitorConditions = command.VisitorConditions;
        }
        else
        {
            visitorConditions = !string.IsNullOrWhiteSpace(command.VisitorConditions)
                ? command.VisitorConditions
                : baseline?.VisitorConditions;
        }

        var policy = HouseRulesPolicy.Create(
            quietHours: command.QuietHours,
            guestPolicy: command.GuestPolicy,
            cookingRules: command.CookingRules,
            parkingRules: command.ParkingRules,
            additionalRules: command.AdditionalRules,
            accessHoursType: accessHoursType,
            curfewTime: curfewTime,
            livesWithLandlord: command.LivesWithLandlord ?? baseline?.LivesWithLandlord,
            allowsPets: command.AllowsPets ?? baseline?.AllowsPets,
            allowsCooking: command.AllowsCooking ?? baseline?.AllowsCooking,
            visitorPolicy: visitorPolicy,
            visitorConditions: visitorConditions,
            tenantGenderPreference: command.TenantGenderPreference ?? baseline?.TenantGenderPreference,
            minimumLeaseMonths: command.MinimumLeaseMonths ?? baseline?.MinimumLeaseMonths,
            paymentCycleMonths: command.PaymentCycleMonths ?? baseline?.PaymentCycleMonths,
            hasRentalContract: command.HasRentalContract ?? baseline?.HasRentalContract);

        return (policy, modifiedMask);
    }

    private static RentalRules? MergeRentalRulesBaseline(RentalRules? primary, RentalRules? fallback)
    {
        if (primary is null)
        {
            return fallback;
        }

        if (fallback is null)
        {
            return primary;
        }

        var accessHoursType = primary.AccessHoursType ?? fallback.AccessHoursType;
        var curfewTime = accessHoursType == AccessHoursType.Curfew
            ? primary.CurfewTime ?? fallback.CurfewTime
            : null;
        var visitorPolicy = primary.VisitorPolicy ?? fallback.VisitorPolicy;
        var visitorConditions = visitorPolicy == VisitorPolicy.Conditional
            ? primary.VisitorConditions ?? fallback.VisitorConditions
            : null;

        return RentalRules.Rehydrate(
            accessHoursType: accessHoursType,
            curfewTime: curfewTime,
            livesWithLandlord: primary.LivesWithLandlord ?? fallback.LivesWithLandlord,
            allowsPets: primary.AllowsPets ?? fallback.AllowsPets,
            allowsCooking: primary.AllowsCooking ?? fallback.AllowsCooking,
            visitorPolicy: visitorPolicy,
            visitorConditions: visitorConditions,
            tenantGenderPreference: primary.TenantGenderPreference ?? fallback.TenantGenderPreference,
            minimumLeaseMonths: primary.MinimumLeaseMonths ?? fallback.MinimumLeaseMonths,
            paymentCycleMonths: primary.PaymentCycleMonths ?? fallback.PaymentCycleMonths,
            hasRentalContract: primary.HasRentalContract ?? fallback.HasRentalContract);
    }

    private async Task SyncRoomRentalRulesAsync(
        Room initialRoom,
        RentalRules? nextRentalRules,
        RentalRuleFieldMask modifiedMask,
        int syncedHouseRulesVersion,
        bool isAdmin,
        CancellationToken cancellationToken)
    {
        var currentRoom = initialRoom;
        var targetRentalRules = nextRentalRules;
        var targetMask = modifiedMask;

        for (var attempt = 0; attempt < MaxRoomSyncAttempts; attempt++)
        {
            if (attempt > 0)
            {
                var latestRules = await _houseRulesRepository.GetByRoomIdAsync(initialRoom.Id, cancellationToken);
                if (latestRules is not null && latestRules.CurrentVersion > syncedHouseRulesVersion)
                {
                    // A newer HouseRules version is authoritative; sync Room to that latest policy instead of stale v(N-1).
                    targetRentalRules = latestRules.CurrentPolicy.ToRentalRules();
                    targetMask = RentalRuleFieldMask.All;
                    syncedHouseRulesVersion = latestRules.CurrentVersion;
                }

                var reloaded = await _roomRepository.GetByIdAsync(initialRoom.Id, cancellationToken);
                if (reloaded is null)
                {
                    return;
                }

                currentRoom = reloaded;
                if (!isAdmin)
                {
                    currentRoom.EnsureEditableByLandlord();
                }
            }

            if (Equals(currentRoom.RentalRules, targetRentalRules))
            {
                return;
            }

            currentRoom.UpdateRentalRules(targetRentalRules, targetMask);
            try
            {
                await _roomRepository.UpdateAsync(currentRoom, cancellationToken: cancellationToken);
                return;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxRoomSyncAttempts - 1)
            {
                // Room document was updated concurrently; reload latest ETag and latest HouseRules version before retrying.
            }
        }

        throw new ConcurrencyConflictException(
            $"Failed to synchronize Room '{initialRoom.Id}' with HouseRules version {syncedHouseRulesVersion} after {MaxRoomSyncAttempts} attempts.");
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
