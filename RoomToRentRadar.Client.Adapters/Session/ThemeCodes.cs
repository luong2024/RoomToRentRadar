namespace RoomToRentRadar.Client.Adapters.Session;

public static class ThemeCodes
{
    public const string System = "system";
    public const string Light = "light";
    public const string Dark = "dark";

    public static bool TryNormalize(string? value, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            normalized = string.Empty;
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case System:
                normalized = System;
                return true;
            case Light:
                normalized = Light;
                return true;
            case Dark:
                normalized = Dark;
                return true;
            default:
                normalized = string.Empty;
                return false;
        }
    }

    public static string NormalizeOrThrow(string? value, string paramName)
    {
        if (!TryNormalize(value, out var normalized))
        {
            throw new ArgumentException($"Unsupported theme code '{value}'. Expected 'system', 'light', or 'dark'.", paramName);
        }

        return normalized;
    }
}
