using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Models;

/// <summary>
/// A drawable map marker: one amenity for precision 7+, or a cluster of
/// geohash-cell neighbours at lower zoom. <see cref="Category"/> is null for clusters.
/// </summary>
public sealed record MapAmenityMarker(
    double Latitude,
    double Longitude,
    int Count,
    string Title,
    string Detail,
    AmenityCategory? Category);
