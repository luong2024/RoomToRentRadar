using RoomToRentRadar.Ports.Models.Amenities;
using RoomToRentRadar.UseCases.Amenities;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class AmenitySearchPlannerTests
{
    [Test]
    public void CreatePlans_DefaultOptions_BatchesCategoriesIntoFourRadiusTiers()
    {
        var plans = AmenitySearchPlanner.CreatePlans(new NearbyAmenitiesOptions());

        Assert.Multiple(() =>
        {
            Assert.That(plans, Has.Count.EqualTo(4));
            Assert.That(plans.Select(plan => plan.RadiusKm), Is.EqualTo(new[] { 3d, 2d, 1.5d, 1d }));
            Assert.That(plans.Select(plan => plan.MaxResults),
                Is.All.EqualTo(AmenitySearchPlanner.ProviderMaxResultsPerRequest));
            Assert.That(plans[0].IncludedTypes, Does.Contain("school"));
            Assert.That(plans[0].IncludedTypes, Does.Contain("hospital"));
            Assert.That(plans[1].IncludedTypes, Does.Contain("city_hall"));
            Assert.That(plans[1].IncludedTypes, Does.Contain("bank"));
            Assert.That(plans[2].IncludedTypes, Does.Contain("bus_station"));
            Assert.That(plans[3].IncludedTypes, Does.Contain("supermarket"));
            Assert.That(plans[3].IncludedTypes, Does.Contain("cafe"));
        });
    }

    [Test]
    public void CreatePlans_AllTypesAreCoveredExactlyOnce()
    {
        var plans = AmenitySearchPlanner.CreatePlans(new NearbyAmenitiesOptions());
        var planned = plans.SelectMany(plan => plan.IncludedTypes).ToArray();
        var expected = Enum.GetValues<RoomToRentRadar.Shared.Amenities.AmenityCategory>()
            .SelectMany(AmenityCategoryMapper.ProviderTypesFor)
            .ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(planned, Is.Unique);
            Assert.That(planned, Is.EquivalentTo(expected));
        });
    }

    [Test]
    public void CreatePlans_SharedRadius_MergesEveryCategoryIntoOneRequest()
    {
        var options = new NearbyAmenitiesOptions
        {
            EducationRadiusKm = 2d,
            HealthcareRadiusKm = 2d,
            SecurityAdministrationRadiusKm = 2d,
            TransportRadiusKm = 2d,
            ShoppingRadiusKm = 2d,
            FoodLeisureRadiusKm = 2d
        };

        var plans = AmenitySearchPlanner.CreatePlans(options);

        Assert.That(plans, Has.Count.EqualTo(1));
    }

    [Test]
    public void CreatePlans_IsDeterministic()
    {
        var first = AmenitySearchPlanner.CreatePlans(new NearbyAmenitiesOptions());
        var second = AmenitySearchPlanner.CreatePlans(new NearbyAmenitiesOptions());

        // Plan records hold arrays, so equality has to be compared structurally.
        static string Shape(AmenitySearchPlan plan)
            => $"{plan.RadiusKm:0.###}|{plan.MaxResults}|{string.Join(',', plan.IncludedTypes)}";

        Assert.That(first.Select(Shape), Is.EqualTo(second.Select(Shape)));
    }
}
