using System.Text.Json.Serialization;

namespace RoomToRentRadar.Ports.Contracts.Responses.Rooms;

/// <summary>
/// Matches <c>GeoPointDto</c> in <c>docs/api/openapi.yaml</c> 1:1. Both coordinates are required, so
/// JSON that leaves one out is rejected instead of being read as 0.
/// </summary>
public sealed record GeoPointDto(
    [property: JsonRequired] double Latitude,
    [property: JsonRequired] double Longitude
);
