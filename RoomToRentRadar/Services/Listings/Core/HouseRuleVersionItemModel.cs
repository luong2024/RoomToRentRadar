using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>
/// Display item for one immutable house-rules version in SCR-LL-03 History (US11 AC3, BR-HR-02, US15).
/// </summary>
public sealed partial class HouseRuleVersionItemModel : ObservableObject
{
    public HouseRuleVersionItemModel(HouseRulesDto dto)
    {
        Dto = dto ?? throw new ArgumentNullException(nameof(dto));
        VersionNumber = dto.VersionNumber;
        UpdatedAtUtc = dto.UpdatedAtUtc;
        RefreshLocalizedText();
    }

    public HouseRulesDto Dto { get; }
    public int VersionNumber { get; }
    public DateTime UpdatedAtUtc { get; }

    [ObservableProperty]
    public partial string VersionBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UpdatedAtText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    public void RefreshLocalizedText()
    {
        var culture = CultureInfo.CurrentCulture;
        VersionBadgeText = $"v{VersionNumber}";

        var localTime = UpdatedAtUtc.Kind == DateTimeKind.Utc
            ? UpdatedAtUtc.ToLocalTime()
            : UpdatedAtUtc;
        UpdatedAtText = $"{CultureFormatting.FormatDate(localTime, culture)} · {CultureFormatting.FormatTime(localTime, culture)}";

        var parts = new List<string>(6);

        if (!string.IsNullOrWhiteSpace(Dto.QuietHoursStart) || !string.IsNullOrWhiteSpace(Dto.QuietHoursEnd))
        {
            var range = $"{Dto.QuietHoursStart ?? "--:--"}–{Dto.QuietHoursEnd ?? "--:--"}";
            parts.Add($"{AppResources.GetString("HouseRule_QuietHours")} {range}");
        }

        if (!string.IsNullOrWhiteSpace(Dto.CurfewTime))
        {
            parts.Add($"{AppResources.GetString("HouseRule_Curfew")} {Dto.CurfewTime}");
        }

        parts.Add($"{AppResources.GetString("HouseRule_Guests")} {FormatGuestPolicy(Dto.GuestPolicy)}");
        parts.Add(FormatCookingPolicy(Dto.CookingPolicy));
        parts.Add(AppResources.GetString(Dto.ParkingAvailable ? "HouseRule_ParkingAvailable" : "HouseRule_ParkingUnavailable"));
        parts.Add($"{AppResources.GetString("HouseRule_Pets")} {AppResources.GetString(Dto.PetsAllowed ? "HouseRule_PetsAllowed" : "HouseRule_PetsNotAllowed")}");
        parts.Add($"{AppResources.GetString("HouseRule_Smoking")} {AppResources.GetString(Dto.SmokingAllowed ? "HouseRule_SmokingAllowed" : "HouseRule_SmokingNotAllowed")}");

        SummaryText = string.Join(" · ", parts);
    }

    private static string FormatGuestPolicy(GuestPolicy policy) => policy switch
    {
        GuestPolicy.Allowed => AppResources.GetString("HouseRule_GuestsAllowed"),
        GuestPolicy.DaytimeOnly => AppResources.GetString("HouseRule_GuestsDaytimeOnly"),
        GuestPolicy.NotAllowed => AppResources.GetString("HouseRule_GuestsNotAllowed"),
        _ => string.Empty
    };

    private static string FormatCookingPolicy(CookingPolicy policy) => policy switch
    {
        CookingPolicy.Allowed => AppResources.GetString("HouseRule_CookingInRoom"),
        CookingPolicy.SharedKitchenOnly => AppResources.GetString("HouseRule_CookingShared"),
        CookingPolicy.NotAllowed => AppResources.GetString("HouseRule_CookingNotAllowed"),
        _ => string.Empty
    };
}
