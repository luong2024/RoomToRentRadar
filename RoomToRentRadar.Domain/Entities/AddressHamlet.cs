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

        if (string.IsNullOrWhiteSpace(wardId))
        {
            throw new DomainValidationException("Address hamlet WardId is required (BR-ADDR-03).");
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
        WardId = wardId.Trim();
        NameVi = nameVi.Trim();
        Kind = kind;
        IsActive = isActive;
        SortOrder = sortOrder;
    }
}
