using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Api.Data;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services;
using RoomToRentRadar.Api.Services.Geo;
using RoomToRentRadar.Api.Services.Safety;
using RoomToRentRadar.Shared.Dtos;
using Xunit;

namespace RoomToRentRadarUnitTests;

/// <summary>US13 / T13.1 — API vùng an ninh &amp; đánh giá khu vực (GeoJSON 5 mức).</summary>
public class SafetyZoneServiceTests
{
    private readonly SafetyZoneService _service = new(new InMemorySafetyZoneRepository());

    [Fact]
    public void Legend_HasFiveOrderedTiersWithDistinctColours()
    {
        SafetyZoneTiers.Legend.Should().HaveCount(5);
        SafetyZoneTiers.Legend.Select(t => t.Level).Should().Equal(1, 2, 3, 4, 5);
        SafetyZoneTiers.Legend.Select(t => t.ColorHex).Should().OnlyHaveUniqueItems();
        SafetyZoneTiers.Legend.Select(t => t.ColorName)
            .Should().BeEquivalentTo("Đỏ đậm", "Cam", "Vàng", "Xanh nước biển", "Xanh lá cây");
    }

    [Fact]
    public void SeedData_CoversAllFiveTiersWithValidClosedRings()
    {
        var zones = SafetyZoneSeedData.Create();

        zones.Select(z => z.Tier).Distinct().Should().BeEquivalentTo(SafetyZoneTiers.All);
        zones.Select(z => z.Id).Should().OnlyHaveUniqueItems();
        foreach (var zone in zones)
        {
            GeoPolygon.TryNormalize(zone.Ring, out _, out var error).Should().BeTrue(error);
            zone.Ring[0].Should().Equal(zone.Ring[^1]);
            zone.SafetyScore.Should().BeInRange(0, 10);
            zone.Note.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public async Task GetZones_Default_ReturnsGeoJsonFeatureCollectionSortedByDistance()
    {
        var result = await _service.GetZonesAsync(null, null, null);

        result.Type.Should().Be("FeatureCollection");
        result.CampusId.Should().Be(CampusIds.Default);
        result.Legend.Should().HaveCount(5);
        result.Disclaimer.Should().NotBeNullOrWhiteSpace();
        result.Features.Should().NotBeEmpty();
        result.Features.Select(f => f.Properties.DistanceToCampusMeters).Should().BeInAscendingOrder();
        result.Features[0].Id.Should().Be("sz-ictu-gate");

        var feature = result.Features[0];
        feature.Type.Should().Be("Feature");
        feature.Geometry.Type.Should().Be("Polygon");
        feature.Geometry.Coordinates.Should().ContainSingle().Which.Should().HaveCount(5);
        feature.Properties.Tier.Should().Be(SafetyZoneTiers.High);
        feature.Properties.Level.Should().Be(5);
        feature.Properties.ColorHex.Should().Be(SafetyZoneTiers.Get(SafetyZoneTiers.High).ColorHex);
        feature.Properties.Note.Should().NotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("RISK-HIGH", SafetyZoneTiers.RiskHigh)]
    [InlineData(" good ", SafetyZoneTiers.Good)]
    public async Task GetZones_TierFilter_IsCaseInsensitiveAndOnlyReturnsThatTier(string tier, string expected)
    {
        var result = await _service.GetZonesAsync(CampusIds.IctuMain, tier, null);

        result.TierFilter.Should().Be(expected);
        result.Features.Should().NotBeEmpty().And.OnlyContain(f => f.Properties.Tier == expected);
    }

    [Fact]
    public async Task GetZones_SmallRadius_ExcludesFarZones()
    {
        var all = await _service.GetZonesAsync(CampusIds.IctuMain, null, SafetyZoneService.MaxRadiusKm);
        var near = await _service.GetZonesAsync(CampusIds.IctuMain, null, SafetyZoneService.MinRadiusKm);

        near.Features.Should().NotBeEmpty();
        near.Features.Count.Should().BeLessThan(all.Features.Count);
        near.Features.Should().OnlyContain(f => f.Properties.DistanceToCampusMeters <= 500);
    }

    [Fact]
    public async Task GetZones_OtherCampus_RecomputesDistances()
    {
        var ictu = await _service.GetZonesAsync(CampusIds.IctuMain, null, null);
        var tuaf = await _service.GetZonesAsync(CampusIds.TuafMain, null, null);

        tuaf.CampusId.Should().Be(CampusIds.TuafMain);
        tuaf.Features[0].Id.Should().Be("sz-tuaf-main");
        tuaf.Features[0].Properties.DistanceToCampusMeters
            .Should().BeLessThan(ictu.Features.Single(f => f.Id == "sz-tuaf-main").Properties.DistanceToCampusMeters);
    }

    [Theory]
    [InlineData("hanoi-campus", null, null, "campusId")]
    [InlineData(null, "danger", null, "tier")]
    [InlineData(null, null, 0.1, "radiusKm")]
    [InlineData(null, null, 50.0, "radiusKm")]
    public async Task GetZones_InvalidInput_ThrowsValidation(string? campusId, string? tier, double? radiusKm, string field)
    {
        var act = () => _service.GetZonesAsync(campusId, tier, radiusKm);

        (await act.Should().ThrowAsync<RequestValidationException>()).Which.Errors.Should().ContainKey(field);
    }

    [Fact]
    public async Task GetById_ReturnsZoneNote_AndNullForUnknown()
    {
        var zone = await _service.GetByIdAsync("SZ-ICTU-SOUTHEAST", null);
        var missing = await _service.GetByIdAsync("sz-unknown", null);

        zone.Should().NotBeNull();
        zone!.Properties.Tier.Should().Be(SafetyZoneTiers.RiskHigh);
        zone.Properties.Level.Should().Be(1);
        zone.Properties.Note.Should().Contain("mất cắp");
        missing.Should().BeNull();
    }

    [Fact]
    public async Task FindAt_PointInsideZone_ReturnsThatZone()
    {
        var zone = await _service.FindAtAsync(105.8066, 21.5850, null);

        zone.Should().NotBeNull();
        zone!.Id.Should().Be("sz-ictu-gate");
    }

    [Fact]
    public async Task FindAt_PointOutsideAllZones_ReturnsNull()
    {
        (await _service.FindAtAsync(105.70, 21.40, null)).Should().BeNull();
    }

    [Fact]
    public async Task FindAt_OverlappingZones_PrefersHigherRisk()
    {
        double[][] square = [[0, 0], [1, 0], [1, 1], [0, 1], [0, 0]];
        var service = new SafetyZoneService(new InMemorySafetyZoneRepository(
        [
            new SafetyZoneDocument { Id = "safe", Tier = SafetyZoneTiers.High, Ring = square, Note = "a" },
            new SafetyZoneDocument { Id = "risky", Tier = SafetyZoneTiers.RiskMid, Ring = square, Note = "b" }
        ]));

        var zone = await service.FindAtAsync(0.5, 0.5, null);

        zone!.Id.Should().Be("risky");
    }

    [Theory]
    [InlineData(200, 21.5, "lng")]
    [InlineData(105.8, -95, "lat")]
    public async Task FindAt_InvalidCoordinate_ThrowsValidation(double lng, double lat, string field)
    {
        var act = () => _service.FindAtAsync(lng, lat, null);

        (await act.Should().ThrowAsync<RequestValidationException>()).Which.Errors.Should().ContainKey(field);
    }

    [Fact]
    public async Task Controller_Lookup_MissingCoordinate_ThrowsValidation_AndUnknownZoneReturns404()
    {
        var controller = new SafetyZonesController(_service);

        var act = () => controller.Lookup(105.8, null, null, CancellationToken.None);
        (await act.Should().ThrowAsync<RequestValidationException>()).Which.Errors.Should().ContainKey("lat");

        var notFound = await controller.GetById("sz-unknown", null, CancellationToken.None);
        notFound.Result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(404);

        var legend = controller.GetLegend();
        legend.Result.Should().BeOfType<OkObjectResult>();
    }
}
