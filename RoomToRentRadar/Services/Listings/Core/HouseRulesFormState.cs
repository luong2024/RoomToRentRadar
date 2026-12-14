using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>Selectable option for segmented policy controls in SCR-LL-03 (BR-HR-01, US15).</summary>
public sealed partial class HouseRulePolicyOption<TEnum> : ObservableObject
    where TEnum : struct, Enum
{
    public HouseRulePolicyOption(TEnum value, string labelKey)
    {
        Value = value;
        LabelKey = labelKey;
        Label = AppResources.GetString(labelKey);
    }

    public TEnum Value { get; }
    public string LabelKey { get; }

    [ObservableProperty]
    public partial string Label { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public void RefreshLabel() => Label = AppResources.GetString(LabelKey);
}

/// <summary>
/// Editable form state for SCR-LL-03 House Rules Editor (US11 AC3, UC-34, BR-HR-01).
/// Pure C# so validation and mapping are unit-tested without MAUI UI.
/// </summary>
public sealed class HouseRulesFormState
{
    public static readonly TimeSpan DefaultQuietHoursStart = new(22, 0, 0);
    public static readonly TimeSpan DefaultQuietHoursEnd = new(6, 0, 0);
    public static readonly TimeSpan DefaultCurfewTime = new(23, 0, 0);

    public bool HasQuietHours { get; set; }
    public TimeSpan QuietHoursStart { get; set; } = DefaultQuietHoursStart;
    public TimeSpan QuietHoursEnd { get; set; } = DefaultQuietHoursEnd;

    public bool HasCurfew { get; set; }
    public TimeSpan CurfewTime { get; set; } = DefaultCurfewTime;

    public GuestPolicy GuestPolicy { get; set; } = GuestPolicy.DaytimeOnly;
    public string GuestPolicyNote { get; set; } = string.Empty;

    public CookingPolicy CookingPolicy { get; set; } = CookingPolicy.SharedKitchenOnly;

    public bool ParkingAvailable { get; set; } = true;
    public string ParkingRules { get; set; } = string.Empty;

    public bool PetsAllowed { get; set; }
    public bool SmokingAllowed { get; set; }
    public string OtherRules { get; set; } = string.Empty;

    public static IReadOnlyList<HouseRulePolicyOption<GuestPolicy>> CreateGuestPolicyOptions() =>
    [
        new(GuestPolicy.Allowed, "HouseRule_GuestsAllowed"),
        new(GuestPolicy.DaytimeOnly, "HouseRule_GuestsDaytimeOnly"),
        new(GuestPolicy.NotAllowed, "HouseRule_GuestsNotAllowed")
    ];

    public static IReadOnlyList<HouseRulePolicyOption<CookingPolicy>> CreateCookingPolicyOptions() =>
    [
        new(CookingPolicy.Allowed, "HouseRule_CookingInRoom"),
        new(CookingPolicy.SharedKitchenOnly, "HouseRule_CookingShared"),
        new(CookingPolicy.NotAllowed, "HouseRule_CookingNotAllowed")
    ];

    public void LoadFrom(HouseRulesDto? dto)
    {
        if (dto is null)
        {
            Reset();
            return;
        }

        var hasStart = TryParseTimeOfDay(dto.QuietHoursStart, out var start);
        var hasEnd = TryParseTimeOfDay(dto.QuietHoursEnd, out var end);
        HasQuietHours = hasStart || hasEnd;
        QuietHoursStart = hasStart ? start : DefaultQuietHoursStart;
        QuietHoursEnd = hasEnd ? end : DefaultQuietHoursEnd;

        HasCurfew = TryParseTimeOfDay(dto.CurfewTime, out var curfew);
        CurfewTime = HasCurfew ? curfew : DefaultCurfewTime;

        GuestPolicy = Enum.IsDefined(dto.GuestPolicy) ? dto.GuestPolicy : GuestPolicy.DaytimeOnly;
        GuestPolicyNote = dto.GuestPolicyNote ?? string.Empty;

        CookingPolicy = Enum.IsDefined(dto.CookingPolicy) ? dto.CookingPolicy : CookingPolicy.SharedKitchenOnly;

        ParkingAvailable = dto.ParkingAvailable;
        ParkingRules = dto.ParkingRules ?? string.Empty;

        PetsAllowed = dto.PetsAllowed;
        SmokingAllowed = dto.SmokingAllowed;
        OtherRules = dto.OtherRules ?? string.Empty;
    }

    public void Reset()
    {
        HasQuietHours = false;
        QuietHoursStart = DefaultQuietHoursStart;
        QuietHoursEnd = DefaultQuietHoursEnd;
        HasCurfew = false;
        CurfewTime = DefaultCurfewTime;
        GuestPolicy = GuestPolicy.DaytimeOnly;
        GuestPolicyNote = string.Empty;
        CookingPolicy = CookingPolicy.SharedKitchenOnly;
        ParkingAvailable = true;
        ParkingRules = string.Empty;
        PetsAllowed = false;
        SmokingAllowed = false;
        OtherRules = string.Empty;
    }

    private static bool TryParseTimeOfDay(string? raw, out TimeSpan result)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            result = default;
            return false;
        }

        return TimeSpan.TryParseExact(raw.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out result)
               && result >= TimeSpan.Zero
               && result < TimeSpan.FromDays(1);
    }
}
