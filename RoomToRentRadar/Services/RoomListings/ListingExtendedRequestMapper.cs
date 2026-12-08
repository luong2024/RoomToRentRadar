using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.ViewModels.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Serializes extended listing form state into presence-aware multipart/form-data fields
/// matching backend ListingFormJsonParser and ListingFieldMerger semantics (T08.6).
/// Explicitly distinguishes omitted, explicit null, 0, false, and empty arrays [].
/// </summary>
public static class ListingExtendedRequestMapper
{
    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        WriteIndented = false
    };

    public static ListingExtendedMultipartPayload BuildCreatePayload(ListingExtendedFormState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);

        // 1. Availability
        if (!string.IsNullOrWhiteSpace(state.AvailableRoomCountText) &&
            ListingExtendedFormValidator.TryParseNonNegativeInt(state.AvailableRoomCountText, out var roomCount))
        {
            fields["availableRoomCount"] = roomCount.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(state.MaxOccupantsText) &&
            ListingExtendedFormValidator.TryParsePositiveInt(state.MaxOccupantsText, out var maxOccupants))
        {
            fields["maxOccupants"] = maxOccupants.ToString(CultureInfo.InvariantCulture);
        }

        if (state.HasAvailableFrom)
        {
            fields["availableFrom"] = DateOnly.FromDateTime(state.AvailableFromDate)
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        // 2. Administrative address
        if (state.IsStructuredAddressComplete)
        {
            fields["provinceCode"] = state.SelectedProvince!.Code;
            fields["wardCode"] = state.SelectedWard!.Code;
            fields["streetAddress"] = state.StreetAddress.Trim();
        }

        // 3. Utility fees
        var feesObj = BuildFullUtilityFeesJson(state);
        if (feesObj.Count > 0)
        {
            fields["fees"] = feesObj.ToJsonString(CompactJsonOptions);
        }

        // 4. Other fees
        if (state.OtherFees.Count > 0)
        {
            fields["otherFees"] = BuildOtherFeesJson(state.OtherFees).ToJsonString(CompactJsonOptions);
        }

        // 5. Contact info
        var contactObj = BuildFullContactJson(state);
        if (contactObj is not null)
        {
            fields["contactInformation"] = contactObj.ToJsonString(CompactJsonOptions);
        }

        // 6. Amenities
        var selectedAmenities = state.GetSelectedAmenityCodes();
        if (selectedAmenities.Count > 0 || state.HasUserModifiedAmenities)
        {
            var array = new JsonArray();
            foreach (var code in selectedAmenities)
            {
                array.Add(code);
            }

            fields["amenities"] = array.ToJsonString(CompactJsonOptions);
        }

        // 7. Facilities
        var facilitiesObj = BuildFullFacilitiesJson(state);
        if (facilitiesObj.Count > 0)
        {
            fields["facilities"] = facilitiesObj.ToJsonString(CompactJsonOptions);
        }

        // 8. Rental rules
        var rulesObj = BuildFullRentalRulesJson(state);
        if (rulesObj.Count > 0)
        {
            fields["rentalRules"] = rulesObj.ToJsonString(CompactJsonOptions);
        }

        return new ListingExtendedMultipartPayload(fields);
    }

    public static ListingExtendedMultipartPayload BuildUpdatePayload(ListingExtendedFormState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var original = state.OriginalSnapshot;
        if (original is null)
        {
            return BuildCreatePayload(state);
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var current = state.BuildCurrentSnapshot(original.SavedLocation);

        // 1. Availability (omit if unchanged; explicit "null" supported for availableFrom)
        if (current.AvailableRoomCount.HasValue && current.AvailableRoomCount != original.AvailableRoomCount)
        {
            fields["availableRoomCount"] = current.AvailableRoomCount.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (current.MaxOccupants.HasValue && current.MaxOccupants != original.MaxOccupants)
        {
            fields["maxOccupants"] = current.MaxOccupants.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (current.AvailableFrom != original.AvailableFrom)
        {
            fields["availableFrom"] = current.AvailableFrom.HasValue
                ? current.AvailableFrom.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : "null";
        }

        // 2. Administrative address (send all 3 only when structured address changed and is complete)
        var structuredChanged =
            !string.Equals(current.ProvinceCode, original.ProvinceCode, StringComparison.Ordinal) ||
            !string.Equals(current.WardCode, original.WardCode, StringComparison.Ordinal) ||
            !string.Equals(current.StreetAddress, original.StreetAddress, StringComparison.Ordinal);

        if (structuredChanged && state.IsStructuredAddressComplete)
        {
            fields["provinceCode"] = state.SelectedProvince!.Code;
            fields["wardCode"] = state.SelectedWard!.Code;
            fields["streetAddress"] = state.StreetAddress.Trim();
        }

        // 3. Utility fees patch (preserve untouched sibling fees; send null to clear an individual fee)
        var feesPatch = new JsonObject();
        AddUtilityFeePatchIfChanged(feesPatch, "electricityFee", original.ElectricityBillingType, original.ElectricityAmount, state.ElectricityFee);
        AddUtilityFeePatchIfChanged(feesPatch, "waterFee", original.WaterBillingType, original.WaterAmount, state.WaterFee);
        AddUtilityFeePatchIfChanged(feesPatch, "garbageFee", original.GarbageBillingType, original.GarbageAmount, state.GarbageFee);
        AddUtilityFeePatchIfChanged(feesPatch, "internetFee", original.InternetBillingType, original.InternetAmount, state.InternetFee);
        AddUtilityFeePatchIfChanged(feesPatch, "parkingFee", original.ParkingBillingType, original.ParkingAmount, state.ParkingFee);
        if (feesPatch.Count > 0)
        {
            fields["fees"] = feesPatch.ToJsonString(CompactJsonOptions);
        }

        // 4. Other fees (send [] when user removed all items; omit when untouched)
        if (state.HasUserModifiedOtherFees || !current.OtherFees.SequenceEqual(original.OtherFees))
        {
            fields["otherFees"] = BuildOtherFeesJson(state.OtherFees).ToJsonString(CompactJsonOptions);
        }

        // 5. Contact info patch (preserve untouched sibling properties; send contactZalo: null to clear)
        var contactPatch = BuildContactPatchJson(original, state);
        if (contactPatch is { Count: > 0 })
        {
            fields["contactInformation"] = contactPatch.ToJsonString(CompactJsonOptions);
        }

        // 6. Amenities (omit when untouched so legacy unknown codes on server are preserved; send [] when cleared)
        if (state.HasUserModifiedAmenities || !current.Amenities.SequenceEqual(original.Amenities))
        {
            var array = new JsonArray();
            foreach (var code in current.Amenities)
            {
                array.Add(code);
            }

            fields["amenities"] = array.ToJsonString(CompactJsonOptions);
        }

        // 7. Facilities patch (send only changed non-null fields to preserve siblings)
        var facilitiesPatch = new JsonObject();
        AddStringPropertyIfChangedAndNonNull(facilitiesPatch, "washingMachineType", original.WashingMachineType, current.WashingMachineType);
        AddStringPropertyIfChangedAndNonNull(facilitiesPatch, "bathroomType", original.BathroomType, current.BathroomType);
        AddStringPropertyIfChangedAndNonNull(facilitiesPatch, "kitchenType", original.KitchenType, current.KitchenType);
        AddStringPropertyIfChangedAndNonNull(facilitiesPatch, "parkingType", original.ParkingType, current.ParkingType);
        if (facilitiesPatch.Count > 0)
        {
            fields["facilities"] = facilitiesPatch.ToJsonString(CompactJsonOptions);
        }

        // 8. Rental rules patch (explicitly include false, 0, and null clears for conditional fields)
        var rulesPatch = BuildRentalRulesPatchJson(original, current);
        if (rulesPatch.Count > 0)
        {
            fields["rentalRules"] = rulesPatch.ToJsonString(CompactJsonOptions);
        }

        return new ListingExtendedMultipartPayload(fields);
    }

    private static JsonObject BuildFullUtilityFeesJson(ListingExtendedFormState state)
    {
        var obj = new JsonObject();
        AddUtilityFeeIfSpecified(obj, "electricityFee", state.ElectricityFee);
        AddUtilityFeeIfSpecified(obj, "waterFee", state.WaterFee);
        AddUtilityFeeIfSpecified(obj, "garbageFee", state.GarbageFee);
        AddUtilityFeeIfSpecified(obj, "internetFee", state.InternetFee);
        AddUtilityFeeIfSpecified(obj, "parkingFee", state.ParkingFee);
        return obj;
    }

    private static void AddUtilityFeeIfSpecified(JsonObject root, string key, UtilityFeeDraftItem item)
    {
        if (!item.IsSpecified)
        {
            return;
        }

        ListingExtendedFormValidator.ValidateUtilityFee(item, out var amount);
        root[key] = BuildUtilityFeeNode(item.BillingTypeCode, amount);
    }

    private static void AddUtilityFeePatchIfChanged(
        JsonObject root,
        string key,
        string? originalBillingType,
        decimal? originalAmount,
        UtilityFeeDraftItem current)
    {
        var currentBillingType = current.IsSpecified ? current.BillingTypeCode : null;
        ListingExtendedFormValidator.ValidateUtilityFee(current, out var currentAmount);

        if (string.Equals(originalBillingType, currentBillingType, StringComparison.Ordinal) &&
            originalAmount == currentAmount)
        {
            return;
        }

        root[key] = currentBillingType is null
            ? null
            : BuildUtilityFeeNode(currentBillingType, currentAmount);
    }

    private static JsonObject BuildUtilityFeeNode(string billingType, decimal? amount) => new()
    {
        ["amount"] = ListingFeeBillingOptions.RequiresAmount(billingType) && amount.HasValue
            ? JsonValue.Create(amount.Value)
            : null,
        ["billingType"] = billingType
    };

    private static JsonArray BuildOtherFeesJson(IEnumerable<AdditionalFeeDraftItem> items)
    {
        var array = new JsonArray();
        foreach (var item in items)
        {
            ListingExtendedFormValidator.ValidateAdditionalFee(item, out var amount);
            array.Add(new JsonObject
            {
                ["name"] = item.Name.Trim(),
                ["amount"] = ListingFeeBillingOptions.RequiresAmount(item.BillingTypeCode) && amount.HasValue
                    ? JsonValue.Create(amount.Value)
                    : null,
                ["billingType"] = item.BillingTypeCode
            });
        }

        return array;
    }

    private static JsonObject? BuildFullContactJson(ListingExtendedFormState state)
    {
        var hasAny =
            !string.IsNullOrWhiteSpace(state.ContactName) ||
            !string.IsNullOrWhiteSpace(state.ContactPhone) ||
            !string.IsNullOrWhiteSpace(state.ContactZalo) ||
            !string.IsNullOrWhiteSpace(state.LandlordType);

        if (!hasAny)
        {
            return null;
        }

        var obj = new JsonObject
        {
            ["contactName"] = state.ContactName.Trim(),
            ["contactPhone"] = ListingExtendedFormValidator.NormalizeVietnamPhone(state.ContactPhone) ?? state.ContactPhone.Trim(),
            ["landlordType"] = state.LandlordType
        };

        if (!string.IsNullOrWhiteSpace(state.ContactZalo))
        {
            obj["contactZalo"] = ListingExtendedFormValidator.NormalizeVietnamPhone(state.ContactZalo) ?? state.ContactZalo.Trim();
        }

        return obj;
    }

    private static JsonObject? BuildContactPatchJson(ListingExtendedSnapshot original, ListingExtendedFormState state)
    {
        var hadOriginalContact = !string.IsNullOrWhiteSpace(original.ContactPhone);
        if (!hadOriginalContact)
        {
            return BuildFullContactJson(state);
        }

        var patch = new JsonObject();
        var currentName = string.IsNullOrWhiteSpace(state.ContactName) ? null : state.ContactName.Trim();
        var currentPhone = string.IsNullOrWhiteSpace(state.ContactPhone)
            ? null
            : (ListingExtendedFormValidator.NormalizeVietnamPhone(state.ContactPhone) ?? state.ContactPhone.Trim());
        var originalPhone = ListingExtendedFormValidator.NormalizeVietnamPhone(original.ContactPhone) ?? original.ContactPhone;
        var currentZalo = string.IsNullOrWhiteSpace(state.ContactZalo)
            ? null
            : (ListingExtendedFormValidator.NormalizeVietnamPhone(state.ContactZalo) ?? state.ContactZalo.Trim());
        var originalZalo = ListingExtendedFormValidator.NormalizeVietnamPhone(original.ContactZalo) ?? original.ContactZalo;

        if (!string.Equals(currentName, original.ContactName, StringComparison.Ordinal) && currentName is not null)
        {
            patch["contactName"] = currentName;
        }

        if (!string.Equals(currentPhone, originalPhone, StringComparison.Ordinal) && currentPhone is not null)
        {
            patch["contactPhone"] = currentPhone;
        }

        if (!string.Equals(currentZalo, originalZalo, StringComparison.Ordinal))
        {
            patch["contactZalo"] = currentZalo; // null clears Zalo explicitly
        }

        if (!string.Equals(state.LandlordType, original.LandlordType, StringComparison.Ordinal) && state.LandlordType is not null)
        {
            patch["landlordType"] = state.LandlordType;
        }

        return patch;
    }

    private static JsonObject BuildFullFacilitiesJson(ListingExtendedFormState state)
    {
        var obj = new JsonObject();
        if (state.WashingMachineType is not null) obj["washingMachineType"] = state.WashingMachineType;
        if (state.BathroomType is not null) obj["bathroomType"] = state.BathroomType;
        if (state.KitchenType is not null) obj["kitchenType"] = state.KitchenType;
        if (state.ParkingType is not null) obj["parkingType"] = state.ParkingType;
        return obj;
    }

    private static JsonObject BuildFullRentalRulesJson(ListingExtendedFormState state)
    {
        var obj = new JsonObject();
        if (state.AccessHoursType is not null) obj["accessHoursType"] = state.AccessHoursType;
        if (state.AccessHoursType == "Curfew" && state.HasCurfewTime)
        {
            obj["curfewTime"] = TimeOnly.FromTimeSpan(state.CurfewTimeValue).ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }

        if (state.LivesWithLandlord.HasValue) obj["livesWithLandlord"] = state.LivesWithLandlord.Value;
        if (state.AllowsPets.HasValue) obj["allowsPets"] = state.AllowsPets.Value;
        if (state.AllowsCooking.HasValue) obj["allowsCooking"] = state.AllowsCooking.Value;
        if (state.VisitorPolicy is not null) obj["visitorPolicy"] = state.VisitorPolicy;
        if (state.VisitorPolicy == "Conditional" && !string.IsNullOrWhiteSpace(state.VisitorConditions))
        {
            obj["visitorConditions"] = state.VisitorConditions.Trim();
        }

        if (state.TenantGenderPreference is not null) obj["tenantGenderPreference"] = state.TenantGenderPreference;
        if (state.MinimumLeaseMonths.HasValue) obj["minimumLeaseMonths"] = state.MinimumLeaseMonths.Value;
        if (state.PaymentCycleMonths.HasValue) obj["paymentCycleMonths"] = state.PaymentCycleMonths.Value;
        if (state.HasRentalContract.HasValue) obj["hasRentalContract"] = state.HasRentalContract.Value;
        return obj;
    }

    private static JsonObject BuildRentalRulesPatchJson(ListingExtendedSnapshot original, ListingExtendedSnapshot current)
    {
        var patch = new JsonObject();

        AddStringPropertyIfChangedAndNonNull(patch, "accessHoursType", original.AccessHoursType, current.AccessHoursType);
        if (!string.Equals(original.CurfewTime, current.CurfewTime, StringComparison.Ordinal))
        {
            patch["curfewTime"] = current.CurfewTime; // null clears curfew time when switching to Unrestricted
        }

        AddBoolPropertyIfChangedAndNonNull(patch, "livesWithLandlord", original.LivesWithLandlord, current.LivesWithLandlord);
        AddBoolPropertyIfChangedAndNonNull(patch, "allowsPets", original.AllowsPets, current.AllowsPets);
        AddBoolPropertyIfChangedAndNonNull(patch, "allowsCooking", original.AllowsCooking, current.AllowsCooking);
        AddStringPropertyIfChangedAndNonNull(patch, "visitorPolicy", original.VisitorPolicy, current.VisitorPolicy);

        if (!string.Equals(original.VisitorConditions, current.VisitorConditions, StringComparison.Ordinal))
        {
            patch["visitorConditions"] = current.VisitorConditions; // null clears conditions when switching away from Conditional
        }

        AddStringPropertyIfChangedAndNonNull(patch, "tenantGenderPreference", original.TenantGenderPreference, current.TenantGenderPreference);
        AddIntPropertyIfChangedAndNonNull(patch, "minimumLeaseMonths", original.MinimumLeaseMonths, current.MinimumLeaseMonths);
        AddIntPropertyIfChangedAndNonNull(patch, "paymentCycleMonths", original.PaymentCycleMonths, current.PaymentCycleMonths);
        AddBoolPropertyIfChangedAndNonNull(patch, "hasRentalContract", original.HasRentalContract, current.HasRentalContract);

        return patch;
    }

    private static void AddStringPropertyIfChangedAndNonNull(JsonObject obj, string key, string? original, string? current)
    {
        if (!string.Equals(original, current, StringComparison.Ordinal) && current is not null)
        {
            obj[key] = current;
        }
    }

    private static void AddBoolPropertyIfChangedAndNonNull(JsonObject obj, string key, bool? original, bool? current)
    {
        if (original != current && current.HasValue)
        {
            obj[key] = current.Value;
        }
    }

    private static void AddIntPropertyIfChangedAndNonNull(JsonObject obj, string key, int? original, int? current)
    {
        if (original != current && current.HasValue)
        {
            obj[key] = current.Value;
        }
    }
}
