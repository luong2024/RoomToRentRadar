using System.Globalization;

namespace RoomToRentRadar.Converters;

/// <summary>
/// Inverts a bound bool for XAML (e.g. <c>IsBusy</c> -&gt; <c>IsEnabled</c>). The inversion is symmetric
/// for OneWay and TwoWay bindings, and any missing or non-bool input returns <c>false</c> so an unknown
/// state never enables an action or makes something visible.
/// </summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Invert(value);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Invert(value);

    private static bool Invert(object? value) => value is bool flag && !flag;
}
