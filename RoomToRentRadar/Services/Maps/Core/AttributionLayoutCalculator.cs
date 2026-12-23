namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>Whose data the credit on a map names.</summary>
public enum MapAttributionMode
{
    /// <summary>The OpenStreetMap tiles (ADR-006).</summary>
    Standard,

    /// <summary>The tiles and the openrouteservice route drawn on them (ADR-007).</summary>
    Route,

    /// <summary>Something drawn over the map shows the credit itself.</summary>
    Hidden
}

/// <param name="BottomMargin">The distance of the credit from the bottom edge of the map.</param>
public readonly record struct AttributionPresentation(bool IsVisible, string Text, double BottomMargin);

/// <summary>ADR-006 / ADR-014: the credit is always shown, above whatever covers the bottom of the map.</summary>
public static class AttributionLayoutCalculator
{
    private const double BaseMargin = 8;

    public static AttributionPresentation Compute(MapAttributionMode mode, double bottomOverlayHeight) => new(
        mode != MapAttributionMode.Hidden,
        mode == MapAttributionMode.Route ? MapTileSettings.RouteAttribution : MapTileSettings.Attribution,
        Math.Max(0, bottomOverlayHeight) + BaseMargin);
}
