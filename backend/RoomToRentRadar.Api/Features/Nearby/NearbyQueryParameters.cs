using System.ComponentModel;
using Microsoft.AspNetCore.Mvc;

namespace RoomToRentRadar.Api.Features.Nearby;

public sealed class NearbyQueryParameters
{
    [FromQuery(Name = "lat")]
    [Description("Latitude in decimal degrees. Required by the area endpoint.")]
    public string? Latitude { get; init; }

    [FromQuery(Name = "lng")]
    [Description("Longitude in decimal degrees. Required by the area endpoint.")]
    public string? Longitude { get; init; }

    [FromQuery(Name = "radius_km")]
    [Description("Search radius in kilometres from 0.5 to 5. Omit to use per-category default radii.")]
    public string? RadiusKm { get; init; }

    [FromQuery(Name = "categories")]
    [Description("Comma-separated amenity categories: education, shopping, transport, health, administration, food_leisure. Omit for all.")]
    public string? Categories { get; init; }
}
