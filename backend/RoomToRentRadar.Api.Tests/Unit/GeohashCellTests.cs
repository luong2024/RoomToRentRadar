using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class GeohashCellTests
{
    [Test]
    public void Encode_MatchesKnownReferenceVector()
    {
        Assert.Multiple(() =>
        {
            Assert.That(GeohashCell.Encode(57.64911, 10.40744, precision: 11), Is.EqualTo("u4pruydqqvj"));
            Assert.That(GeohashCell.Encode(57.64911, 10.40744), Is.EqualTo("u4pruyd"));
        });
    }

    [Test]
    public void Encode_DefaultPrecision_ProducesSevenBase32Characters()
    {
        var hash = GeohashCell.Encode(10.7769, 106.7009);

        Assert.Multiple(() =>
        {
            Assert.That(hash, Has.Length.EqualTo(7));
            Assert.That(hash, Does.Match("^[0-9bcdefghjkmnpqrstuvwxyz]+$"));
        });
    }

    [Test]
    public void DecodeCenter_RoundTripsWithinHalfACell()
    {
        var hash = GeohashCell.Encode(10.7769, 106.7009);

        var (latitude, longitude) = GeohashCell.DecodeCenter(hash);

        Assert.Multiple(() =>
        {
            Assert.That(latitude, Is.EqualTo(10.7769).Within(0.001));
            Assert.That(longitude, Is.EqualTo(106.7009).Within(0.001));
        });
    }

    [Test]
    public void Encode_IsDeterministic()
        => Assert.That(
            GeohashCell.Encode(10.7769, 106.7009),
            Is.EqualTo(GeohashCell.Encode(10.7769, 106.7009)));

    [Test]
    public void Encode_DistantPoints_ProduceDifferentCells()
        => Assert.That(
            GeohashCell.Encode(10.7769, 106.7009),
            Is.Not.EqualTo(GeohashCell.Encode(21.0285, 105.8542)));

    [Test]
    public void Encode_RejectsOutOfRangeInput()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => GeohashCell.Encode(91d, 0d));
            Assert.Throws<ArgumentOutOfRangeException>(() => GeohashCell.Encode(0d, 181d));
            Assert.Throws<ArgumentOutOfRangeException>(() => GeohashCell.Encode(0d, 0d, precision: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => GeohashCell.Encode(0d, 0d, precision: 13));
        });
    }

    [Test]
    public void DecodeCenter_RejectsInvalidCharacters()
        => Assert.Throws<ArgumentException>(() => GeohashCell.DecodeCenter("abc!"));
}
