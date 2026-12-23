namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Common;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Merges partial utility fee and custom additional fee patches while preserving untouched values.
/// </summary>
internal static class RentalFeesMerger
{
    public static (RentalFees? Fees, RentalFeeFieldMask ModifiedFields) Merge(
        RentalFees? existing,
        ListingWriteRequest request,
        IDictionary<string, string[]> errors)
    {
        if (!request.Fees.IsSpecified && !request.OtherFees.IsSpecified)
        {
            return (existing, RentalFeeFieldMask.None);
        }

        var electricity = existing?.ElectricityFee;
        var water = existing?.WaterFee;
        var garbage = existing?.GarbageFee;
        var internet = existing?.InternetFee;
        var parking = existing?.ParkingFee;
        var modifiedFields = RentalFeeFieldMask.None;

        if (request.Fees.IsSpecified)
        {
            if (request.Fees.Value is null)
            {
                electricity = null;
                water = null;
                garbage = null;
                internet = null;
                parking = null;
                modifiedFields |= RentalFeeFieldMask.AllUtilityFees;
            }
            else
            {
                var patch = request.Fees.Value;
                if (patch.ElectricityFee.IsSpecified) modifiedFields |= RentalFeeFieldMask.Electricity;
                if (patch.WaterFee.IsSpecified) modifiedFields |= RentalFeeFieldMask.Water;
                if (patch.GarbageFee.IsSpecified) modifiedFields |= RentalFeeFieldMask.Garbage;
                if (patch.InternetFee.IsSpecified) modifiedFields |= RentalFeeFieldMask.Internet;
                if (patch.ParkingFee.IsSpecified) modifiedFields |= RentalFeeFieldMask.Parking;

                electricity = MergeUtilityFee(electricity, patch.ElectricityFee, UtilityFeeKind.Electricity, "electricityFee", errors);
                water = MergeUtilityFee(water, patch.WaterFee, UtilityFeeKind.Water, "waterFee", errors);
                garbage = MergeUtilityFee(garbage, patch.GarbageFee, UtilityFeeKind.Garbage, "garbageFee", errors);
                internet = MergeUtilityFee(internet, patch.InternetFee, UtilityFeeKind.Internet, "internetFee", errors);
                parking = MergeUtilityFee(parking, patch.ParkingFee, UtilityFeeKind.Parking, "parkingFee", errors);
            }
        }

        IReadOnlyList<AdditionalFee> otherFees = existing?.OtherFees ?? [];
        if (request.OtherFees.IsSpecified)
        {
            modifiedFields |= RentalFeeFieldMask.OtherFees;
            otherFees = MergeOtherFees(request.OtherFees.Value, errors);
        }

        try
        {
            var merged = RentalFees.Create(electricity, water, garbage, internet, parking, otherFees);
            return (merged.IsEmpty ? null : merged, modifiedFields);
        }
        catch (ListingDomainException ex)
        {
            errors[ex.FieldName] = [ex.Message];
            return (existing, RentalFeeFieldMask.None);
        }
    }

    private static UtilityFee? MergeUtilityFee(
        UtilityFee? existing,
        OptionalField<UtilityFeeInput?> patch,
        UtilityFeeKind kind,
        string fieldName,
        IDictionary<string, string[]> errors)
    {
        if (!patch.IsSpecified)
        {
            return existing;
        }

        if (patch.Value is null)
        {
            return null;
        }

        try
        {
            return UtilityFee.Create(kind, patch.Value.Amount, patch.Value.BillingType, fieldName);
        }
        catch (ListingDomainException ex)
        {
            errors[ex.FieldName] = [ex.Message];
            return existing;
        }
    }

    private static IReadOnlyList<AdditionalFee> MergeOtherFees(
        IReadOnlyList<AdditionalFeeInput>? inputs,
        IDictionary<string, string[]> errors)
    {
        if (inputs is null || inputs.Count == 0)
        {
            return [];
        }

        var parsed = new List<AdditionalFee>(inputs.Count);
        foreach (var item in inputs)
        {
            if (item is null)
            {
                errors["otherFees"] = ["Other fees cannot contain null entries."];
                break;
            }

            try
            {
                parsed.Add(AdditionalFee.Create(item.Name, item.Amount, item.BillingType, "otherFees"));
            }
            catch (ListingDomainException ex)
            {
                errors[ex.FieldName] = [ex.Message];
                break;
            }
        }

        return parsed;
    }
}
