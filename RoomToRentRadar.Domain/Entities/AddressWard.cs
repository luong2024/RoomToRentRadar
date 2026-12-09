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
        if (string.IsNullOrWhiteSpace(id) || id.Trim().Length != 5)
        {
            throw new DomainValidationException("Address ward Id must be a 5-digit GSO code (BR-ADDR-01).");
        }

        if (string.IsNullOrWhiteSpace(provinceId))
        {
            throw new DomainValidationException("Address ward ProvinceId is required (BR-ADDR-03).");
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

        Id = id.Trim();
        ProvinceId = provinceId.Trim();
        NameVi = nameVi.Trim();
        UnitType = normalizedUnitType;
        IsActive = isActive;
        SortOrder = sortOrder;
    }
}
