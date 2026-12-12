using System.Globalization;
using System.Text.RegularExpressions;

namespace RoomToRentRadarUIAppiumTests.Support;

public static class DistanceParser
{
    private static readonly Regex NumberRegex = new(@"(\d+(?:[.,]\d+)?)", RegexOptions.Compiled);

    public static double ParseKm(string distanceText)
    {
        if (string.IsNullOrWhiteSpace(distanceText))
        {
            throw new AssertionException("Distance text is empty.");
        }

        var match = NumberRegex.Match(distanceText);
        if (!match.Success)
        {
            throw new AssertionException($"Could not parse numeric distance from '{distanceText}'.");
        }

        var normalized = match.Groups[1].Value.Replace(',', '.');
        if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var km))
        {
            throw new AssertionException($"Invalid numeric distance '{normalized}' in '{distanceText}'.");
        }

        return km;
    }
}
