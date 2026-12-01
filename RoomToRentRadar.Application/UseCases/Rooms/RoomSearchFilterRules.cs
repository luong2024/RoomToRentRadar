using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;

namespace RoomToRentRadar.Application.UseCases.Rooms;

/// <summary>
/// BR-SRCH-01 / BR-SRCH-02: the rent, area and distance rules shared by the list search
/// (<c>searchRooms</c>) and the drawn area search (<c>searchRoomsInArea</c>), so both reject the same
/// input with the same error code.
/// </summary>
internal static class RoomSearchFilterRules
{
    public static void Validate(
        long? minRentVnd,
        long? maxRentVnd,
        double? minAreaM2,
        double? maxAreaM2,
        double? maxDistanceKm)
    {
        ValidateRentRange(minRentVnd, maxRentVnd);
        ValidateAreaRange(minAreaM2, maxAreaM2);
        ValidateDistance(maxDistanceKm);
    }

    private static void ValidateRentRange(long? minRentVnd, long? maxRentVnd)
    {
        if (minRentVnd is < 0 || maxRentVnd is < 0)
        {
            throw new DomainValidationException("Rent filters cannot be negative.", "INVALID_PRICE_RANGE");
        }

        if (minRentVnd.HasValue && maxRentVnd.HasValue && minRentVnd.Value > maxRentVnd.Value)
        {
            throw new DomainValidationException("MinRentVnd cannot be greater than MaxRentVnd.", "INVALID_PRICE_RANGE");
        }
    }

    private static void ValidateAreaRange(double? minAreaM2, double? maxAreaM2)
    {
        if ((minAreaM2.HasValue && !IsValidArea(minAreaM2.Value)) ||
            (maxAreaM2.HasValue && !IsValidArea(maxAreaM2.Value)))
        {
            throw new DomainValidationException(
                "Area filters must be finite numbers greater than or equal to 0.", "INVALID_AREA_RANGE");
        }

        if (minAreaM2.HasValue && maxAreaM2.HasValue && minAreaM2.Value > maxAreaM2.Value)
        {
            throw new DomainValidationException("MinAreaM2 cannot be greater than MaxAreaM2.", "INVALID_AREA_RANGE");
        }
    }

    private static bool IsValidArea(double areaM2) => double.IsFinite(areaM2) && areaM2 >= 0;

    private static void ValidateDistance(double? maxDistanceKm)
    {
        if (!maxDistanceKm.HasValue)
        {
            return;
        }

        var distance = maxDistanceKm.Value;
        if (!double.IsFinite(distance) ||
            distance < RoomSearchRequest.MinDistanceKm ||
            distance > RoomSearchRequest.MaxDistanceKmAllowed)
        {
            throw new DomainValidationException(
                $"MaxDistanceKm must be between {RoomSearchRequest.MinDistanceKm} and {RoomSearchRequest.MaxDistanceKmAllowed} km.",
                "INVALID_DISTANCE_RANGE");
        }
    }
}
