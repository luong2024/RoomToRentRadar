using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public sealed record UpdateHouseRulesRequest(
    string QuietHours,
    string GuestPolicy,
    string CookingRules,
    string ParkingRules,
    IReadOnlyList<string>? AdditionalRules = null,
    string? ChangeNote = null,
    int? ExpectedVersion = null,
    AccessHoursType? AccessHoursType = null,
    string? CurfewTime = null,
    bool? LivesWithLandlord = null,
    bool? AllowsPets = null,
    bool? AllowsCooking = null,
    VisitorPolicy? VisitorPolicy = null,
    string? VisitorConditions = null,
    TenantGenderPreference? TenantGenderPreference = null,
    int? MinimumLeaseMonths = null,
    int? PaymentCycleMonths = null,
    bool? HasRentalContract = null);

public sealed record AssignRoomLandlordRequest(Guid LandlordId);
