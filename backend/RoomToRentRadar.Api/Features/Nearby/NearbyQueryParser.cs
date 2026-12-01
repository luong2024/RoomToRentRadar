using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Ports.Models.Nearby;

namespace RoomToRentRadar.Api.Features.Nearby;

public static class NearbyQueryParser
{
    public static bool TryParseCoordinates(
        string? latitude,
        string? longitude,
        out double parsedLatitude,
        out double parsedLongitude,
        out ProblemDetails? problem)
    {
        parsedLatitude = 0d;
        parsedLongitude = 0d;
        problem = null;

        if (string.IsNullOrWhiteSpace(latitude) || string.IsNullOrWhiteSpace(longitude))
        {
            problem = NearbyProblemFactory.InvalidQuery(
                NearbyErrorCodes.CoordinatesMissing,
                "Query parameters lat and lng are required.");
            return false;
        }

        if (!double.TryParse(latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out parsedLatitude)
            || !double.TryParse(longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out parsedLongitude))
        {
            problem = NearbyProblemFactory.InvalidQuery(
                NearbyErrorCodes.CoordinatesMissing,
                "Query parameters lat and lng must be decimal degrees.");
            return false;
        }

        if (!NearbyLimits.IsValidCoordinate(parsedLatitude, parsedLongitude))
        {
            problem = NearbyProblemFactory.InvalidQuery(
                NearbyErrorCodes.CoordinatesMissing,
                "lat must be within [-90, 90], lng within [-180, 180], and (0, 0) is not a valid location.");
            return false;
        }

        return true;
    }

    public static bool TryParseRadius(string? rawRadiusKm, out double? radiusKm, out ProblemDetails? problem)
    {
        radiusKm = null;
        problem = null;

        if (string.IsNullOrWhiteSpace(rawRadiusKm))
        {
            return true;
        }

        if (!double.TryParse(rawRadiusKm, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            problem = NearbyProblemFactory.InvalidQuery(
                NearbyErrorCodes.InvalidRadius,
                "radius_km must be a number.");
            return false;
        }

        if (!NearbyLimits.IsValidAreaRadius(parsed))
        {
            problem = NearbyProblemFactory.InvalidQuery(
                NearbyErrorCodes.InvalidRadius,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"radius_km must be between {NearbyLimits.MinRadiusKm} and {NearbyLimits.MaxRadiusKm}."));
            return false;
        }

        radiusKm = parsed;
        return true;
    }
}
