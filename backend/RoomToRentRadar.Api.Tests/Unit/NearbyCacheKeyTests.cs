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
            [AmenityCategory.Health, AmenityCategory.Education]);
        var second = NearbyCacheKey.Build(
            "w3gvzmw",
            3d,
            [AmenityCategory.Education, AmenityCategory.Health]);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(second));
            Assert.That(first, Is.EqualTo("nearby:w3gvzmw:3:education+health"));
        });
    }

    [Test]
    public void Build_FormatsFractionalRadiusInvariantly()
        => Assert.That(
            NearbyCacheKey.Build("w3gvzmw", 1.5d, [AmenityCategory.Transport]),
            Is.EqualTo("nearby:w3gvzmw:1.5:transport"));

    [Test]
    public void Build_DifferentCellOrRadius_ProducesDifferentKeys()
    {
        var baseline = NearbyCacheKey.Build("w3gvzmw", 3d, [AmenityCategory.Education]);

        Assert.Multiple(() =>
        {
            Assert.That(
                NearbyCacheKey.Build("w3gvzmt", 3d, [AmenityCategory.Education]),
                Is.Not.EqualTo(baseline));
            Assert.That(
                NearbyCacheKey.Build("w3gvzmw", 2d, [AmenityCategory.Education]),
                Is.Not.EqualTo(baseline));
        });
    }
}
