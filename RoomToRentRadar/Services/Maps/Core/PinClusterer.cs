using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>A room on the map: where it is, the short price written on its pin, and its rating tier.</summary>
public sealed record MapPin(
    string RoomId,
    GeoPoint Position,
    string Label,
    RatingTier RatingTier = RatingTier.Unrated);

/// <summary>
/// What the map draws in one spot: the price pin of one room, or a bubble counting rooms whose pins
/// would hide each other.
/// </summary>
public sealed record PinCluster(IReadOnlyList<MapPin> Pins, bool IsSelected = false)
{
    /// <summary>Rooms closer together than this stay under one bubble at any zoom.</summary>
    public const double SplitExtentMeters = 20;

    // Zooming into a bubble leaves room around its rooms, without going closer than the tiles go.
    private const double ZoomPadding = 2.5;
    private const double MinimumZoomWidthMeters = 80;

    public int Count => Pins.Count;

    /// <summary>The first room's place, so that bubbles never move closer than a pin's size.</summary>
    public GeoPoint Position => Pins[0].Position;

    public GeoPoint Center => new(
        (Pins.Min(p => p.Position.Latitude) + Pins.Max(p => p.Position.Latitude)) / 2.0,
        (Pins.Min(p => p.Position.Longitude) + Pins.Max(p => p.Position.Longitude)) / 2.0);

    /// <summary>The longer side of the rectangle around the rooms.</summary>
    public double ExtentMeters
    {
        get
        {
            var (east, north) = MapGeometry.OffsetMeters(
                new GeoPoint(Pins.Min(p => p.Position.Latitude), Pins.Min(p => p.Position.Longitude)),
                new GeoPoint(Pins.Max(p => p.Position.Latitude), Pins.Max(p => p.Position.Longitude)));
            return Math.Max(east, north);
        }
    }

    /// <summary>True when zooming in can pull the rooms apart.</summary>
    public bool CanSplit => ExtentMeters >= SplitExtentMeters;

    public double ZoomWidthMeters => Math.Max(ExtentMeters * ZoomPadding, MinimumZoomWidthMeters);
}

/// <summary>Merges the pins that would overlap at the current zoom (SCR-MAP-01).</summary>
public static class PinClusterer
{
    // The screen space a price pin covers.
    public const double PinWidthDips = 68;
    public const double PinHeightDips = 40;

    /// <summary>
    /// Groups pins in the order given. The selected room always keeps its own pin and comes last, so
    /// that it is drawn on top.
    /// </summary>
    /// <param name="metersPerDip">Ground metres under one screen unit; anything not positive groups nothing.</param>
    public static IReadOnlyList<PinCluster> Group(
        IReadOnlyList<MapPin> pins, double metersPerDip, string? selectedRoomId = null)
    {
        var width = double.IsFinite(metersPerDip) && metersPerDip > 0 ? PinWidthDips * metersPerDip : 0;
        var height = width * PinHeightDips / PinWidthDips;
        var groups = new List<List<MapPin>>();
        MapPin? selected = null;

        foreach (var pin in pins)
        {
            if (selected is null && pin.RoomId == selectedRoomId)
            {
                selected = pin;
                continue;
            }

            // At most 200 pins (BR-SRCH-07), so comparing with every group is cheap.
            var home = groups.Find(group => Overlap(group[0].Position, pin.Position, width, height));
            if (home is null)
            {
                groups.Add([pin]);
            }
            else
            {
                home.Add(pin);
            }
        }

        var result = groups.ConvertAll(group => new PinCluster(group));
        if (selected is not null)
        {
            result.Add(new PinCluster([selected], IsSelected: true));
        }

        return result;
    }

    private static bool Overlap(GeoPoint a, GeoPoint b, double width, double height)
    {
        var (east, north) = MapGeometry.OffsetMeters(a, b);
        return east < width && north < height;
    }
}
