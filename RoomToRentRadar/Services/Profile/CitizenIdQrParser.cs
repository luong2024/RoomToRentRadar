using System.Globalization;

namespace RoomToRentRadar.Services.Profile;

internal static class CitizenIdQrParser
{
    internal static bool TryGetName(string? value, out string name)
    {
        name = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048)
            return false;

        var parts = value.Split('|');
        if (parts.Length != 7 || parts[0].Length != 12 ||
            !parts[0].All(c => c is >= '0' and <= '9') ||
            string.IsNullOrWhiteSpace(parts[2]) || parts[2].Length > 120 ||
            parts[2].Any(char.IsControl) ||
            !DateOnly.TryParseExact(parts[3], "ddMMyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ||
            !DateOnly.TryParseExact(parts[6], "ddMMyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return false;

        name = parts[2].Trim();
        return true;
    }
}
