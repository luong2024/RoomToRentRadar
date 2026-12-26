using System.Globalization;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.HouseRules;

internal static class HouseRulesMappingExtensions
{
    public static RoomHouseRulesDto ToDto(this RoomHouseRules rules) =>
        rules.ToDto(rules.LandlordId);

    public static RoomHouseRulesDto ToDto(this RoomHouseRules rules, Guid? currentLandlordId, bool maskUserIdentifiers = false) =>
        new(
            RoomId: rules.RoomId,
            LandlordId: maskUserIdentifiers ? null : currentLandlordId,
            Version: rules.CurrentVersion,
            QuietHours: rules.CurrentPolicy.QuietHours,
            GuestPolicy: rules.CurrentPolicy.GuestPolicy,
            CookingRules: rules.CurrentPolicy.CookingRules,
            ParkingRules: rules.CurrentPolicy.ParkingRules,
            AdditionalRules: rules.CurrentPolicy.AdditionalRules,
            UpdatedAtUtc: rules.UpdatedAtUtc,
            UpdatedByUserId: maskUserIdentifiers ? null : rules.UpdatedByUserId,
            IsLegacyFallback: false,
            AccessHoursType: rules.CurrentPolicy.AccessHoursType,
            CurfewTime: FormatCurfewTime(rules.CurrentPolicy.CurfewTime),
            LivesWithLandlord: rules.CurrentPolicy.LivesWithLandlord,
            AllowsPets: rules.CurrentPolicy.AllowsPets,
            AllowsCooking: rules.CurrentPolicy.AllowsCooking,
            VisitorPolicy: rules.CurrentPolicy.VisitorPolicy,
            VisitorConditions: rules.CurrentPolicy.VisitorConditions,
            TenantGenderPreference: rules.CurrentPolicy.TenantGenderPreference,
            MinimumLeaseMonths: rules.CurrentPolicy.MinimumLeaseMonths,
            PaymentCycleMonths: rules.CurrentPolicy.PaymentCycleMonths,
            HasRentalContract: rules.CurrentPolicy.HasRentalContract);

    public static RoomHouseRulesDto CreateLegacyFallbackDto(Room room, bool maskUserIdentifiers = false)
    {
        var rentalRules = room.RentalRules;

        return new RoomHouseRulesDto(
            RoomId: room.Id,
            LandlordId: maskUserIdentifiers ? null : room.LandlordId,
            Version: 0,
            QuietHours: "Not specified",
            GuestPolicy: "Not specified",
            CookingRules: "Not specified",
            ParkingRules: "Not specified",
            AdditionalRules: room.HouseRules ?? [],
            UpdatedAtUtc: room.LastUpdatedDate is { } updatedAt
                ? new DateTimeOffset(DateTime.SpecifyKind(updatedAt, DateTimeKind.Utc))
                : null,
            UpdatedByUserId: maskUserIdentifiers ? null : room.LandlordId,
            IsLegacyFallback: true,
            AccessHoursType: rentalRules?.AccessHoursType,
            CurfewTime: FormatCurfewTime(rentalRules?.CurfewTime),
            LivesWithLandlord: rentalRules?.LivesWithLandlord,
            AllowsPets: rentalRules?.AllowsPets,
            AllowsCooking: rentalRules?.AllowsCooking,
            VisitorPolicy: rentalRules?.VisitorPolicy,
            VisitorConditions: rentalRules?.VisitorConditions,
            TenantGenderPreference: rentalRules?.TenantGenderPreference,
            MinimumLeaseMonths: rentalRules?.MinimumLeaseMonths,
            PaymentCycleMonths: rentalRules?.PaymentCycleMonths,
            HasRentalContract: rentalRules?.HasRentalContract);
    }

    public static HouseRulesVersionDto ToDto(this HouseRulesRevision revision) =>
        new(
            RoomId: revision.RoomId,
            Version: revision.Version,
            QuietHours: revision.Policy.QuietHours,
            GuestPolicy: revision.Policy.GuestPolicy,
            CookingRules: revision.Policy.CookingRules,
            ParkingRules: revision.Policy.ParkingRules,
            AdditionalRules: revision.Policy.AdditionalRules,
            ChangeNote: revision.ChangeNote,
            UpdatedAtUtc: revision.UpdatedAtUtc,
            UpdatedByUserId: revision.UpdatedByUserId,
            AccessHoursType: revision.Policy.AccessHoursType,
            CurfewTime: FormatCurfewTime(revision.Policy.CurfewTime),
            LivesWithLandlord: revision.Policy.LivesWithLandlord,
            AllowsPets: revision.Policy.AllowsPets,
            AllowsCooking: revision.Policy.AllowsCooking,
            VisitorPolicy: revision.Policy.VisitorPolicy,
            VisitorConditions: revision.Policy.VisitorConditions,
            TenantGenderPreference: revision.Policy.TenantGenderPreference,
            MinimumLeaseMonths: revision.Policy.MinimumLeaseMonths,
            PaymentCycleMonths: revision.Policy.PaymentCycleMonths,
            HasRentalContract: revision.Policy.HasRentalContract);

    private static string? FormatCurfewTime(TimeOnly? curfewTime) =>
        curfewTime?.ToString("HH:mm", CultureInfo.InvariantCulture);
}
