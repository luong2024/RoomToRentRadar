namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Common;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Merges tri-state room facilities and structured rental rules patches while enforcing invariants.
/// </summary>
internal static class RentalRulesMerger
{
    public static RoomFacilities? MergeFacilities(
        RoomFacilities? existing,
        ListingWriteRequest request,
        bool requireComplete,
        IDictionary<string, string[]> errors)
    {
        if (!request.Facilities.IsSpecified)
        {
            return existing;
        }

        if (request.Facilities.Value is null)
        {
            errors["facilities"] = ["facilities cannot be null."];
            return existing;
        }

        var patch = request.Facilities.Value;
        var washing = MergeRequired(existing?.WashingMachineType, patch.WashingMachineType, "washingMachineType", errors);
        var bathroom = MergeRequired(existing?.BathroomType, patch.BathroomType, "bathroomType", errors);
        var kitchen = MergeRequired(existing?.KitchenType, patch.KitchenType, "kitchenType", errors);
        var parking = MergeRequired(existing?.ParkingType, patch.ParkingType, "parkingType", errors);

        try
        {
            var merged = RoomFacilities.Create(washing, bathroom, kitchen, parking);
            if (requireComplete && !merged.IsComplete)
            {
                AddMissingIfUnset(merged.WashingMachineType, "washingMachineType", errors);
                AddMissingIfUnset(merged.BathroomType, "bathroomType", errors);
                AddMissingIfUnset(merged.KitchenType, "kitchenType", errors);
                AddMissingIfUnset(merged.ParkingType, "parkingType", errors);
            }

            return merged.HasAnyValue ? merged : null;
        }
        catch (ListingDomainException ex)
        {
            errors[ex.FieldName] = [ex.Message];
            return existing;
        }
    }

    public static RentalRules? MergeRules(
        RentalRules? existing,
        ListingWriteRequest request,
        bool requireCoreRules,
        IDictionary<string, string[]> errors)
    {
        if (!request.RentalRules.IsSpecified)
        {
            return existing;
        }

        if (request.RentalRules.Value is null)
        {
            errors["rentalRules"] = ["rentalRules cannot be null."];
            return existing;
        }

        var patch = request.RentalRules.Value;
        var accessHours = MergeRequired(existing?.AccessHoursType, patch.AccessHoursType, "accessHoursType", errors);
        var curfewTime = patch.CurfewTime.IsSpecified ? patch.CurfewTime.Value : existing?.CurfewTime;
        var livesWithLandlord = MergeRequired(existing?.LivesWithLandlord, patch.LivesWithLandlord, "livesWithLandlord", errors);
        var allowsPets = MergeRequired(existing?.AllowsPets, patch.AllowsPets, "allowsPets", errors);
        var allowsCooking = MergeRequired(existing?.AllowsCooking, patch.AllowsCooking, "allowsCooking", errors);
        var visitorPolicy = MergeRequired(existing?.VisitorPolicy, patch.VisitorPolicy, "visitorPolicy", errors);
        var visitorConditions = patch.VisitorConditions.IsSpecified ? patch.VisitorConditions.Value : existing?.VisitorConditions;
        var genderPreference = MergeRequired(existing?.TenantGenderPreference, patch.TenantGenderPreference, "tenantGenderPreference", errors);
        var minLease = MergeRequired(existing?.MinimumLeaseMonths, patch.MinimumLeaseMonths, "minimumLeaseMonths", errors);
        var paymentCycle = MergeRequired(existing?.PaymentCycleMonths, patch.PaymentCycleMonths, "paymentCycleMonths", errors);
        var hasContract = MergeRequired(existing?.HasRentalContract, patch.HasRentalContract, "hasRentalContract", errors);

        try
        {
            var merged = RentalRules.Create(
                accessHours,
                curfewTime,
                livesWithLandlord,
                allowsPets,
                allowsCooking,
                visitorPolicy,
                visitorConditions,
                genderPreference,
                minLease,
                paymentCycle,
                hasContract);

            if (requireCoreRules && !merged.HasAllCoreRules)
            {
                AddMissingIfUnset(merged.AccessHoursType, "accessHoursType", errors);
                AddMissingIfUnset(merged.LivesWithLandlord, "livesWithLandlord", errors);
                AddMissingIfUnset(merged.AllowsPets, "allowsPets", errors);
                AddMissingIfUnset(merged.AllowsCooking, "allowsCooking", errors);
                AddMissingIfUnset(merged.VisitorPolicy, "visitorPolicy", errors);
                AddMissingIfUnset(merged.TenantGenderPreference, "tenantGenderPreference", errors);
                AddMissingIfUnset(merged.MinimumLeaseMonths, "minimumLeaseMonths", errors);
                AddMissingIfUnset(merged.PaymentCycleMonths, "paymentCycleMonths", errors);
                AddMissingIfUnset(merged.HasRentalContract, "hasRentalContract", errors);
            }

            return merged.HasAnyValue ? merged : null;
        }
        catch (ListingDomainException ex)
        {
            errors[ex.FieldName] = [ex.Message];
            return existing;
        }
    }

    private static T? MergeRequired<T>(
        T? existing,
        OptionalField<T?> patch,
        string fieldName,
        IDictionary<string, string[]> errors) where T : struct
    {
        if (!patch.IsSpecified)
        {
            return existing;
        }

        if (!patch.Value.HasValue)
        {
            errors[fieldName] = [$"{fieldName} cannot be null."];
            return existing;
        }

        return patch.Value.Value;
    }

    private static void AddMissingIfUnset<T>(T? value, string fieldName, IDictionary<string, string[]> errors) where T : struct
    {
        if (!value.HasValue)
        {
            errors[fieldName] = [$"{fieldName} is required."];
        }
    }
}
