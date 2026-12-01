using System.Globalization;
using Fonts;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Pages.Controls.MapPanels;

/// <summary>The Fluent icon of a turn. A left turn reuses the right turn's icon, mirrored.</summary>
public sealed class ManeuverGlyphConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ManeuverType maneuver
            ? maneuver switch
            {
                ManeuverType.TurnLeft or ManeuverType.TurnRight => FluentUI.arrow_turn_right_24_regular,
                ManeuverType.SharpLeft => FluentUI.arrow_turn_left_down_20_regular,
                ManeuverType.SharpRight => FluentUI.arrow_turn_right_down_20_regular,
                ManeuverType.SlightLeft or ManeuverType.KeepLeft => FluentUI.arrow_up_left_24_regular,
                ManeuverType.SlightRight or ManeuverType.KeepRight => FluentUI.arrow_up_right_24_regular,
                ManeuverType.EnterRoundabout => FluentUI.arrow_repeat_all_24_regular,
                ManeuverType.UTurn => FluentUI.arrow_hook_down_left_24_regular,
                ManeuverType.Arrive => FluentUI.flag_24_regular,
                _ => FluentUI.arrow_up_24_regular
            }
            : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>-1 where the icon must be mirrored, otherwise 1.</summary>
public sealed class ManeuverMirrorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ManeuverType.TurnLeft ? -1.0 : 1.0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
