using System.Text.Json.Serialization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Ports.Contracts.Requests.Rooms;

/// <summary>Matches <c>DirectionsRequest</c> in <c>docs/api/openapi.yaml</c> 1:1 (US05, UC-18).</summary>
public sealed record DirectionsRequest(
    [property: JsonRequired] GeoPointDto Origin,
    [property: JsonRequired] TravelMode Mode
);
