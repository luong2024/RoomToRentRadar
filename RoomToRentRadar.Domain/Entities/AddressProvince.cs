using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>Province reference row of the Vietnam address catalog (BR-ADDR-01..02, <c>docs/erd.md</c> §4.1b).</summary>
public sealed class AddressProvince
{
    private static readonly HashSet<string> AllowedUnitTypes = new(StringComparer.Ordinal)
    {
        "Province",
        "CentrallyGovernedCity"
    };

    public string Id { get; }
    public string NameVi { get; }
    public string ShortNameVi { get; }
    public string UnitType { get; }
    public bool IsActive { get; }
    public bool IsListingSupported { get; }
    public int SortOrder { get; }

    public AddressProvince(
        string id,
        string nameVi,
        string shortNameVi,
        string unitType,
        bool isActive,
        bool isListingSupported,
        int sortOrder)
    {
        var trimmedId = id?.Trim() ?? string.Empty;
        if (trimmedId.Length != 2 || !trimmedId.All(char.IsAsciiDigit))
        {
            throw new DomainValidationException("Address province Id must be a 2-digit GSO code (BR-ADDR-01).");
        }

        if (string.IsNullOrWhiteSpace(nameVi))
        {
            throw new DomainValidationException("Address province name is required.");
        }

        if (string.IsNullOrWhiteSpace(shortNameVi))
        {
            throw new DomainValidationException("Address province short name is required.");
        }

        var normalizedUnitType = unitType?.Trim() ?? string.Empty;
        if (!AllowedUnitTypes.Contains(normalizedUnitType))
        {
            throw new DomainValidationException($"Address province unit type '{unitType}' is not supported.");
        }

        if (sortOrder < 0)
        {
            throw new DomainValidationException("Address province sort order must be zero or greater.");
        }

        Id = trimmedId;
        NameVi = nameVi.Trim();
        ShortNameVi = shortNameVi.Trim();
        UnitType = normalizedUnitType;
        IsActive = isActive;
        IsListingSupported = isListingSupported;
        SortOrder = sortOrder;
    }
}
