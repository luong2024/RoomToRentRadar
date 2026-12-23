namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Resolves structured administrative addresses, synthesizes display addresses,
/// and enforces address-coordinate consistency rules for Create and Update.
/// </summary>
internal static class ListingAddressResolver
{
    public static (AdministrativeAddress? AdminAddress, string DisplayAddress) ResolveForCreate(
        ListingWriteRequest request,
        IAdministrativeDivisionCatalog divisionCatalog,
        IDictionary<string, string[]> errors)
    {
        if (HasExplicitNullStructuredField(request))
        {
            errors["address"] = ["provinceCode, wardCode, and streetAddress cannot be set to null."];
            return (null, string.Empty);
        }

        var anyStructuredSpecified =
            request.ProvinceCode.IsSpecified ||
            request.WardCode.IsSpecified ||
            request.StreetAddress.IsSpecified;

        if (!anyStructuredSpecified)
        {
            return ValidateLegacyDisplayAddress(request.Address, errors);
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

    public static (AdministrativeAddress? AdminAddress, string DisplayAddress, bool RequiresNewCoordinates) ResolveForUpdate(
        Room existing,
        ListingWriteRequest request,
        IAdministrativeDivisionCatalog divisionCatalog,
        IDictionary<string, string[]> errors)
    {
        if (HasExplicitNullStructuredField(request))
        {
            errors["address"] = ["provinceCode, wardCode, and streetAddress cannot be set to null."];
            return (existing.AdministrativeAddress, existing.Address, false);
        }

        var anyStructuredSpecified =
            request.ProvinceCode.IsSpecified ||
            request.WardCode.IsSpecified ||
            request.StreetAddress.IsSpecified;

        if (!anyStructuredSpecified)
        {
            if (existing.AdministrativeAddress is not null && request.Address is null)
            {
                return (existing.AdministrativeAddress, existing.Address, false);
            }

            var (_, trimmed) = ValidateLegacyDisplayAddress(request.Address, errors);
            if (errors.ContainsKey("address"))
            {
                return (existing.AdministrativeAddress, existing.Address, false);
            }

            if (existing.AdministrativeAddress is not null)
            {
                if (!string.Equals(trimmed, existing.Address.Trim(), StringComparison.Ordinal))
                {
                    errors["address"] =
                    [
                        "Cannot change address text for a listing with a structured administrative address without providing provinceCode, wardCode, and streetAddress."
                    ];
                }

                return (existing.AdministrativeAddress, existing.Address, false);
            }

            var legacyChanged = !string.Equals(trimmed, existing.Address.Trim(), StringComparison.Ordinal);
            return (null, trimmed, legacyChanged && existing.GetLocation() is not null);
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
            return (existing.AdministrativeAddress, existing.Address, false);
        }

        if (!string.IsNullOrWhiteSpace(request.Address) &&
            !string.Equals(request.Address.Trim(), synthesized, StringComparison.Ordinal) &&
            !string.Equals(request.Address.Trim(), existing.Address.Trim(), StringComparison.Ordinal))
        {
            errors["address"] = ["address conflicts with the supplied provinceCode, wardCode, and streetAddress."];
        }

        var changed = !Equals(newAdmin, existing.AdministrativeAddress) ||
                      !string.Equals(synthesized, existing.Address.Trim(), StringComparison.Ordinal);
        return (newAdmin, synthesized, changed);
    }

    private static bool HasExplicitNullStructuredField(ListingWriteRequest request) =>
        (request.ProvinceCode.IsSpecified && request.ProvinceCode.Value is null) ||
        (request.WardCode.IsSpecified && request.WardCode.Value is null) ||
        (request.StreetAddress.IsSpecified && request.StreetAddress.Value is null);

    private static (AdministrativeAddress? AdminAddress, string DisplayAddress) ValidateLegacyDisplayAddress(
        string? rawAddress,
        IDictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(rawAddress))
        {
            errors["address"] = ["address is required."];
            return (null, string.Empty);
        }

        var trimmed = rawAddress.Trim();
        if (trimmed.Length > ListingRequestValidator.MaxAddressLength)
        {
            errors["address"] = [$"address must not exceed {ListingRequestValidator.MaxAddressLength} characters."];
        }

        return (null, trimmed);
    }

    private static (AdministrativeAddress? Address, string SynthesizedDisplay) BuildAndValidateAdministrativeAddress(
        string? provinceCode,
        string? wardCode,
        string? streetAddress,
        IAdministrativeDivisionCatalog divisionCatalog,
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
}
