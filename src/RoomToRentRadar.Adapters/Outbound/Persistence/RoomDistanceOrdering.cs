using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Adapters.Outbound.Persistence;

internal static class RoomDistanceOrdering
{
    public static bool IsRequested(SearchRoomsQuery query) =>
        query.Latitude.HasValue && query.Longitude.HasValue &&
        query.SortBy?.Trim().ToLowerInvariant() is "distanceasc" or "distance_asc" or "distancedesc" or "distance_desc";

    public static IEnumerable<Room> Apply(IEnumerable<Room> rooms, SearchRoomsQuery query)
    {
        var origin = new GeoLocation(query.Latitude!.Value, query.Longitude!.Value);
        var descending = query.SortBy!.Trim().EndsWith("desc", StringComparison.OrdinalIgnoreCase);
        return rooms.OrderBy(room => SortKey(origin, room.GetLocation(), descending))
            .ThenBy(room => room.Id, StringComparer.Ordinal);
    }

    internal static double SortKey(GeoLocation origin, GeoLocation? location, bool descending)
    {
        if (location is null) return double.PositiveInfinity;
        var distance = origin.ExactDistanceToKm(location.Value);
        return descending ? -distance : distance;
    }
}
