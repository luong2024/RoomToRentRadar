using System.Globalization;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.DTOs;

public sealed record ListingImageDto(
    string Id,
    string Url,
    string ThumbnailUrl,
    string ImageType,
    bool Is360,
    bool IsCoverImage,
    int DisplayOrder);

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
    public const string StandardImageType = "Standard";
    public const string Panorama360ImageType = "Panorama360";

    public static IReadOnlyList<ListingImageDto> ToImageDtos(IReadOnlyList<RoomPhoto>? photos)
    {
        if (photos is null || photos.Count == 0)
        {
            return Array.Empty<ListingImageDto>();
        }

        return photos
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.UploadedAtUtc)
            .Select(p => new ListingImageDto(
                Id: p.Id,
                Url: p.Url,
                ThumbnailUrl: !string.IsNullOrWhiteSpace(p.ThumbnailUrl) ? p.ThumbnailUrl : p.Url,
                ImageType: p.Is360 ? Panorama360ImageType : StandardImageType,
                Is360: p.Is360,
                IsCoverImage: p.IsCover && !p.Is360,
                DisplayOrder: p.DisplayOrder))
            .ToList();
    }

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
        bool isUserAuthenticated)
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
            isUserAuthenticated ? contact.ContactPhone : "*** (Yêu cầu xác thực để xem)",
            isUserAuthenticated ? contact.ContactZalo : null,
            contact.LandlordType.ToString());
    }
}
