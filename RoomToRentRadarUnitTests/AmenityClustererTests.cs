using RoomToRentRadar.Helpers;
using RoomToRentRadar.Models;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class AmenityClustererTests
{
    [Test]
    public void EmptyInput_ReturnsNoClusters()
    {
        var clusters = AmenityClusterer.Cluster([], _ => (0d, 0d));

        Assert.That(clusters, Is.Empty);
    }

    [Test]
    public void MarkersInTheSameScreenCell_BecomeOneClusterWithAveragedPosition()
    {
        var near = Marker("Trường A", distanceKm: 0.3, lat: 10.70, lng: 106.70);
        var far = Marker("Trường B", distanceKm: 0.9, lat: 10.72, lng: 106.74);
        var screen = new Dictionary<string, (double X, double Y)>
        {
            ["Trường A"] = (10, 10),
            ["Trường B"] = (40, 40)
        };

        var clusters = AmenityClusterer.Cluster(
            [far, near],
            marker => screen[marker.Name]);

        Assert.Multiple(() =>
        {
            Assert.That(clusters, Has.Count.EqualTo(1));
            Assert.That(clusters[0].IsSingle, Is.False);
            Assert.That(clusters[0].Members, Has.Count.EqualTo(2));
            Assert.That(clusters[0].CountLabel, Is.EqualTo("2"));
            Assert.That(clusters[0].Lat, Is.EqualTo(10.71).Within(1e-9));
            Assert.That(clusters[0].Lng, Is.EqualTo(106.72).Within(1e-9));
            Assert.That(clusters[0].NearestDistanceKm, Is.EqualTo(0.3).Within(1e-9));
        });
    }

    [Test]
    public void MarkersInDifferentCells_StaySeparateSingleClusters()
    {
        var markers = new[]
        {
            Marker("A", 0.2, 10.70, 106.70),
            Marker("B", 0.4, 10.72, 106.72),
            Marker("C", 0.6, 10.74, 106.74)
        };
        var screen = new Dictionary<string, (double X, double Y)>
        {
            ["A"] = (10, 10),
            ["B"] = (100, 10),
            ["C"] = (10, 100)
        };

        var clusters = AmenityClusterer.Cluster(markers, marker => screen[marker.Name]);

        Assert.Multiple(() =>
        {
            Assert.That(clusters, Has.Count.EqualTo(3));
            Assert.That(clusters.All(cluster => cluster.IsSingle), Is.True);
            Assert.That(clusters.Select(cluster => cluster.First!.Name), Is.EqualTo(new[] { "A", "B", "C" }));
            Assert.That(clusters.Select(cluster => cluster.CountLabel), Is.All.EqualTo("1"));
        });
    }

    [Test]
    public void Clusters_AreOrderedByNearestDistanceThenName()
    {
        var markers = new[]
        {
            Marker("Xa", 1.2, 10.80, 106.80),
            Marker("Gần B", 0.4, 10.72, 106.72),
            Marker("Gần A", 0.4, 10.74, 106.74)
        };
        var screen = new Dictionary<string, (double X, double Y)>
        {
            ["Xa"] = (300, 300),
            ["Gần B"] = (10, 10),
            ["Gần A"] = (200, 200)
        };

        var clusters = AmenityClusterer.Cluster(markers, marker => screen[marker.Name]);

        Assert.That(
            clusters.Select(cluster => cluster.First!.Name),
            Is.EqualTo(new[] { "Gần A", "Gần B", "Xa" }));
    }

    [Test]
    public void CellBoundary_UsesFloorDivisionOfTheCellSize()
    {
        var right = Marker("Phải", 0.2, 10.70, 106.70);
        var left = Marker("Trái", 0.3, 10.72, 106.72);
        var screen = new Dictionary<string, (double X, double Y)>
        {
            ["Trái"] = (55.9, 0),
            ["Phải"] = (56.1, 0)
        };

        var clusters = AmenityClusterer.Cluster([left, right], marker => screen[marker.Name]);

        Assert.Multiple(() =>
        {
            Assert.That(clusters, Has.Count.EqualTo(2));
            Assert.That(clusters.All(cluster => cluster.IsSingle), Is.True);
        });
    }

    [TestCase(0d)]
    [TestCase(-4d)]
    [TestCase(double.NaN)]
    public void InvalidCellSize_FallsBackToTheDefaultOfFiftySixPixels(double cellSize)
    {
        Assert.That(AmenityClusterer.DefaultCellSizePixels, Is.EqualTo(56d));
        var near = Marker("A", 0.2, 10.70, 106.70);
        var far = Marker("B", 0.4, 10.72, 106.72);
        var screen = new Dictionary<string, (double X, double Y)>
        {
            ["A"] = (10, 10),
            ["B"] = (50, 50)
        };

        var clusters = AmenityClusterer.Cluster(
            [near, far],
            marker => screen[marker.Name],
            cellSize);

        Assert.That(clusters, Has.Count.EqualTo(1));
    }

    private static MapAmenityMarkerItem Marker(string name, double distanceKm, double lat, double lng)
        => new(new NearbyAmenityItemDto(
            name,
            AmenityCategory.Education,
            (int)Math.Round(distanceKm * 1000d, MidpointRounding.AwayFromZero),
            lat,
            lng,
            null,
            null));
}
