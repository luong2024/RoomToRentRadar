using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace RoomToRentRadar.UseCases.Amenities;

/// <summary>
/// Standard geohash encoding. Precision 7 produces cells of roughly 153 m x 153 m,
/// which is the rounding used by the nearby-amenities SQLite cache.
/// </summary>
public static class GeoCellKey
{
    public const int Precision = 7;

    private const string Base32 = "0123456789bcdefghjkmnpqrstuvwxyz";

    public static string Encode(double latitude, double longitude)
    {
        var latMin = -90d;
        var latMax = 90d;
        var lngMin = -180d;
        var lngMax = 180d;

        var buffer = new char[Precision];
        var bits = 0;
        var current = 0;
        var even = true;
        var position = 0;

        while (position < Precision)
        {
            if (even)
            {
                var mid = (lngMin + lngMax) / 2d;
                if (longitude >= mid)
                {
                    current = (current << 1) | 1;
                    lngMin = mid;
                }
                else
                {
                    current <<= 1;
                    lngMax = mid;
                }
            }
            else
            {
                var mid = (latMin + latMax) / 2d;
                if (latitude >= mid)
                {
                    current = (current << 1) | 1;
                    latMin = mid;
                }
                else
                {
                    current <<= 1;
                    latMax = mid;
                }
            }

            even = !even;

            if (++bits == 5)
            {
                buffer[position++] = Base32[current];
                bits = 0;
                current = 0;
            }
        }

        return new string(buffer);
    }

    /// <summary>
    /// Cache key of one search plan: geohash cell, radius and a hash of the
    /// (sorted) category type set, so configuration changes never reuse stale rows.
    /// </summary>
    public static string CreateCacheKey(
        string cell,
        double radiusKm,
        IReadOnlyList<string> includedTypes)
    {
        var normalizedTypes = includedTypes
            .Select(type => type.Trim().ToLowerInvariant())
            .Where(type => type.Length > 0)
            .OrderBy(type => type, StringComparer.Ordinal);

        var typeHash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(',', normalizedTypes))));

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{cell}:{radiusKm:0.###}:{typeHash[..16].ToLowerInvariant()}");
    }
}
