using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.UseCases.Nearby;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class NearbyCacheKeyTests
{
    [Test]
    public void Build_IsIndependentOfCategoryOrder()
    {
        var first = NearbyCacheKey.Build(
            "w3gvzmw",
            3d,
            [AmenityCategory.Health, AmenityCategory.Education],
            "google");
        var second = NearbyCacheKey.Build(
            "w3gvzmw",
            3d,
            [AmenityCategory.Education, AmenityCategory.Health],
            "google");

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(second));
            Assert.That(first, Is.EqualTo("nearby:google:w3gvzmw:3:education+health"));
        });
    }

    [Test]
    public void Build_FormatsFractionalRadiusInvariantly()
        => Assert.That(
            NearbyCacheKey.Build("w3gvzmw", 1.5d, [AmenityCategory.Transport], "google"),
            Is.EqualTo("nearby:google:w3gvzmw:1.5:transport"));

    [Test]
    public void Build_DifferentCellOrRadius_ProducesDifferentKeys()
    {
        var baseline = NearbyCacheKey.Build("w3gvzmw", 3d, [AmenityCategory.Education], "google");

        Assert.Multiple(() =>
        {
            Assert.That(
                NearbyCacheKey.Build("w3gvzmt", 3d, [AmenityCategory.Education], "google"),
                Is.Not.EqualTo(baseline));
            Assert.That(
                NearbyCacheKey.Build("w3gvzmw", 2d, [AmenityCategory.Education], "google"),
                Is.Not.EqualTo(baseline));
        });
    }

    [Test]
    public void Build_DifferentProvider_ProducesDifferentKeys()
    {
        var google = NearbyCacheKey.Build("w3gvzmw", 1d, [AmenityCategory.Shopping], "google");
        var osm = NearbyCacheKey.Build("w3gvzmw", 1d, [AmenityCategory.Shopping], "osm");

        Assert.Multiple(() =>
        {
            Assert.That(google, Is.EqualTo("nearby:google:w3gvzmw:1:shopping"));
            Assert.That(osm, Is.EqualTo("nearby:osm:w3gvzmw:1:shopping"));
            Assert.That(osm, Is.Not.EqualTo(google));
        });
    }
}
