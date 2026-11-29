using NUnit.Framework;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

[TestFixture]
public class PinClustererTests
{
    private static readonly GeoPoint Campus = new(21.5851, 105.8066);

    // About street level: one screen unit covers one metre.
    private const double MetersPerDip = 1.0;

    [Test]
    public void Group_PinsFarApart_ReturnsOneEntryPerRoom()
    {
        var pins = new[] { Pin("a", 0, 0), Pin("b", 200, 0), Pin("c", 0, 200) };

        var groups = PinClusterer.Group(pins, MetersPerDip);

        Assert.That(groups.Select(g => g.Count), Is.EqualTo(new[] { 1, 1, 1 }));
        Assert.That(groups.Select(g => g.Pins[0].RoomId), Is.EqualTo(new[] { "a", "b", "c" }));
    }

    [TestCase(PinClusterer.PinWidthDips - 2, 0, 1, TestName = "Group_PinsSideBySideCloserThanAPin_Merges")]
    [TestCase(PinClusterer.PinWidthDips + 2, 0, 2, TestName = "Group_PinsSideBySideAPinApart_KeepsBoth")]
    [TestCase(0, PinClusterer.PinHeightDips - 2, 1, TestName = "Group_PinsStackedCloserThanAPin_Merges")]
    [TestCase(0, PinClusterer.PinHeightDips + 2, 2, TestName = "Group_PinsStackedAPinApart_KeepsBoth")]
    public void Group_NeighbouringPins_MergesOnlyWhenTheyWouldOverlap(double east, double north, int expected)
    {
        var groups = PinClusterer.Group([Pin("a", 0, 0), Pin("b", east, north)], MetersPerDip);

        Assert.That(groups, Has.Count.EqualTo(expected));
    }

    [Test]
    public void Group_ZoomedIn_SeparatesPinsThatWereMerged()
    {
        var pins = new[] { Pin("a", 0, 0), Pin("b", 40, 0) };

        Assert.Multiple(() =>
        {
            Assert.That(PinClusterer.Group(pins, MetersPerDip), Has.Count.EqualTo(1));
            Assert.That(PinClusterer.Group(pins, MetersPerDip / 4), Has.Count.EqualTo(2));
        });
    }

    [Test]
    public void Group_MergedPins_KeepServerOrderAndSitOnTheFirstRoom()
    {
        var groups = PinClusterer.Group([Pin("a", 0, 0), Pin("b", 10, 0), Pin("c", 20, 0)], MetersPerDip);

        Assert.That(groups, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(groups[0].Pins.Select(p => p.RoomId), Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(groups[0].Position, Is.EqualTo(Campus));
            Assert.That(groups[0].IsSelected, Is.False);
        });
    }

    [Test]
    public void Group_SelectedRoom_IsNeverMergedAndComesLast()
    {
        var pins = new[] { Pin("a", 0, 0), Pin("b", 5, 0), Pin("c", 10, 0) };

        var groups = PinClusterer.Group(pins, MetersPerDip, "a");

        Assert.That(groups, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(groups[0].Pins.Select(p => p.RoomId), Is.EqualTo(new[] { "b", "c" }));
            Assert.That(groups[1].Pins.Select(p => p.RoomId), Is.EqualTo(new[] { "a" }));
            // Drawn last, so it lies on top of its neighbours.
            Assert.That(groups[1].IsSelected, Is.True);
        });
    }

    [Test]
    public void Group_SelectedRoomNotAmongThePins_SelectsNothing()
    {
        var groups = PinClusterer.Group([Pin("a", 0, 0)], MetersPerDip, "gone");

        Assert.That(groups.Single().IsSelected, Is.False);
    }

    [TestCase(0.0)]
    [TestCase(-1.0)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void Group_ScaleNotKnownYet_ReturnsOneEntryPerRoom(double metersPerDip)
    {
        var groups = PinClusterer.Group([Pin("a", 0, 0), Pin("b", 1, 0)], metersPerDip);

        Assert.That(groups, Has.Count.EqualTo(2));
    }

    [Test]
    public void Group_NoPins_ReturnsNothing() =>
        Assert.That(PinClusterer.Group([], MetersPerDip), Is.Empty);

    [Test]
    public void CanSplit_RoomsInOneBuilding_IsFalse()
    {
        var group = PinClusterer.Group([Pin("a", 0, 0), Pin("b", 12, 9)], MetersPerDip).Single();

        Assert.That(group.CanSplit, Is.False);
    }

    [Test]
    public void CanSplit_RoomsAStreetApart_IsTrue()
    {
        var group = PinClusterer.Group([Pin("a", 0, 0), Pin("b", 30, 0)], MetersPerDip).Single();

        Assert.Multiple(() =>
        {
            Assert.That(group.CanSplit, Is.True);
            Assert.That(group.ExtentMeters, Is.EqualTo(30).Within(0.5));
        });
    }

    [Test]
    public void ZoomTarget_SplittableGroup_CentresOnTheRoomsAndSeparatesThem()
    {
        var pins = new[] { Pin("a", 0, 0), Pin("b", 300, 0) };
        var group = PinClusterer.Group(pins, 10.0).Single();

        // A phone is about 400 units wide.
        var zoomed = PinClusterer.Group(pins, group.ZoomWidthMeters / 400.0);

        Assert.Multiple(() =>
        {
            Assert.That(MapGeometry.DistanceMeters(group.Center, Offset(150, 0)), Is.LessThan(1));
            Assert.That(zoomed, Has.Count.EqualTo(2));
        });
    }

    [TestCase(PinCluster.SplitExtentMeters + 0.5)]
    [TestCase(40)]
    public void ZoomTarget_SmallestSplittableGroups_StillSeparate(double metersApart)
    {
        var pins = new[] { Pin("a", 0, 0), Pin("b", metersApart, 0) };
        var group = PinClusterer.Group(pins, MetersPerDip).Single();

        var zoomed = PinClusterer.Group(pins, group.ZoomWidthMeters / 400.0);

        Assert.That(zoomed, Has.Count.EqualTo(2));
    }

    private static MapPin Pin(string id, double eastMeters, double northMeters) =>
        new(id, Offset(eastMeters, northMeters), "2M");

    // The inverse of MapGeometry.OffsetMeters, close enough at these sizes.
    private static GeoPoint Offset(double eastMeters, double northMeters) => new(
        Campus.Latitude + northMeters / 110_574.0,
        Campus.Longitude + eastMeters / (111_320.0 * Math.Cos(Campus.Latitude * Math.PI / 180.0)));
}
