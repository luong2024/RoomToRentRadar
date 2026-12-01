using RoomToRentRadar.UseCases.Amenities;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class GeoHashCellTests
{
    [Test]
    public void CellFor_ReturnsSevenBase32Characters()
    {
        var cell = GeoHashCell.CellFor(10.703, 106.703);

        Assert.Multiple(() =>
        {
            Assert.That(GeoHashCell.Precision, Is.EqualTo(7));
            Assert.That(cell, Has.Length.EqualTo(7));
            Assert.That(cell, Does.Match("^[0-9bcdefghjkmnpqrstuvwxyz]{7}$"));
        });
    }

    [Test]
    public void CellFor_IsDeterministic()
    {
        Assert.That(
            GeoHashCell.CellFor(10.703, 106.703),
            Is.EqualTo(GeoHashCell.CellFor(10.703, 106.703)));
    }

    [Test]
    public void CellFor_NearbyPointsInsideTheSameCell_ShareTheCell()
    {
        // Precision 7 cells are 360/2^18 = 0.001373 degrees wide (about 153 m
        // at the equator), so a few metres move inside one cell.
        Assert.Multiple(() =>
        {
            Assert.That(GeoHashCell.CellFor(0d, 0d), Is.EqualTo("s000000"));
            Assert.That(GeoHashCell.CellFor(0d, 0.00001), Is.EqualTo(GeoHashCell.CellFor(0d, 0d)));
            Assert.That(GeoHashCell.CellFor(0.00001, 0d), Is.EqualTo(GeoHashCell.CellFor(0d, 0d)));
        });
    }

    [Test]
    public void CellFor_PointsBeyondOneCellWidth_FallIntoCells()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                GeoHashCell.CellFor(0d, 0.0014),
                Is.Not.EqualTo(GeoHashCell.CellFor(0d, 0d)));
            Assert.That(
                GeoHashCell.CellFor(0.0014, 0d),
                Is.Not.EqualTo(GeoHashCell.CellFor(0d, 0d)));
            Assert.That(
                GeoHashCell.CellFor(10.703, 106.703),
                Is.Not.EqualTo(GeoHashCell.CellFor(10.713, 106.713)));
        });
    }

    [Test]
    public void CellFor_NegativeCoordinates_BehaveSymmetrically()
    {
        Assert.That(
            GeoHashCell.CellFor(-10.703, -106.703),
            Is.Not.EqualTo(GeoHashCell.CellFor(10.703, 106.703)));
    }
}

[TestFixture]
public sealed class PlacesCacheKeyTests
{
    [Test]
    public void For_JoinsCellRadiusAndTypesHash()
    {
        Assert.That(
            PlacesCacheKey.For("s000000", 1000, "abc123"),
            Is.EqualTo("s000000|1000|abc123"));
    }

    [Test]
    public void HashTypes_IsOrderInsensitive()
    {
        Assert.That(
            PlacesCacheKey.HashTypes(["school", "library", "cafe"]),
            Is.EqualTo(PlacesCacheKey.HashTypes(["cafe", "school", "library"])));
    }

    [Test]
    public void HashTypes_DifferentSets_ProduceDifferentHashes()
    {
        Assert.That(
            PlacesCacheKey.HashTypes(["school", "library"]),
            Is.Not.EqualTo(PlacesCacheKey.HashTypes(["school", "cafe"])));
    }

    [Test]
    public void HashTypes_ReturnsSixteenHexCharacters()
    {
        var hash = PlacesCacheKey.HashTypes(["market"]);

        Assert.Multiple(() =>
        {
            Assert.That(hash, Has.Length.EqualTo(16));
            Assert.That(hash, Does.Match("^[0-9a-f]{16}$"));
        });
    }

    [Test]
    public void HashTypes_IsStableAcrossCalls()
    {
        Assert.That(
            PlacesCacheKey.HashTypes(["hospital"]),
            Is.EqualTo(PlacesCacheKey.HashTypes(["hospital"])));
    }
}
