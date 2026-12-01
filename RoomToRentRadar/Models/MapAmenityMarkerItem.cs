using RoomToRentRadar.Helpers;
using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.Models;

public sealed record MapAmenityMarkerItem(NearbyAmenityDto Amenity)
{
    public string Id => Amenity.Id;

    public string Name => Amenity.Name;

    public AmenityCategory Category => Amenity.Category;

    public double Lat => Amenity.Lat;

    public double Lng => Amenity.Lng;

    public double DistanceKm => Amenity.DistanceKm;

    public string CategoryLabel => AmenityCategoryLabels.Title(Amenity.Category);

    public string DistanceText => AmenityDistanceFormatter.Format(Amenity.DistanceKm);

    public string DetailText => $"{CategoryLabel} · {DistanceText}";
}
