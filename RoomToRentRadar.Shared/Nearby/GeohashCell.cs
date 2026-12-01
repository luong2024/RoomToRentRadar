namespace RoomToRentRadar.Shared.Nearby;

/// <summary>
/// Geohash encode/decode used to bucket nearby requests into cache cells. Precision 7
/// is roughly a 153 m x 153 m cell, small enough that shared cells stay local. The app
/// also clusters map markers by cell prefix, so the encoder lives in Shared.
/// </summary>
public static class GeohashCell
{
    public const int DefaultPrecision = 7;

    private const string Base32 = "0123456789bcdefghjkmnpqrstuvwxyz";

    public static string Encode(double latitude, double longitude, int precision = DefaultPrecision)
    {
        if (latitude is < -90d or > 90d)
        {
            throw new ArgumentOutOfRangeException(nameof(latitude), latitude, "Latitude must be within [-90, 90].");
        }

        if (longitude is < -180d or > 180d)
        {
            throw new ArgumentOutOfRangeException(nameof(longitude), longitude, "Longitude must be within [-180, 180].");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(precision, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(precision, 12);

        double latitudeMin = -90d, latitudeMax = 90d, longitudeMin = -180d, longitudeMax = 180d;
        var hash = new char[precision];
        var isEvenBit = true;
        var bits = 0;
        var value = 0;
        var index = 0;

        while (index < precision)
        {
            if (isEvenBit)
            {
                var middle = (longitudeMin + longitudeMax) / 2d;
                var above = longitude >= middle;
                value = (value << 1) | (above ? 1 : 0);
                if (above)
                {
                    longitudeMin = middle;
                }
                else
                {
                    longitudeMax = middle;
                }
            }
            else
            {
                var middle = (latitudeMin + latitudeMax) / 2d;
                var above = latitude >= middle;
                value = (value << 1) | (above ? 1 : 0);
                if (above)
                {
                    latitudeMin = middle;
                }
                else
                {
                    latitudeMax = middle;
                }
            }

            isEvenBit = !isEvenBit;

            if (++bits == 5)
            {
                hash[index++] = Base32[value];
                bits = 0;
                value = 0;
            }
        }

        return new string(hash);
    }

    /// <summary>Centre of the cell, used as the provider query point so neighbouring anchors share a request.</summary>
    public static (double Latitude, double Longitude) DecodeCenter(string geohash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(geohash);

        double latitudeMin = -90d, latitudeMax = 90d, longitudeMin = -180d, longitudeMax = 180d;
        var isEvenBit = true;

        foreach (var character in geohash)
        {
            var value = Base32.IndexOf(char.ToLowerInvariant(character));
            if (value < 0)
            {
                throw new ArgumentException($"Invalid geohash character '{character}'.", nameof(geohash));
            }

            for (var mask = 16; mask > 0; mask >>= 1)
            {
                var set = (value & mask) != 0;
                if (isEvenBit)
                {
                    var middle = (longitudeMin + longitudeMax) / 2d;
                    if (set)
                    {
                        longitudeMin = middle;
                    }
                    else
                    {
                        longitudeMax = middle;
                    }
                }
                else
                {
                    var middle = (latitudeMin + latitudeMax) / 2d;
                    if (set)
                    {
                        latitudeMin = middle;
                    }
                    else
                    {
                        latitudeMax = middle;
                    }
                }

                isEvenBit = !isEvenBit;
            }
        }

        return ((latitudeMin + latitudeMax) / 2d, (longitudeMin + longitudeMax) / 2d);
    }
}
