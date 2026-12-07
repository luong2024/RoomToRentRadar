namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Common;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Options;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Merges optional/nested request patches with existing room state and enforces
/// address-coordinate consistency and domain invariants before persistence.
/// </summary>
internal static class ListingFieldMerger
{
    public static void ApplyForCreate(
        Room room,
        ListingWriteRequest request,
        GeoLocation? location,
        IAdministrativeDivisionCatalog? divisionCatalog,
        ListingValidationOptions? options)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        var (adminAddress, displayAddress) = ResolveAddressForCreate(request, divisionCatalog, errors);
        var (availableRoomCount, maxOccupants, availableFrom) = ResolveAvailability(null, request, errors);
        var rentalFees = ResolveRentalFees(null, request, errors);
        var contactInfo = ResolveContactInformation(null, request, isCreate: true, errors);
        var amenities = ResolveAmenities(null, request, errors);
        var facilities = ResolveFacilities(null, request, requireComplete: options?.RequireExtendedFieldsOnCreate ?? false, errors);
        var rentalRules = ResolveRentalRules(null, request, requireCoreRules: options?.RequireExtendedFieldsOnCreate ?? false, errors);

        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }

        ApplyToRoom(
            room,
            adminAddress,
            displayAddress,
            availableRoomCount,
            maxOccupants,
            availableFrom,
            rentalFees,
            contactInfo,
            amenities,
            facilities,
            rentalRules,
            location);
    }

    public static void ApplyForUpdate(
        Room existing,
        Room target,
        ListingWriteRequest request,
        GeoLocation? locationUpdate,
        IAdministrativeDivisionCatalog? divisionCatalog)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        var (adminAddress, displayAddress, addressChanged, structuredAddressInvolved) = ResolveAddressForUpdate(existing, request, divisionCatalog, errors);
        var requiresNewCoordinates = addressChanged && (existing.GetLocation() is not null || structuredAddressInvolved);
        if (requiresNewCoordinates && locationUpdate is null)
        {
            errors["coordinates"] = ["Latitude and longitude must be provided when changing the listing address."];
        }

        var (availableRoomCount, maxOccupants, availableFrom) = ResolveAvailability(existing, request, errors);
        var rentalFees = ResolveRentalFees(existing.RentalFees, request, errors);
        var contactInfo = ResolveContactInformation(existing.ContactInformation, request, isCreate: false, errors);
        var amenities = ResolveAmenities(existing.Amenities, request, errors);
        var facilities = ResolveFacilities(existing.Facilities, request, requireComplete: false, errors);
        var rentalRules = ResolveRentalRules(existing.RentalRules, request, requireCoreRules: false, errors);

        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }

        ApplyToRoom(
            target,
            adminAddress,
            displayAddress,
            availableRoomCount,
            maxOccupants,
            availableFrom,
            rentalFees,
            contactInfo,
            amenities,
            facilities,
            rentalRules,
            location: null);
    }

    private static void ApplyToRoom(
        Room room,
        AdministrativeAddress? adminAddress,
        string displayAddress,
        int? availableRoomCount,
        int? maxOccupants,
        DateOnly? availableFrom,
        RentalFees? rentalFees,
        ContactInformation? contactInfo,
        IReadOnlyList<string> amenities,
        RoomFacilities? facilities,
        RentalRules? rentalRules,
        GeoLocation? location)
    {
        try
        {
            room.UpdateAdministrativeAddress(adminAddress, displayAddress);
            room.UpdateAvailability(availableRoomCount, maxOccupants, availableFrom);
            room.UpdateRentalFees(rentalFees);
            room.UpdateContactInformation(contactInfo);
            room.UpdateAmenities(amenities);
            room.UpdateFacilities(facilities);
            room.UpdateRentalRules(rentalRules);
            if (location is { } coordinates)
            {
                room.SetLocation(coordinates);
            }
        }
        catch (ListingDomainException ex)
        {
            throw new RequestValidationException(ex.FieldName, ex.Message);
        }
    }

    private static (AdministrativeAddress? AdminAddress, string DisplayAddress) ResolveAddressForCreate(
        ListingWriteRequest request,
        IAdministrativeDivisionCatalog? divisionCatalog,
        IDictionary<string, string[]> errors)
    {
        var hasAnyStructured =
            (request.ProvinceCode.IsSpecified && request.ProvinceCode.Value is not null) ||
            (request.WardCode.IsSpecified && request.WardCode.Value is not null) ||
            (request.StreetAddress.IsSpecified && request.StreetAddress.Value is not null);

        if (!hasAnyStructured)
        {
            if (string.IsNullOrWhiteSpace(request.Address))
            {
                errors["address"] = ["address is required."];
                return (null, string.Empty);
            }

            var trimmed = request.Address.Trim();
            if (trimmed.Length > ListingRequestValidator.MaxAddressLength)
            {
                errors["address"] = [$"address must not exceed {ListingRequestValidator.MaxAddressLength} characters."];
            }

            return (null, trimmed);
        }

        var (adminAddress, synthesized) = BuildAndValidateAdministrativeAddress(
            request.ProvinceCode.Value,
            request.WardCode.Value,
            request.StreetAddress.Value,
            divisionCatalog,
            errors);

        if (adminAddress is not null &&
            !string.IsNullOrWhiteSpace(request.Address) &&
            !string.Equals(request.Address.Trim(), synthesized, StringComparison.Ordinal))
        {
            errors["address"] = ["address conflicts with the supplied provinceCode, wardCode, and streetAddress."];
        }

        return (adminAddress, synthesized);
    }

    private static (AdministrativeAddress? AdminAddress, string DisplayAddress, bool AddressChanged, bool StructuredAddressInvolved) ResolveAddressForUpdate(
        Room existing,
        ListingWriteRequest request,
        IAdministrativeDivisionCatalog? divisionCatalog,
        IDictionary<string, string[]> errors)
    {
        var anyStructuredSpecified =
            request.ProvinceCode.IsSpecified ||
            request.WardCode.IsSpecified ||
            request.StreetAddress.IsSpecified;

        if (!anyStructuredSpecified)
        {
            if (existing.AdministrativeAddress is not null && request.Address is null)
            {
                return (existing.AdministrativeAddress, existing.Address, false, true);
            }

            if (string.IsNullOrWhiteSpace(request.Address))
            {
                errors["address"] = ["address is required."];
                return (existing.AdministrativeAddress, existing.Address, false, existing.AdministrativeAddress is not null);
            }

            var trimmed = request.Address.Trim();
            if (trimmed.Length > ListingRequestValidator.MaxAddressLength)
            {
                errors["address"] = [$"address must not exceed {ListingRequestValidator.MaxAddressLength} characters."];
                return (existing.AdministrativeAddress, existing.Address, false, existing.AdministrativeAddress is not null);
            }

            if (existing.AdministrativeAddress is not null)
            {
                if (!string.Equals(trimmed, existing.Address.Trim(), StringComparison.Ordinal))
                {
                    errors["address"] =
                    [
                        "Cannot change address text for a listing with a structured administrative address without providing provinceCode, wardCode, and streetAddress."
                    ];
                    return (existing.AdministrativeAddress, existing.Address, false, true);
                }

                return (existing.AdministrativeAddress, existing.Address, false, true);
            }

            var legacyChanged = !string.Equals(trimmed, existing.Address.Trim(), StringComparison.Ordinal);
            return (null, trimmed, legacyChanged, false);
        }

        if ((request.ProvinceCode.IsSpecified && request.ProvinceCode.Value is null) ||
            (request.WardCode.IsSpecified && request.WardCode.Value is null) ||
            (request.StreetAddress.IsSpecified && request.StreetAddress.Value is null))
        {
            errors["address"] = ["provinceCode, wardCode, and streetAddress cannot be set to null."];
            return (existing.AdministrativeAddress, existing.Address, false, true);
        }

        var provinceCode = request.ProvinceCode.IsSpecified ? request.ProvinceCode.Value : existing.AdministrativeAddress?.ProvinceCode;
        var wardCode = request.WardCode.IsSpecified ? request.WardCode.Value : existing.AdministrativeAddress?.WardCode;
        var streetAddress = request.StreetAddress.IsSpecified ? request.StreetAddress.Value : existing.AdministrativeAddress?.StreetAddress;

        var (newAdmin, synthesized) = BuildAndValidateAdministrativeAddress(
            provinceCode,
            wardCode,
            streetAddress,
            divisionCatalog,
            errors);

        if (newAdmin is null)
        {
            return (existing.AdministrativeAddress, existing.Address, false, true);
        }

        if (!string.IsNullOrWhiteSpace(request.Address) &&
            !string.Equals(request.Address.Trim(), synthesized, StringComparison.Ordinal) &&
            !string.Equals(request.Address.Trim(), existing.Address.Trim(), StringComparison.Ordinal))
        {
            errors["address"] = ["address conflicts with the supplied provinceCode, wardCode, and streetAddress."];
        }

        var changed = !Equals(newAdmin, existing.AdministrativeAddress) ||
                      !string.Equals(synthesized, existing.Address.Trim(), StringComparison.Ordinal);
        return (newAdmin, synthesized, changed, true);
    }

    private static (AdministrativeAddress? Address, string SynthesizedDisplay) BuildAndValidateAdministrativeAddress(
        string? provinceCode,
        string? wardCode,
        string? streetAddress,
        IAdministrativeDivisionCatalog? divisionCatalog,
        IDictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(provinceCode)) errors["provinceCode"] = ["provinceCode is required."];
        if (string.IsNullOrWhiteSpace(wardCode)) errors["wardCode"] = ["wardCode is required."];
        if (string.IsNullOrWhiteSpace(streetAddress)) errors["streetAddress"] = ["streetAddress is required."];

        if (string.IsNullOrWhiteSpace(provinceCode) ||
            string.IsNullOrWhiteSpace(wardCode) ||
            string.IsNullOrWhiteSpace(streetAddress))
        {
            return (null, string.Empty);
        }

        if (divisionCatalog is null)
        {
            errors["administrativeAddress"] = ["Administrative division catalog is not configured."];
            return (null, string.Empty);
        }

        AdministrativeAddress address;
        try
        {
            address = AdministrativeAddress.Create(provinceCode, wardCode, streetAddress);
        }
        catch (ListingDomainException ex)
        {
            errors[ex.FieldName] = [ex.Message];
            return (null, string.Empty);
        }

        if (!divisionCatalog.ProvinceExists(address.ProvinceCode))
        {
            errors["provinceCode"] = [$"ProvinceCode '{address.ProvinceCode}' does not exist."];
            return (null, string.Empty);
        }

        if (!divisionCatalog.TryGetWard(address.WardCode, out var ward))
        {
            errors["wardCode"] = [$"WardCode '{address.WardCode}' does not exist."];
            return (null, string.Empty);
        }

        if (!string.Equals(ward.ProvinceCode, address.ProvinceCode, StringComparison.Ordinal))
        {
            errors["wardCode"] = [$"WardCode '{address.WardCode}' does not belong to ProvinceCode '{address.ProvinceCode}'."];
            return (null, string.Empty);
        }

        divisionCatalog.TryResolve(address.ProvinceCode, address.WardCode, out var division);
        return (address, address.FormatFullAddress(division.ProvinceName, division.WardName));
    }

    private static (int? AvailableRoomCount, int? MaxOccupants, DateOnly? AvailableFrom) ResolveAvailability(
        Room? existing,
        ListingWriteRequest request,
        IDictionary<string, string[]> errors)
    {
        var availableRoomCount = existing?.AvailableRoomCount;
        if (request.AvailableRoomCount.IsSpecified)
        {
            if (request.AvailableRoomCount.Value is null)
            {
                errors["availableRoomCount"] = ["availableRoomCount cannot be null."];
            }
            else if (request.AvailableRoomCount.Value.Value < 0)
            {
                errors["availableRoomCount"] = ["AvailableRoomCount cannot be negative."];
            }
            else
            {
                availableRoomCount = request.AvailableRoomCount.Value.Value;
            }
        }

        var maxOccupants = existing?.MaxOccupants;
        if (request.MaxOccupants.IsSpecified)
        {
            if (request.MaxOccupants.Value is null)
            {
                errors["maxOccupants"] = ["maxOccupants cannot be null."];
            }
            else if (request.MaxOccupants.Value.Value <= 0)
            {
                errors["maxOccupants"] = ["MaxOccupants must be greater than zero."];
            }
            else
            {
                maxOccupants = request.MaxOccupants.Value.Value;
            }
        }

        var availableFrom = existing?.AvailableFrom;
        if (request.AvailableFrom.IsSpecified)
        {
            availableFrom = request.AvailableFrom.Value;
        }

        return (availableRoomCount, maxOccupants, availableFrom);
    }

    private static RentalFees? ResolveRentalFees(
        RentalFees? existing,
        ListingWriteRequest request,
        IDictionary<string, string[]> errors)
    {
        if (!request.Fees.IsSpecified && !request.OtherFees.IsSpecified)
        {
            return existing;
        }

        UtilityFee? electricity = existing?.ElectricityFee;
        UtilityFee? water = existing?.WaterFee;
        UtilityFee? garbage = existing?.GarbageFee;
        UtilityFee? internet = existing?.InternetFee;
        UtilityFee? parking = existing?.ParkingFee;

        if (request.Fees.IsSpecified)
        {
            if (request.Fees.Value is null)
            {
                electricity = null;
                water = null;
                garbage = null;
                internet = null;
                parking = null;
            }
            else
            {
                var patch = request.Fees.Value;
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
            if (request.OtherFees.Value is null || request.OtherFees.Value.Count == 0)
            {
                otherFees = [];
            }
            else
            {
                var parsed = new List<AdditionalFee>(request.OtherFees.Value.Count);
                foreach (var item in request.OtherFees.Value)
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

                otherFees = parsed;
            }
        }

        try
        {
            var merged = RentalFees.Create(electricity, water, garbage, internet, parking, otherFees);
            return merged.IsEmpty ? null : merged;
        }
        catch (ListingDomainException ex)
        {
            errors[ex.FieldName] = [ex.Message];
            return existing;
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

    private static ContactInformation? ResolveContactInformation(
        ContactInformation? existing,
        ListingWriteRequest request,
        bool isCreate,
        IDictionary<string, string[]> errors)
    {
        if (!request.ContactInformation.IsSpecified)
        {
            return existing;
        }

        if (request.ContactInformation.Value is null)
        {
            if (!isCreate || existing is not null)
            {
                errors["contactInformation"] = ["contactInformation cannot be null."];
            }

            return existing;
        }

        var patch = request.ContactInformation.Value;
        var contactName = patch.ContactName.IsSpecified ? patch.ContactName.Value : existing?.ContactName;
        var contactPhone = patch.ContactPhone.IsSpecified ? patch.ContactPhone.Value : existing?.ContactPhone;
        var contactZalo = patch.ContactZalo.IsSpecified ? patch.ContactZalo.Value : existing?.ContactZalo;
        var landlordType = patch.LandlordType.IsSpecified ? patch.LandlordType.Value : existing?.LandlordType;

        if (string.IsNullOrWhiteSpace(contactName))
        {
            errors["contactName"] = ["contactName is required."];
        }

        if (string.IsNullOrWhiteSpace(contactPhone))
        {
            errors["contactPhone"] = ["contactPhone is required."];
        }

        if (!landlordType.HasValue)
        {
            errors["landlordType"] = ["landlordType is required."];
        }

        if (string.IsNullOrWhiteSpace(contactName) || string.IsNullOrWhiteSpace(contactPhone) || !landlordType.HasValue)
        {
            return existing;
        }

        try
        {
            return ContactInformation.Create(contactName, contactPhone, contactZalo, landlordType.Value);
        }
        catch (ListingDomainException ex)
        {
            errors[ex.FieldName] = [ex.Message];
            return existing;
        }
    }

    private static IReadOnlyList<string> ResolveAmenities(
        IReadOnlyList<string>? existing,
        ListingWriteRequest request,
        IDictionary<string, string[]> errors)
    {
        if (!request.Amenities.IsSpecified)
        {
            return existing ?? [];
        }

        if (request.Amenities.Value is null || request.Amenities.Value.Count == 0)
        {
            return [];
        }

        try
        {
            return AmenityCatalog.NormalizeAndValidate(request.Amenities.Value);
        }
        catch (ListingDomainException ex)
        {
            errors[ex.FieldName] = [ex.Message];
            return existing ?? [];
        }
    }

    private static RoomFacilities? ResolveFacilities(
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
        var washing = MergeRequiredEnum(existing?.WashingMachineType, patch.WashingMachineType, "washingMachineType", errors);
        var bathroom = MergeRequiredEnum(existing?.BathroomType, patch.BathroomType, "bathroomType", errors);
        var kitchen = MergeRequiredEnum(existing?.KitchenType, patch.KitchenType, "kitchenType", errors);
        var parking = MergeRequiredEnum(existing?.ParkingType, patch.ParkingType, "parkingType", errors);

        try
        {
            var merged = RoomFacilities.Create(washing, bathroom, kitchen, parking);
            if (requireComplete && !merged.IsComplete)
            {
                if (!merged.WashingMachineType.HasValue) errors["washingMachineType"] = ["washingMachineType is required."];
                if (!merged.BathroomType.HasValue) errors["bathroomType"] = ["bathroomType is required."];
                if (!merged.KitchenType.HasValue) errors["kitchenType"] = ["kitchenType is required."];
                if (!merged.ParkingType.HasValue) errors["parkingType"] = ["parkingType is required."];
            }

            return merged.HasAnyValue ? merged : null;
        }
        catch (ListingDomainException ex)
        {
            errors[ex.FieldName] = [ex.Message];
            return existing;
        }
    }

    private static RentalRules? ResolveRentalRules(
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
        var accessHours = MergeRequiredEnum(existing?.AccessHoursType, patch.AccessHoursType, "accessHoursType", errors);
        var curfewTime = patch.CurfewTime.IsSpecified ? patch.CurfewTime.Value : existing?.CurfewTime;
        var livesWithLandlord = MergeRequiredBool(existing?.LivesWithLandlord, patch.LivesWithLandlord, "livesWithLandlord", errors);
        var allowsPets = MergeRequiredBool(existing?.AllowsPets, patch.AllowsPets, "allowsPets", errors);
        var allowsCooking = MergeRequiredBool(existing?.AllowsCooking, patch.AllowsCooking, "allowsCooking", errors);
        var visitorPolicy = MergeRequiredEnum(existing?.VisitorPolicy, patch.VisitorPolicy, "visitorPolicy", errors);
        var visitorConditions = patch.VisitorConditions.IsSpecified ? patch.VisitorConditions.Value : existing?.VisitorConditions;
        var genderPreference = MergeRequiredEnum(existing?.TenantGenderPreference, patch.TenantGenderPreference, "tenantGenderPreference", errors);
        var minLease = MergeRequiredInt(existing?.MinimumLeaseMonths, patch.MinimumLeaseMonths, "minimumLeaseMonths", errors);
        var paymentCycle = MergeRequiredInt(existing?.PaymentCycleMonths, patch.PaymentCycleMonths, "paymentCycleMonths", errors);
        var hasContract = MergeRequiredBool(existing?.HasRentalContract, patch.HasRentalContract, "hasRentalContract", errors);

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
                if (!merged.AccessHoursType.HasValue) errors["accessHoursType"] = ["accessHoursType is required."];
                if (!merged.LivesWithLandlord.HasValue) errors["livesWithLandlord"] = ["livesWithLandlord is required."];
                if (!merged.AllowsPets.HasValue) errors["allowsPets"] = ["allowsPets is required."];
                if (!merged.AllowsCooking.HasValue) errors["allowsCooking"] = ["allowsCooking is required."];
                if (!merged.VisitorPolicy.HasValue) errors["visitorPolicy"] = ["visitorPolicy is required."];
                if (!merged.TenantGenderPreference.HasValue) errors["tenantGenderPreference"] = ["tenantGenderPreference is required."];
                if (!merged.MinimumLeaseMonths.HasValue) errors["minimumLeaseMonths"] = ["minimumLeaseMonths is required."];
                if (!merged.PaymentCycleMonths.HasValue) errors["paymentCycleMonths"] = ["paymentCycleMonths is required."];
                if (!merged.HasRentalContract.HasValue) errors["hasRentalContract"] = ["hasRentalContract is required."];
            }

            return merged.HasAnyValue ? merged : null;
        }
        catch (ListingDomainException ex)
        {
            errors[ex.FieldName] = [ex.Message];
            return existing;
        }
    }

    private static TEnum? MergeRequiredEnum<TEnum>(
        TEnum? existing,
        OptionalField<TEnum?> patch,
        string fieldName,
        IDictionary<string, string[]> errors) where TEnum : struct, Enum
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

    private static bool? MergeRequiredBool(
        bool? existing,
        OptionalField<bool?> patch,
        string fieldName,
        IDictionary<string, string[]> errors)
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

    private static int? MergeRequiredInt(
        int? existing,
        OptionalField<int?> patch,
        string fieldName,
        IDictionary<string, string[]> errors)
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
}
