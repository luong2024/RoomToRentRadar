using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Services.Maps.Core;

// What the map page and the RoomMap control exchange. Nothing here knows the map library (ADR-006).

/// <summary>Everything drawn on top of the map tiles.</summary>
public sealed record MapScene
{
    public static MapScene Empty { get; } = new();

    public MapMarker? Campus { get; init; }

    public GeoPoint? UserPosition { get; init; }

    /// <summary>The points of the drawn area or quick radius, in drawing order.</summary>
    public IReadOnlyList<GeoPoint> AreaPoints { get; init; } = [];

    /// <summary>True fills the area; false draws an open line while the user is still tapping.</summary>
    public bool IsAreaClosed { get; init; }

    /// <summary>Shows a handle on every point (drawing mode).</summary>
    public bool ShowAreaPoints { get; init; }

    /// <summary>A touch that starts on a point of the area drags that point, not the map (UC-06 A5).</summary>
    public bool CanDragPoints { get; init; }

    /// <summary>A searched area is being reshaped: the price pins make way until the user is done.</summary>
    public bool IsEditingArea { get; init; }

    public bool IsAreaInvalid { get; init; }

    /// <summary>The rooms found by the shown search.</summary>
    public IReadOnlyList<MapPin> Pins { get; init; } = [];

    public string? SelectedRoomId { get; init; }

    /// <summary>The pin of the listing editor's location step (SCR-LL-02, UC-30).</summary>
    public MapMarker? DroppedPin { get; init; }

    /// <summary>A touch that starts on the dropped pin drags the pin, not the map.</summary>
    public bool CanDragDroppedPin { get; init; }

    /// <summary>Active turn-by-turn or route-preview overlay (SCR-MAP-02, T05.4).</summary>
    public MapRouteScene? Route { get; init; }
}

public sealed record MapRouteScene(
    IReadOnlyList<GeoPoint> Path,
    int TraversedSegmentIndex,
    GeoPoint? TraversedSplitPoint,
    GeoPoint Destination,
    string DestinationLabel,
    bool IsFallback,
    bool IsNavigating,
    double? HeadingDegrees,
    bool FollowUser,
    long CameraFitVersion);

public sealed record MapMarker(GeoPoint Position, string Label);

/// <summary>
/// A request to move the camera so that <paramref name="WidthMeters"/> of ground fits across the map.
/// <paramref name="Version"/> makes a repeated request to the same place count as new.
/// </summary>
public sealed record MapCamera(GeoPoint Center, double WidthMeters, long Version);

/// <summary>A single tap; <paramref name="ToleranceMeters"/> is the touch radius at the current zoom.</summary>
public sealed record MapTap(GeoPoint Position, double ToleranceMeters);

/// <summary>A point of the area that was dragged and let go at <paramref name="Position"/>.</summary>
public sealed record MapPointMove(int Index, GeoPoint Position);

/// <summary>The rectangle of ground currently on screen (the map never rotates).</summary>
public sealed record MapViewport(GeoPoint SouthWest, GeoPoint NorthEast)
{
    public GeoPoint Center => new(
        (SouthWest.Latitude + NorthEast.Latitude) / 2.0,
        (SouthWest.Longitude + NorthEast.Longitude) / 2.0);
}
