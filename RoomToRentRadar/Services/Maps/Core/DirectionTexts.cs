using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>Localized turn instructions, route summaries, durations, distances, and arrival times (D10, BR-DIR-01).</summary>
public static class DirectionTexts
{
    public static string FormatDuration(int durationSeconds, CultureInfo? culture = null)
    {
        var effective = EffectiveCulture(culture);
        if (durationSeconds <= 0)
        {
            return Format("Dir_DurationMinutes", effective, 0);
        }

        var totalMinutes = Math.Max(1, (int)Math.Round(durationSeconds / 60.0));
        if (totalMinutes < 60)
        {
            return Format("Dir_DurationMinutes", effective, totalMinutes);
        }

        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        return minutes == 0
            ? Format("Dir_DurationHours", effective, hours)
            : Format("Dir_DurationHoursMinutes", effective, hours, minutes);
    }

    public static string FormatDistance(int distanceMeters, CultureInfo? culture = null)
    {
        var effective = EffectiveCulture(culture);
        var meters = Math.Max(0, distanceMeters);
        // Rounded first, so that 998 m reads as 1 km and not as 1000 m.
        var rounded = meters < 100 ? meters : (int)(Math.Round(meters / 10.0) * 10);
        // docs/ui-ux-spec.md §6, route distance: metres under 1 km, otherwise kilometres with 1 decimal.
        return rounded < 1000
            ? Format("Dir_DistanceMeters", effective, rounded)
            : Format("Dir_DistanceKilometers", effective, (meters / 1000.0).ToString("0.#", effective));
    }

    public static string FormatSummary(IReadOnlyList<DirectionStepDto> steps, CultureInfo? culture = null)
    {
        var effective = EffectiveCulture(culture);
        var topTwo = steps
            .Where(s => HasStreet(s.StreetName))
            .GroupBy(s => s.StreetName!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select((g, order) => new { Name = g.First().StreetName!.Trim(), Total = g.Sum(x => x.DistanceMeters), Order = order })
            .OrderByDescending(x => x.Total)
            .ThenBy(x => x.Order)
            .Take(2)
            .Select(x => x.Name)
            .ToArray();

        return topTwo.Length switch
        {
            >= 2 => Format("Dir_SummaryViaTwo", effective, topTwo[0], topTwo[1]),
            1 => Format("Dir_SummaryViaOne", effective, topTwo[0]),
            _ => AppResources.GetString("Dir_SummaryFastest", effective)
        };
    }

    public static string FormatStepInstruction(DirectionStepDto step, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(step);
        var effective = EffectiveCulture(culture);
        var street = HasStreet(step.StreetName) ? step.StreetName!.Trim() : null;

        if (step.Maneuver == ManeuverType.Arrive)
        {
            return AppResources.GetString("Dir_Step_Arrive", effective);
        }

        if (step.Maneuver == ManeuverType.EnterRoundabout && step.RoundaboutExit is > 0 and var exit)
        {
            return street is not null
                ? Format("Dir_Step_EnterRoundaboutExitOn", effective, exit, street)
                : Format("Dir_Step_EnterRoundaboutExit", effective, exit);
        }

        var keyPrefix = step.Maneuver switch
        {
            ManeuverType.TurnLeft => "Dir_Step_TurnLeft",
            ManeuverType.TurnRight => "Dir_Step_TurnRight",
            ManeuverType.SharpLeft => "Dir_Step_SharpLeft",
            ManeuverType.SharpRight => "Dir_Step_SharpRight",
            ManeuverType.SlightLeft => "Dir_Step_SlightLeft",
            ManeuverType.SlightRight => "Dir_Step_SlightRight",
            ManeuverType.Continue => "Dir_Step_Continue",
            ManeuverType.EnterRoundabout => "Dir_Step_EnterRoundabout",
            ManeuverType.ExitRoundabout => "Dir_Step_ExitRoundabout",
            ManeuverType.UTurn => "Dir_Step_UTurn",
            ManeuverType.Depart => "Dir_Step_Depart",
            ManeuverType.KeepLeft => "Dir_Step_KeepLeft",
            ManeuverType.KeepRight => "Dir_Step_KeepRight",
            _ => "Dir_Step_Continue"
        };

        return street is not null
            ? Format($"{keyPrefix}On", effective, street)
            : AppResources.GetString(keyPrefix, effective);
    }

    public static string FormatThenInstruction(DirectionStepDto followingStep, int distanceMeters, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(followingStep);
        var effective = EffectiveCulture(culture);
        var action = followingStep.Maneuver == ManeuverType.Arrive
            ? AppResources.GetString("Dir_ThenArriveClause", effective)
            : LowercaseFirst(FormatStepInstruction(followingStep, effective), effective);
        return Format("Dir_ThenFormat", effective, action, FormatDistance(distanceMeters, effective));
    }

    public static string FormatArrivalTime(DateTimeOffset now, int remainingSeconds, CultureInfo? culture = null)
    {
        var effective = EffectiveCulture(culture);
        var eta = now.AddSeconds(Math.Max(0, remainingSeconds)).ToString("HH:mm", effective);
        return Format("Dir_ArriveAt", effective, eta);
    }

    private static bool HasStreet(string? streetName) =>
        !string.IsNullOrWhiteSpace(streetName) && !string.Equals(streetName.Trim(), "-", StringComparison.Ordinal);

    private static string LowercaseFirst(string text, CultureInfo culture) =>
        string.IsNullOrEmpty(text) ? text : char.ToLower(text[0], culture) + text[1..];

    private static CultureInfo EffectiveCulture(CultureInfo? culture) =>
        culture ?? AppResources.Culture ?? CultureInfo.CurrentCulture;

    private static string Format(string key, CultureInfo culture, params object[] args) =>
        string.Format(culture, AppResources.GetString(key, culture), args);
}
