using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Value object representing listing contact details. ContactPhone is authoritative and reuses PhoneNumber validation.
/// </summary>
public sealed record ContactInformation
{
    public const int MaxContactNameLength = 120;

    public string ContactName { get; }
    public string ContactPhone { get; }
    public string? ContactZalo { get; }
    public LandlordType LandlordType { get; }

    private ContactInformation(
        string contactName,
        string contactPhone,
        string? contactZalo,
        LandlordType landlordType)
    {
        ContactName = contactName;
        ContactPhone = contactPhone;
        ContactZalo = contactZalo;
        LandlordType = landlordType;
    }

    public static ContactInformation Create(
        string? contactName,
        string? contactPhone,
        string? contactZalo,
        LandlordType landlordType)
    {
        if (string.IsNullOrWhiteSpace(contactName))
        {
            throw new ListingDomainException("contactName", "Contact name is required.");
        }

        var trimmedName = contactName.Trim();
        if (trimmedName.Length > MaxContactNameLength)
        {
            throw new ListingDomainException("contactName", $"Contact name must not exceed {MaxContactNameLength} characters.");
        }

        PhoneNumber parsedPhone;
        try
        {
            parsedPhone = PhoneNumber.Create(contactPhone);
        }
        catch (InvalidPhoneNumberException ex)
        {
            throw new ListingDomainException("contactPhone", ex.Message);
        }

        PhoneNumber? parsedZalo;
        try
        {
            parsedZalo = PhoneNumber.CreateOptional(contactZalo);
        }
        catch (InvalidPhoneNumberException ex)
        {
            throw new ListingDomainException("contactZalo", ex.Message);
        }

        if (!Enum.IsDefined(landlordType))
        {
            throw new ListingDomainException("landlordType", "LandlordType is invalid.");
        }

        return new ContactInformation(trimmedName, parsedPhone.Value, parsedZalo?.Value, landlordType);
    }

    /// <summary>
    /// Rehydrates previously persisted contact details without rejecting legacy phone formats.
    /// </summary>
    public static ContactInformation Rehydrate(
        string? contactName,
        string? contactPhone,
        string? contactZalo,
        LandlordType landlordType) =>
        new(
            (contactName ?? string.Empty).Trim(),
            (contactPhone ?? string.Empty).Trim(),
            string.IsNullOrWhiteSpace(contactZalo) ? null : contactZalo.Trim(),
            landlordType);
}
