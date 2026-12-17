namespace RoomToRentRadar.Services.Device.Core;

public sealed record SnackbarVisualConfig(
    string BackgroundHex,
    string TextHex,
    string ActionTextHex,
    double CornerRadius)
{
    private const double DefaultCornerRadius = 12;
    private const string LightBackgroundFallback = "#134E4A";
    private const string DarkBackgroundFallback = "#232E2A";
    private const string LightTextFallback = "#FFFFFF";
    private const string DarkTextFallback = "#F5F3EF";
    private const string ActionTextFallback = "#2DD4BF";

    public static SnackbarVisualConfig Resolve(bool isDark, Func<string, string?> lookupColorHex)
    {
        ArgumentNullException.ThrowIfNull(lookupColorHex);

        var background = isDark
            ? ResolveOrFallback(lookupColorHex, "SurfaceElevatedDark", DarkBackgroundFallback)
            : ResolveOrFallback(lookupColorHex, "ActionPrimaryLight", LightBackgroundFallback);

        var text = isDark
            ? ResolveOrFallback(lookupColorHex, "TextPrimaryDark", DarkTextFallback)
            : ResolveOrFallback(lookupColorHex, "TextInverseLight", LightTextFallback);

        var actionText = ResolveOrFallback(lookupColorHex, "TextBrandDark", ActionTextFallback);

        return new SnackbarVisualConfig(background, text, actionText, DefaultCornerRadius);
    }

    private static string ResolveOrFallback(Func<string, string?> lookupColorHex, string key, string fallback)
    {
        var value = lookupColorHex(key);
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }
}
