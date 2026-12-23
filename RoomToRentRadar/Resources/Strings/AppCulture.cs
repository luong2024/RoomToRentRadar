using System.Globalization;

namespace RoomToRentRadar.Resources.Strings;

public static class AppCulture
{
    public static CultureInfo Current => AppResources.Culture ?? CultureInfo.CurrentCulture;

    public static CultureInfo CurrentUI => AppResources.Culture ?? CultureInfo.CurrentUICulture;

    public static CultureInfo Resolve(CultureInfo? culture) => culture ?? Current;
}
