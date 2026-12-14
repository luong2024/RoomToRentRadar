using System.Globalization;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;

namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>
/// Maps a validated <see cref="HouseRulesFormState"/> to <see cref="UpdateHouseRulesRequest"/> (BR-HR-01).
/// </summary>
public static class HouseRulesRequestMapper
{
    public static UpdateHouseRulesRequest Map(HouseRulesFormState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (!Enum.IsDefined(state.GuestPolicy))
        {
            throw new ArgumentException("GuestPolicy must be a valid enum value.", nameof(state));
        }

        if (!Enum.IsDefined(state.CookingPolicy))
        {
            throw new ArgumentException("CookingPolicy must be a valid enum value.", nameof(state));
        }

        return new UpdateHouseRulesRequest(
            QuietHoursStart: state.HasQuietHours ? FormatTimeOfDay(state.QuietHoursStart) : null,
            QuietHoursEnd: state.HasQuietHours ? FormatTimeOfDay(state.QuietHoursEnd) : null,
            CurfewTime: state.HasCurfew ? FormatTimeOfDay(state.CurfewTime) : null,
            GuestPolicy: state.GuestPolicy,
            GuestPolicyNote: NullIfEmpty(state.GuestPolicyNote),
            CookingPolicy: state.CookingPolicy,
            ParkingAvailable: state.ParkingAvailable,
            ParkingRules: NullIfEmpty(state.ParkingRules),
            PetsAllowed: state.PetsAllowed,
            SmokingAllowed: state.SmokingAllowed,
            OtherRules: NullIfEmpty(state.OtherRules));
    }

    private static string FormatTimeOfDay(TimeSpan value)
    {
        if (value < TimeSpan.Zero || value >= TimeSpan.FromDays(1))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Time of day must be between 00:00 and 23:59.");
        }

        return value.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
