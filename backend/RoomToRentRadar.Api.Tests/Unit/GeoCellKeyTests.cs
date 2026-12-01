using RoomToRentRadar.UseCases.Amenities;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class GeoCellKeyTests
{
    [Test]
    public void Encode_SamePosition_IsStable()
    {
        Assert.That(
            GeoCellKey.Encode(10.703, 106.703),
            Is.EqualTo(GeoCellKey.Encode(10.703, 106.703)));
    }

    [Test]
    public void Encode_UsesSevenCharacterCells()
    {
        Assert.That(GeoCellKey.Encode(10.703, 106.703), Has.Length.EqualTo(7));
    }

    [Test]
    public void Encode_PositionsRoughlyOneKilometreApart_UseDifferentCells()
    {
        Assert.That(
            GeoCellKey.Encode(10.703, 106.703),
            Is.Not.EqualTo(GeoCellKey.Encode(10.712, 106.703)));
    }

    [Test]
    public void CreateCacheKey_TypeOrderDoesNotChangeTheKey()
    {
        var cell = GeoCellKey.Encode(10.703, 106.703);

        Assert.That(
            GeoCellKey.CreateCacheKey(cell, 3d, ["school", "hospital"]),
            Is.EqualTo(GeoCellKey.CreateCacheKey(cell, 3d, ["hospital", "school"])));
    }

    [Test]
    public void CreateCacheKey_RadiusOrTypeSetChangesTheKey()
    {
        var cell = GeoCellKey.Encode(10.703, 106.703);

        var baseline = GeoCellKey.CreateCacheKey(cell, 3d, ["school"]);

        Assert.Multiple(() =>
        {
            Assert.That(GeoCellKey.CreateCacheKey(cell, 2d, ["school"]), Is.Not.EqualTo(baseline));
            Assert.That(
                GeoCellKey.CreateCacheKey(cell, 3d, ["school", "cafe"]),
                Is.Not.EqualTo(baseline));
            Assert.That(
                GeoCellKey.CreateCacheKey(
                    GeoCellKey.Encode(10.712, 106.703),
                    3d,
                    ["school"]),
                Is.Not.EqualTo(baseline));
        });
    }
}
