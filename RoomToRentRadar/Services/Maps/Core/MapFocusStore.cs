using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>A room another screen asks the map tab to show (T05.6).</summary>
public interface IMapFocusStore
{
    void Request(GeoPoint position);

    /// <summary>The requested place, once; null when nothing is waiting.</summary>
    GeoPoint? Consume();
}

public sealed class MapFocusStore : IMapFocusStore
{
    /// <summary>The ground width of a view centred on one room.</summary>
    public const double RoomViewWidthMeters = 600;

    private GeoPoint? _requested;

    public void Request(GeoPoint position) => _requested = position;

    public GeoPoint? Consume()
    {
        var requested = _requested;
        _requested = null;
        return requested;
    }
}
