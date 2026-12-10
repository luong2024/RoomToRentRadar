using System.Globalization;

namespace RoomToRentRadar.Client.Adapters.Session;

/// <summary>
/// Normalizes and maps the supported UI language codes (<c>en</c> / <c>vi</c>, BR-I18N-01).
/// </summary>
public static class LanguageCodes
{
    public const string English = "en";
    public const string Vietnamese = "vi";

    public const string EnglishCultureName = "en-US";
    public const string VietnameseCultureName = "vi-VN";

    public static bool TryNormalize(string? value, out string normalized)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            var trimmed = value.Trim();
            if (trimmed.Equals(English, StringComparison.OrdinalIgnoreCase) ||
                (trimmed.StartsWith("en-", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 3))
            {
                normalized = English;
                return true;
            }

            if (trimmed.Equals(Vietnamese, StringComparison.OrdinalIgnoreCase) ||
                (trimmed.StartsWith("vi-", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 3))
            {
                normalized = Vietnamese;
                return true;
            }
        }

        normalized = string.Empty;
        return false;
    }

    public static string NormalizeOrThrow(string? value, string paramName = "code")
    {
        if (TryNormalize(value, out var normalized))
        {
            return normalized;
        }

        throw new ArgumentException($"Unsupported language code '{value}'.", paramName);
    }

    public static string ToCultureName(string languageCode) =>
        string.Equals(languageCode, Vietnamese, StringComparison.OrdinalIgnoreCase)
            ? VietnameseCultureName
            : EnglishCultureName;

    public static string FromDeviceCulture(CultureInfo? culture) =>
        culture?.TwoLetterISOLanguageName.Equals(Vietnamese, StringComparison.OrdinalIgnoreCase) == true
            ? Vietnamese
            : English;
}
