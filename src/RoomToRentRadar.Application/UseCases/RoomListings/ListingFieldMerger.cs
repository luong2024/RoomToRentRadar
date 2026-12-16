namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Options;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Coordinates field presence tracking, merging, and domain invariant application
/// for Create and Update listing requests.
/// </summary>
internal static class ListingFieldMerger
{
    public static void ApplyForCreate(
        Room room,
        ListingWriteRequest request,
        GeoLocation? location,
        IAdministrativeDivisionCatalog divisionCatalog,
        ListingValidationOptions? options)
    {
        ArgumentNullException.ThrowIfNull(divisionCatalog);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var requireAll = options?.RequireExtendedFieldsOnCreate ?? false;

        var (adminAddress, displayAddress) = ListingAddressResolver.ResolveForCreate(request, divisionCatalog, errors);
        var (availableRoomCount, maxOccupants, availableFrom) = ResolveAvailability(null, request, errors);
        var (rentalFees, modifiedFeeFields) = RentalFeesMerger.Merge(null, request, errors);
        var contactInfo = ResolveContactInformation(null, request, errors);
        var facilities = RentalRulesMerger.MergeFacilities(null, request, requireComplete: requireAll, errors);
        var (rentalRules, modifiedRuleFields) = RentalRulesMerger.MergeRules(null, request, requireCoreRules: requireAll, errors);

        ApplyAmenitiesIfSpecified(room, request, errors);
        ThrowIfErrors(errors);

        ApplyToRoom(
            room,
            adminAddress,
            displayAddress,
            availableRoomCount,
            maxOccupants,
            availableFrom,
            rentalFees,
            modifiedFeeFields,
            contactInfo,
            facilities,
            rentalRules,
            modifiedRuleFields,
            location,
            errors);
    }

    public static void ApplyForUpdate(
        Room existing,
        Room target,
        ListingWriteRequest request,
        GeoLocation? locationUpdate,
        IAdministrativeDivisionCatalog divisionCatalog)
    {
        ArgumentNullException.ThrowIfNull(divisionCatalog);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        var (adminAddress, displayAddress, requiresNewCoordinates) =
            ListingAddressResolver.ResolveForUpdate(existing, request, divisionCatalog, errors);
        if (requiresNewCoordinates && locationUpdate is null)
        {
            errors["coordinates"] = ["Latitude and longitude must be provided when changing the listing address."];
        }

        var (availableRoomCount, maxOccupants, availableFrom) = ResolveAvailability(existing, request, errors);
        var (rentalFees, modifiedFeeFields) = RentalFeesMerger.Merge(existing.RentalFees, request, errors);
        var contactInfo = ResolveContactInformation(existing.ContactInformation, request, errors);
        var facilities = RentalRulesMerger.MergeFacilities(existing.Facilities, request, requireComplete: false, errors);
        var (rentalRules, modifiedRuleFields) = RentalRulesMerger.MergeRules(existing.RentalRules, request, requireCoreRules: false, errors);

        // Preserve legacy amenities on Update when amenities field is omitted.
        ApplyAmenitiesIfSpecified(target, request, errors);
        ThrowIfErrors(errors);

        ApplyToRoom(
            target,
            adminAddress,
            displayAddress,
            availableRoomCount,
            maxOccupants,
            availableFrom,
            rentalFees,
            modifiedFeeFields,
            contactInfo,
            facilities,
            rentalRules,
            modifiedRuleFields,
            location: null,
            errors);
    }

    private static void ApplyToRoom(
        Room room,
        AdministrativeAddress? adminAddress,
        string displayAddress,
        int? availableRoomCount,
        int? maxOccupants,
        DateOnly? availableFrom,
        RentalFees? rentalFees,
        RentalFeeFieldMask modifiedFeeFields,
        ContactInformation? contactInfo,
        RoomFacilities? facilities,
        RentalRules? rentalRules,
        RentalRuleFieldMask modifiedRuleFields,
        GeoLocation? location,
        Dictionary<string, string[]> errors)
    {
        TryDomain(() => room.UpdateAdministrativeAddress(adminAddress, displayAddress), errors);
        TryDomain(() => room.UpdateAvailability(availableRoomCount, maxOccupants, availableFrom), errors);
        TryDomain(() => room.UpdateRentalFees(rentalFees, modifiedFeeFields), errors);
        TryDomain(() => room.UpdateContactInformation(contactInfo), errors);
        TryDomain(() => room.UpdateFacilities(facilities), errors);
        TryDomain(() => room.UpdateRentalRules(rentalRules, modifiedRuleFields), errors);

        ThrowIfErrors(errors);

        if (location is { } coordinates)
        {
            room.SetLocation(coordinates);
        }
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
            else
            {
                TryDomain(() => Room.ValidateAvailableRoomCount(request.AvailableRoomCount.Value), errors);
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
            else
            {
                TryDomain(() => Room.ValidateMaxOccupants(request.MaxOccupants.Value), errors);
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

    private static ContactInformation? ResolveContactInformation(
        ContactInformation? existing,
        ListingWriteRequest request,
        IDictionary<string, string[]> errors)
    {
        if (!request.ContactInformation.IsSpecified)
        {
            return existing;
        }

        if (request.ContactInformation.Value is null)
        {
            errors["contactInformation"] = ["contactInformation cannot be null."];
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

    private static void ApplyAmenitiesIfSpecified(
        Room room,
        ListingWriteRequest request,
        IDictionary<string, string[]> errors)
    {
        if (!request.Amenities.IsSpecified)
        {
            return;
        }

        if (request.Amenities.Value is null || request.Amenities.Value.Count == 0)
        {
            room.Amenities = [];
            return;
        }

        TryDomain(() => room.UpdateAmenities(request.Amenities.Value), errors);
    }

    private static void TryDomain(Action action, IDictionary<string, string[]> errors)
    {
        try
        {
            action();
        }
        catch (ListingDomainException ex)
        {
            errors[ex.FieldName] = [ex.Message];
        }
    }

    private static void ThrowIfErrors(Dictionary<string, string[]> errors)
    {
        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }
    }
}
