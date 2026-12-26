using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Services.Maps.Core;

public static class CampusDefaults
{
    public const double IctuLatitude = 21.5851;
    public const double IctuLongitude = 105.8066;
    public static readonly GeoPoint IctuPosition = new(IctuLatitude, IctuLongitude);
}
