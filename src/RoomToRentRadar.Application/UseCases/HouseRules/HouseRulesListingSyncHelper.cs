using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.UseCases.HouseRules;

/// <summary>
/// Synchronizes Room.RentalRules / Facilities / HouseRules changes from listing create/update flows
/// into the versioned RoomHouseRules aggregate so both APIs share a single source of truth.
/// </summary>
internal static class HouseRulesListingSyncHelper
{
    private const int MaxSaveAttempts = 3;

    public static async Task SyncFromListingAsync(
        IHouseRulesRepository? houseRulesRepository,
        Room room,
        Guid actorUserId,
        string? changeNote,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken,
        IRoomRepository? roomRepository = null)
    {
        if (houseRulesRepository is null)
        {
            return;
        }

        var currentRoom = room;
        for (var attempt = 0; attempt < MaxSaveAttempts; attempt++)
        {
            if (roomRepository is not null && attempt > 0)
            {
                var latestRoom = await roomRepository.GetByIdAsync(currentRoom.Id, cancellationToken);
                if (latestRoom is not null)
                {
                    currentRoom = latestRoom;
                }
            }

            var existing = await houseRulesRepository.GetByRoomIdAsync(currentRoom.Id, cancellationToken);
            if (existing is null)
            {
                if (currentRoom.RentalRules is not { HasAnyValue: true } && currentRoom.HouseRules is not { Count: > 0 })
                {
                    return;
                }

                var initialPolicy = BuildPolicyFromRoom(currentRoom);
                var (createdRules, initialRevision) = RoomHouseRules.CreateInitial(
                    currentRoom.Id,
                    currentRoom.LandlordId,
                    initialPolicy,
                    actorUserId,
                    isAdmin: false,
                    changeNote ?? "Initial house rules",
                    utcNow);

                try
                {
                    await houseRulesRepository.SaveAsync(createdRules, initialRevision, cancellationToken);
                    return;
                }
                catch (ConcurrencyConflictException) when (attempt < MaxSaveAttempts - 1)
                {
                    continue;
                }
            }

            if (roomRepository is not null && attempt == 0)
            {
                var latestRoom = await roomRepository.GetByIdAsync(currentRoom.Id, cancellationToken);
                if (latestRoom is not null &&
                    !string.Equals(latestRoom.ConcurrencyToken, currentRoom.ConcurrencyToken, StringComparison.Ordinal))
                {
                    // Room was concurrently updated (e.g., by UpdateRoomHouseRulesUseCase); sync from the latest Room snapshot.
                    currentRoom = latestRoom;
                }
            }

            var nextPolicy = BuildPolicyFromRoom(currentRoom, existing.CurrentPolicy);
            if (existing.CurrentPolicy.HasSameRules(nextPolicy))
            {
                return;
            }

            var nextRevision = existing.UpdatePolicy(
                nextPolicy,
                currentRoom.LandlordId,
                actorUserId,
                isAdmin: false,
                changeNote ?? "Updated via listing",
                utcNow);

            try
            {
                await houseRulesRepository.SaveAsync(existing, nextRevision, cancellationToken);
                return;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxSaveAttempts - 1)
            {
                // Reload latest RoomHouseRules and Room if another write interleaved.
            }
        }
    }

    public static HouseRulesPolicy BuildPolicyFromRoom(Room room, HouseRulesPolicy? existingPolicy = null)
    {
        var rentalRules = MergeListingRentalRules(room.RentalRules, room.ModifiedRentalRuleFields, existingPolicy);

        var quietHours = HasMeaningfulText(existingPolicy?.QuietHours)
            ? existingPolicy!.QuietHours
            : "Not specified";

        var guestPolicy = ResolveGuestPolicyText(rentalRules, existingPolicy);
        var cookingRules = ResolveCookingRulesText(rentalRules, existingPolicy);
        var parkingRules = ResolveParkingRulesText(room.Facilities, existingPolicy);
        var additionalRules = existingPolicy is { AdditionalRules.Count: > 0 }
            ? existingPolicy.AdditionalRules
            : (room.HouseRules ?? [])
                .Where(static r => !string.IsNullOrWhiteSpace(r))
                .Select(static r => Truncate(r.Trim(), HouseRulesPolicy.MaxAdditionalRuleItemLength))
                .Take(HouseRulesPolicy.MaxAdditionalRulesCount)
                .ToList();

        return HouseRulesPolicy.Create(
            quietHours: quietHours,
            guestPolicy: guestPolicy,
            cookingRules: cookingRules,
            parkingRules: parkingRules,
            additionalRules: additionalRules,
            accessHoursType: rentalRules?.AccessHoursType,
            curfewTime: rentalRules?.CurfewTime,
            livesWithLandlord: rentalRules?.LivesWithLandlord,
            allowsPets: rentalRules?.AllowsPets,
            allowsCooking: rentalRules?.AllowsCooking,
            visitorPolicy: rentalRules?.VisitorPolicy,
            visitorConditions: rentalRules?.VisitorConditions,
            tenantGenderPreference: rentalRules?.TenantGenderPreference,
            minimumLeaseMonths: rentalRules?.MinimumLeaseMonths,
            paymentCycleMonths: rentalRules?.PaymentCycleMonths,
            hasRentalContract: rentalRules?.HasRentalContract);
    }

