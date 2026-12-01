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
        double SortKey(Room room)
        {
            if (room.GetLocation() is not { } location) return double.PositiveInfinity;
            var distance = origin.ExactDistanceToKm(location);
            return descending ? -distance : distance;
        }

        return rooms.OrderBy(SortKey).ThenBy(room => room.Id, StringComparer.Ordinal);
    }
}
