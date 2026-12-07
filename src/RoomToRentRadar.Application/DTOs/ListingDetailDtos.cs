using System.Globalization;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.DTOs;

public sealed record UtilityFeeDto(decimal? Amount, string BillingType);

public sealed record AdditionalFeeDto(string Name, decimal? Amount, string BillingType);

public sealed record RentalFeesDto(
    UtilityFeeDto? ElectricityFee,
    UtilityFeeDto? WaterFee,
    UtilityFeeDto? GarbageFee,
    UtilityFeeDto? InternetFee,
    UtilityFeeDto? ParkingFee,
    IReadOnlyList<AdditionalFeeDto> OtherFees);

public sealed record AdministrativeAddressDto(
    string ProvinceCode,
    string ProvinceName,
    string WardCode,
    string WardName,
    string StreetAddress);

public sealed record ContactInformationDto(
    string ContactName,
    string ContactPhone,
    string? ContactZalo,
    string LandlordType);

public sealed record RoomFacilitiesDto(
    string? WashingMachineType,
    string? BathroomType,
    string? KitchenType,
    string? ParkingType);

public sealed record RentalRulesDto(
    string? AccessHoursType,
    string? CurfewTime,
    bool? LivesWithLandlord,
    bool? AllowsPets,
    bool? AllowsCooking,
    string? VisitorPolicy,
    string? VisitorConditions,
    string? TenantGenderPreference,
    int? MinimumLeaseMonths,
    int? PaymentCycleMonths,
    bool? HasRentalContract);

public static class ListingDetailDtoMapper
{
    public static RentalFeesDto? ToDto(RentalFees? fees)
    {
        if (fees is null || fees.IsEmpty)
        {
            return null;
        }

        return new RentalFeesDto(
            ToDto(fees.ElectricityFee),
            ToDto(fees.WaterFee),
            ToDto(fees.GarbageFee),
            ToDto(fees.InternetFee),
            ToDto(fees.ParkingFee),
            fees.OtherFees.Select(f => new AdditionalFeeDto(f.Name, f.Amount, f.BillingType.ToString())).ToList());
    }

    public static UtilityFeeDto? ToDto(UtilityFee? fee) =>
        fee is null ? null : new UtilityFeeDto(fee.Amount, fee.BillingType.ToString());

    public static AdministrativeAddressDto? ToDto(
        AdministrativeAddress? address,
        IAdministrativeDivisionCatalog? divisionCatalog)
    {
        if (address is null)
        {
            return null;
        }

        var provinceName = string.Empty;
        var wardName = string.Empty;
        if (divisionCatalog is not null &&
            divisionCatalog.TryResolve(address.ProvinceCode, address.WardCode, out var resolved))
        {
            provinceName = resolved.ProvinceName;
            wardName = resolved.WardName;
        }

        return new AdministrativeAddressDto(
            address.ProvinceCode,
            provinceName,
            address.WardCode,
            wardName,
            address.StreetAddress);
    }

    public static AdministrativeAddressDto? ToDto(AdministrativeAddressDetail? detail) =>
        detail is null
            ? null
            : new AdministrativeAddressDto(
                detail.ProvinceCode,
                detail.ProvinceName,
                detail.WardCode,
                detail.WardName,
                detail.StreetAddress);

    public static ContactInformationDto? ToDto(ContactInformation? contact) =>
        contact is null
            ? null
            : new ContactInformationDto(
                contact.ContactName,
                contact.ContactPhone,
                contact.ContactZalo,
                contact.LandlordType.ToString());

    public static RoomFacilitiesDto? ToDto(RoomFacilities? facilities) =>
        facilities is null || !facilities.HasAnyValue
            ? null
            : new RoomFacilitiesDto(
                facilities.WashingMachineType?.ToString(),
                facilities.BathroomType?.ToString(),
                facilities.KitchenType?.ToString(),
                facilities.ParkingType?.ToString());

    public static RentalRulesDto? ToDto(RentalRules? rules) =>
        rules is null || !rules.HasAnyValue
            ? null
            : new RentalRulesDto(
                rules.AccessHoursType?.ToString(),
                rules.CurfewTime?.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                rules.LivesWithLandlord,
                rules.AllowsPets,
                rules.AllowsCooking,
                rules.VisitorPolicy?.ToString(),
                rules.VisitorConditions,
                rules.TenantGenderPreference?.ToString(),
                rules.MinimumLeaseMonths,
                rules.PaymentCycleMonths,
                rules.HasRentalContract);

    public static ContactInformationDto? ToPublicMaskedDto(
        ContactInformation? contact,
        bool isAvailable,
        bool isUserVerified)
    {
        if (contact is null)
        {
            return null;
        }

        if (!isAvailable)
        {
            return new ContactInformationDto(
                contact.ContactName,
                string.Empty,
                null,
                contact.LandlordType.ToString());
        }

        return new ContactInformationDto(
            contact.ContactName,
            isUserVerified ? contact.ContactPhone : "*** (Yêu cầu xác thực để xem)",
            isUserVerified ? contact.ContactZalo : null,
            contact.LandlordType.ToString());
    }
}
