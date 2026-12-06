using System.Globalization;
using RoomToRentRadar.Helpers;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Models;

public sealed record MapAmenityMarkerItem(NearbyAmenityItemDto Amenity)
{
    public string Id { get; } = string.Create(
        CultureInfo.InvariantCulture,
        $"{Amenity.Category}:{Amenity.Latitude:0.#####}:{Amenity.Longitude:0.#####}:{Amenity.Name}");

    public string Name => Amenity.Name;

    public AmenityCategory Category => Amenity.Category;

    public double Lat => Amenity.Latitude;

    public double Lng => Amenity.Longitude;

    public double DistanceKm => Amenity.DistanceM / 1000d;

    public string CategoryLabel => AmenityCategoryLabels.Get(Amenity.Category);

    public string DistanceText => AmenityDistanceFormatter.Format(DistanceKm);

    public string DetailText => $"{CategoryLabel} · {DistanceText}";
}
