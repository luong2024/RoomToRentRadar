using System.Text.Json.Serialization;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Requests.Listings;

/// <summary>Matches <c>UpdateHouseRulesRequest</c> in <c>docs/api/openapi.yaml</c> 1:1 (a $ref alias of HouseRulesFields).</summary>
public sealed record UpdateHouseRulesRequest(
    string? QuietHoursStart,
    string? QuietHoursEnd,
    string? CurfewTime,
    [property: JsonRequired] GuestPolicy GuestPolicy,
    string? GuestPolicyNote,
    [property: JsonRequired] CookingPolicy CookingPolicy,
    [property: JsonRequired] bool ParkingAvailable,
    string? ParkingRules,
    [property: JsonRequired] bool PetsAllowed,
    [property: JsonRequired] bool SmokingAllowed,
    string? OtherRules
);