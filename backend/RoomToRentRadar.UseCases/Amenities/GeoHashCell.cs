using System.Globalization;
using System.Text;

namespace RoomToRentRadar.UseCases.Amenities;

/// <summary>
/// Geohash computation for the amenity cache cell (US16 AC4). Seven base-32
/// characters encode a cell of approximately 153 m x 153 m — the "about 150 m"
/// cell the requirement asks for.
/// </summary>
public static class GeoHashCell
{
    public const int Precision = 7;

    private const string Base32 = "0123456789bcdefghjkmnpqrstuvwxyz";

    public static string CellFor(double lat, double lng)
    {
        var latMin = -90d;
        var latMax = 90d;
        var lngMin = -180d;
        var lngMax = 180d;
        var bit = 0;
        var character = 0;
        var evenBit = true;
        var cell = new StringBuilder(Precision);

        while (cell.Length < Precision)
        {
            if (evenBit)
            {
                var mid = (lngMin + lngMax) / 2d;
                if (lng >= mid)
                {
                    character = character << 1 | 1;
                    lngMin = mid;
                }
                else
                {
                    character <<= 1;
                    lngMax = mid;
                }
            }
            else
            {
                var mid = (latMin + latMax) / 2d;
                if (lat >= mid)
                {
                    character = character << 1 | 1;
                    latMin = mid;
                }
                else
                {
                    character <<= 1;
                    latMax = mid;
                }
            }

            evenBit = !evenBit;

            if (++bit == 5)
            {
                cell.Append(Base32[character]);
                bit = 0;
                character = 0;
            }
        }

        return cell.ToString();
    }
}

/// <summary>
/// Cache key for one provider request: rounded geohash cell plus radius plus a
/// stable hash of the requested provider-type set (US16 AC4).
/// </summary>
public static class PlacesCacheKey
{
    public static string For(string cell, int radiusMeters, string typesHash)
        => string.Create(CultureInfo.InvariantCulture, $"{cell}|{radiusMeters}|{typesHash}");

    /// <summary>
    /// FNV-1a over the sorted, comma-joined type list, so the hash is stable
    /// across processes and insensitive to request ordering.
    /// </summary>
    public static string HashTypes(IReadOnlyList<string> types)
    {
        var ordering = types.OrderBy(type => type, StringComparer.Ordinal);
        var hash = 14695981039346656037UL;
        foreach (var type in ordering)
        {
            foreach (var character in type)
            {
                hash = unchecked((hash ^ character) * 1099511628211UL);
            }

            hash = unchecked((hash ^ '|') * 1099511628211UL);
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }
}
