using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Value object representing structured Vietnamese administrative address (post-2025 two-tier model).
/// Preserves string codes including leading zeros.
/// </summary>
public sealed record AdministrativeAddress
{
    public const int MaxCodeLength = 20;
    public const int MaxStreetAddressLength = 300;

    public string ProvinceCode { get; }
    public string WardCode { get; }
    public string StreetAddress { get; }

    private AdministrativeAddress(string provinceCode, string wardCode, string streetAddress)
    {
        ProvinceCode = provinceCode;
        WardCode = wardCode;
        StreetAddress = streetAddress;
    }

    public static AdministrativeAddress Create(string? provinceCode, string? wardCode, string? streetAddress)
    {
        var normalizedProvince = NormalizeRequired(provinceCode, "provinceCode", MaxCodeLength);
        var normalizedWard = NormalizeRequired(wardCode, "wardCode", MaxCodeLength);
        var normalizedStreet = NormalizeRequired(streetAddress, "streetAddress", MaxStreetAddressLength);

        return new AdministrativeAddress(normalizedProvince, normalizedWard, normalizedStreet);
    }

    /// <summary>
    /// Rehydrates a previously persisted administrative address without rejecting incomplete legacy values.
    /// </summary>
    public static AdministrativeAddress Rehydrate(string? provinceCode, string? wardCode, string? streetAddress) =>
        new((provinceCode ?? string.Empty).Trim(), (wardCode ?? string.Empty).Trim(), (streetAddress ?? string.Empty).Trim());

    public string FormatFullAddress(string provinceName, string wardName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provinceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(wardName);
        return $"{StreetAddress}, {wardName.Trim()}, {provinceName.Trim()}";
    }

    private static string NormalizeRequired(string? value, string fieldName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ListingDomainException(fieldName, $"{fieldName} is required.");
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ListingDomainException(fieldName, $"{fieldName} must not exceed {maxLength} characters.");
        }

        return trimmed;
    }
}