    private static RentalRules? MergeListingRentalRules(
        RentalRules? roomRules,
        RentalRuleFieldMask modifiedFields,
        HouseRulesPolicy? existingPolicy)
    {
        if (existingPolicy is null || modifiedFields == RentalRuleFieldMask.All)
        {
            return roomRules;
        }

        var baseRules = existingPolicy.ToRentalRules();
        if (modifiedFields == RentalRuleFieldMask.None)
        {
            // Listing update did not touch RentalRules; preserve existing HouseRules structured fields (or fallback to roomRules if legacy).
            return baseRules ?? roomRules;
        }

        var accessHoursType = modifiedFields.HasFlag(RentalRuleFieldMask.AccessHoursType)
            ? roomRules?.AccessHoursType
            : baseRules?.AccessHoursType ?? roomRules?.AccessHoursType;
        var curfewTime = accessHoursType == AccessHoursType.Curfew
            ? (modifiedFields.HasFlag(RentalRuleFieldMask.CurfewTime)
                ? roomRules?.CurfewTime
                : baseRules?.CurfewTime ?? roomRules?.CurfewTime)
            : null;
        var visitorPolicy = modifiedFields.HasFlag(RentalRuleFieldMask.VisitorPolicy)
            ? roomRules?.VisitorPolicy
            : baseRules?.VisitorPolicy ?? roomRules?.VisitorPolicy;
        var visitorConditions = visitorPolicy == VisitorPolicy.Conditional
            ? (modifiedFields.HasFlag(RentalRuleFieldMask.VisitorConditions)
                ? roomRules?.VisitorConditions
                : baseRules?.VisitorConditions ?? roomRules?.VisitorConditions)
            : null;

        return RentalRules.Rehydrate(
            accessHoursType: accessHoursType,
            curfewTime: curfewTime,
            livesWithLandlord: modifiedFields.HasFlag(RentalRuleFieldMask.LivesWithLandlord)
                ? roomRules?.LivesWithLandlord
                : baseRules?.LivesWithLandlord ?? roomRules?.LivesWithLandlord,
            allowsPets: modifiedFields.HasFlag(RentalRuleFieldMask.AllowsPets)
                ? roomRules?.AllowsPets
                : baseRules?.AllowsPets ?? roomRules?.AllowsPets,
            allowsCooking: modifiedFields.HasFlag(RentalRuleFieldMask.AllowsCooking)
                ? roomRules?.AllowsCooking
                : baseRules?.AllowsCooking ?? roomRules?.AllowsCooking,
            visitorPolicy: visitorPolicy,
            visitorConditions: visitorConditions,
            tenantGenderPreference: modifiedFields.HasFlag(RentalRuleFieldMask.TenantGenderPreference)
                ? roomRules?.TenantGenderPreference
                : baseRules?.TenantGenderPreference ?? roomRules?.TenantGenderPreference,
            minimumLeaseMonths: modifiedFields.HasFlag(RentalRuleFieldMask.MinimumLeaseMonths)
                ? roomRules?.MinimumLeaseMonths
                : baseRules?.MinimumLeaseMonths ?? roomRules?.MinimumLeaseMonths,
            paymentCycleMonths: modifiedFields.HasFlag(RentalRuleFieldMask.PaymentCycleMonths)
                ? roomRules?.PaymentCycleMonths
                : baseRules?.PaymentCycleMonths ?? roomRules?.PaymentCycleMonths,
            hasRentalContract: modifiedFields.HasFlag(RentalRuleFieldMask.HasRentalContract)
                ? roomRules?.HasRentalContract
                : baseRules?.HasRentalContract ?? roomRules?.HasRentalContract);
    }

    private static string ResolveGuestPolicyText(RentalRules? rentalRules, HouseRulesPolicy? existingPolicy)
    {
        if (existingPolicy is not null &&
            HasMeaningfulText(existingPolicy.GuestPolicy) &&
            existingPolicy.VisitorPolicy == rentalRules?.VisitorPolicy &&
            string.Equals(existingPolicy.VisitorConditions, rentalRules?.VisitorConditions, StringComparison.Ordinal))
        {
            return existingPolicy.GuestPolicy;
        }

        return rentalRules?.VisitorPolicy switch
        {
            VisitorPolicy.Allowed => "Visitors allowed",
            VisitorPolicy.NotAllowed => "No visitors allowed",
            VisitorPolicy.Conditional => !string.IsNullOrWhiteSpace(rentalRules.VisitorConditions)
                ? Truncate(rentalRules.VisitorConditions!.Trim(), HouseRulesPolicy.MaxRuleSectionLength)
                : "Conditional visitors",
            _ => HasMeaningfulText(existingPolicy?.GuestPolicy) ? existingPolicy!.GuestPolicy : "Not specified"
        };
    }

    private static string ResolveCookingRulesText(RentalRules? rentalRules, HouseRulesPolicy? existingPolicy)
    {
        if (existingPolicy is not null &&
            HasMeaningfulText(existingPolicy.CookingRules) &&
            existingPolicy.AllowsCooking == rentalRules?.AllowsCooking)
        {
            return existingPolicy.CookingRules;
        }

        return rentalRules?.AllowsCooking switch
        {
            true => "Cooking allowed",
            false => "No cooking",
            null => HasMeaningfulText(existingPolicy?.CookingRules) ? existingPolicy!.CookingRules : "Not specified"
        };
    }

    private static string ResolveParkingRulesText(RoomFacilities? facilities, HouseRulesPolicy? existingPolicy)
    {
        if (HasMeaningfulText(existingPolicy?.ParkingRules))
        {
            return existingPolicy!.ParkingRules;
        }

        return facilities?.ParkingType switch
        {
            FacilityAccessType.Private => "Private parking",
            FacilityAccessType.Shared => "Shared parking",
            FacilityAccessType.None => "No parking",
            _ => "Not specified"
        };
    }

    private static bool HasMeaningfulText(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        !string.Equals(value.Trim(), "Not specified", StringComparison.OrdinalIgnoreCase);

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
