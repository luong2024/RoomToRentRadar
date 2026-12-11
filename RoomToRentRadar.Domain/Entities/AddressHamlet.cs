using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>Optional Hamlet/Street reference row of the Vietnam address catalog (BR-ADDR-01..03, <c>docs/erd.md</c> §4.1b).</summary>
public sealed class AddressHamlet
{
    public string Id { get; }
    public string WardId { get; }
    public string NameVi { get; }
    public AddressSubdivisionKind Kind { get; }
    public bool IsActive { get; }
    public int SortOrder { get; }

    public AddressHamlet(
        string id,
        string wardId,
        string nameVi,
        AddressSubdivisionKind kind,
        bool isActive,
        int sortOrder)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new DomainValidationException("Address hamlet Id is required.");
        }

        var trimmedWardId = wardId?.Trim() ?? string.Empty;
        if (trimmedWardId.Length != 5 || !trimmedWardId.All(char.IsAsciiDigit))
        {
            throw new DomainValidationException("Address hamlet WardId must be a 5-digit GSO code (BR-ADDR-03).");
        }

        if (string.IsNullOrWhiteSpace(nameVi))
        {
            throw new DomainValidationException("Address hamlet name is required.");
        }

        if (!Enum.IsDefined(kind))
        {
            throw new DomainValidationException($"Address subdivision kind '{(int)kind}' is not recognized.");
        }

        if (sortOrder < 0)
        {
            throw new DomainValidationException("Address hamlet sort order must be zero or greater.");
        }

        Id = id.Trim();
        WardId = trimmedWardId;
        NameVi = nameVi.Trim();
        Kind = kind;
        IsActive = isActive;
        SortOrder = sortOrder;
    }
}
