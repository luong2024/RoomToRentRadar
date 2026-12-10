using System.Globalization;

namespace RoomToRentRadar.Services.Profile;

internal static class CitizenIdQrParser
{
    internal sealed record CitizenIdData(string Number, string Name, DateOnly DateOfBirth, string Address, DateOnly IssueDate);

    internal static bool TryGetName(string? value, out string name)
    {
        name = string.Empty;
        if (!TryParse(value, out var data)) return false;
        name = data!.Name;
        return true;
    }

    internal static bool TryParse(string? value, out CitizenIdData? data)
    {
        data = null;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048)
            return false;

        var parts = value.Split('|');
        if (parts.Length != 7 || parts[0].Length != 12 ||
            !parts[0].All(c => c is >= '0' and <= '9') ||
            string.IsNullOrWhiteSpace(parts[2]) || parts[2].Length > 120 ||
            parts[2].Any(char.IsControl) ||
            parts[5].Any(char.IsControl) || parts[5].Length > 500 ||
            !DateOnly.TryParseExact(parts[3], "ddMMyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var birthDate) ||
            !DateOnly.TryParseExact(parts[6], "ddMMyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var issueDate))
            return false;

        data = new(parts[0], parts[2].Trim(), birthDate, parts[5].Trim(), issueDate);
        return true;
    }
}
