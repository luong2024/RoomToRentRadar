using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.UseCases.Nearby;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class NearbyRequestPlannerTests
{
    private const double Latitude = 10.7769;
    private const double Longitude = 106.7009;

    [Test]
    public void Plan_WithoutRadius_GroupsCategoriesIntoFourRadiusRequests()
    {
        var requests = NearbyRequestPlanner.Plan(Latitude, Longitude, categories: null, radiusKm: null);

        Assert.Multiple(() =>
        {
            Assert.That(requests.Select(request => request.RadiusKm), Is.EqualTo(new[] { 1d, 1.5d, 2d, 3d }));
            Assert.That(
                requests.Single(request => request.RadiusKm == 1d).Categories,
                Is.EquivalentTo(new[] { AmenityCategory.Shopping, AmenityCategory.FoodLeisure }));
            Assert.That(
                requests.Single(request => request.RadiusKm == 3d).Categories,
                Is.EquivalentTo(new[] { AmenityCategory.Education, AmenityCategory.Health }));
        });
    }

    [Test]
    public void Plan_WithRadiusOverride_ReturnsSingleRequestWithAllCategories()
    {
        var requests = NearbyRequestPlanner.Plan(Latitude, Longitude, categories: null, radiusKm: 2.5d);

        Assert.Multiple(() =>
        {
            Assert.That(requests, Has.Count.EqualTo(1));
            Assert.That(requests[0].RadiusKm, Is.EqualTo(2.5d));
            Assert.That(requests[0].Categories, Is.EquivalentTo(Enum.GetValues<AmenityCategory>()));
        });
    }

    [Test]
    public void Plan_CategorySubset_OnlyQueriesTheRequestedCategories()
    {
        var requests = NearbyRequestPlanner.Plan(
            Latitude,
            Longitude,
            categories: [AmenityCategory.Education],
            radiusKm: null);

        Assert.Multiple(() =>
        {
            Assert.That(requests, Has.Count.EqualTo(1));
            Assert.That(requests[0].RadiusKm, Is.EqualTo(3d));
            Assert.That(requests[0].Categories, Is.EquivalentTo(new[] { AmenityCategory.Education }));
        });
    }

    [Test]
    public void Plan_UsesTheSuppliedCenter()
    {
        var requests = NearbyRequestPlanner.Plan(Latitude, Longitude, categories: null, radiusKm: null);

        Assert.That(requests, Has.All.Matches<PlacesSearchRequest>(
            request => request.Latitude == Latitude && request.Longitude == Longitude));
    }
}
