using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

public class AttributionLayoutCalculatorTests
{
    [Test]
    public void AttributionLayout_StandardWithHalfSheet260Dp_ReturnsOsmTextAndBottomMargin268()
    {
        var shown = AttributionLayoutCalculator.Compute(MapAttributionMode.Standard, 260);

        Assert.That(shown, Is.EqualTo(new AttributionPresentation(true, MapTileSettings.Attribution, 268)));
    }

    [Test]
    public void AttributionLayout_RouteMode_ReturnsOrsAndOsmRouteAttribution()
    {
        var shown = AttributionLayoutCalculator.Compute(MapAttributionMode.Route, 0);

        Assert.That(shown, Is.EqualTo(new AttributionPresentation(true, MapTileSettings.RouteAttribution, 8)));
    }

    // An unmeasured panel reports a height of -1.
    [Test]
    public void AttributionLayout_NegativeOverlayHeight_ClampsToBaseMargin8()
    {
        var shown = AttributionLayoutCalculator.Compute(MapAttributionMode.Standard, -1);

        Assert.That(shown.BottomMargin, Is.EqualTo(8));
    }

    // The guest sheet shows its own credit, so the map's one is not repeated behind it.
    [Test]
    public void AttributionLayout_HiddenMode_IsNotVisible()
    {
        var shown = AttributionLayoutCalculator.Compute(MapAttributionMode.Hidden, 0);

        Assert.That(shown.IsVisible, Is.False);
    }
}
