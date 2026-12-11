using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>Ward reference row of the Vietnam address catalog (BR-ADDR-01..03, <c>docs/erd.md</c> §4.1b).</summary>
public sealed class AddressWard
{
    private static readonly HashSet<string> AllowedUnitTypes = new(StringComparer.Ordinal)
    {
        "Ward",
        "Commune",
        "SpecialZone"
    };

    public string Id { get; }
    public string ProvinceId { get; }
    public string NameVi { get; }
    public string UnitType { get; }
    public bool IsActive { get; }
    public int SortOrder { get; }

    public AddressWard(
        string id,
        string provinceId,
        string nameVi,
        string unitType,
        bool isActive,
        int sortOrder)
    {
        var trimmedId = id?.Trim() ?? string.Empty;
        if (trimmedId.Length != 5 || !trimmedId.All(char.IsAsciiDigit))
        {
            throw new DomainValidationException("Address ward Id must be a 5-digit GSO code (BR-ADDR-01).");
        }

        var trimmedProvinceId = provinceId?.Trim() ?? string.Empty;
        if (trimmedProvinceId.Length != 2 || !trimmedProvinceId.All(char.IsAsciiDigit))
        {
            throw new DomainValidationException("Address ward ProvinceId must be a 2-digit GSO code (BR-ADDR-03).");
        }

        if (string.IsNullOrWhiteSpace(nameVi))
        {
            throw new DomainValidationException("Address ward name is required.");
        }

        var normalizedUnitType = unitType?.Trim() ?? string.Empty;
        if (!AllowedUnitTypes.Contains(normalizedUnitType))
        {
            throw new DomainValidationException($"Address ward unit type '{unitType}' is not supported.");
        }

        if (sortOrder < 0)
        {
            throw new DomainValidationException("Address ward sort order must be zero or greater.");
        }

        Id = trimmedId;
        ProvinceId = trimmedProvinceId;
        NameVi = nameVi.Trim();
        UnitType = normalizedUnitType;
        IsActive = isActive;
        SortOrder = sortOrder;
    }
}
