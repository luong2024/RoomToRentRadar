using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Api.Data;
using RoomToRentRadar.Api.Services.Mapping;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services;
using RoomToRentRadar.Api.Services.Landlord;
using RoomToRentRadar.Api.Services.Places;
using RoomToRentRadar.Shared.Dtos;
using Xunit;

namespace RoomToRentRadarUnitTests;

/// <summary>US18 / T18.1 — 9 trường + 20 địa điểm Thái Nguyên, GET /api/v1/map/places và seed đa cơ sở.</summary>
public sealed class MapPlacesServiceTests
{
    private readonly MapPlacesService _sut = new();

    [Fact]
    public void GetPlaces_ReturnsNineCampusesAndTwentyPlacesInTotal()
    {
        var result = _sut.GetPlaces();

        result.Campuses.Should().HaveCount(9);
        result.Pois.Should().HaveCount(11);
        result.TotalCount.Should().Be(20);
        result.ReferenceCampusId.Should().BeNull();
        result.Campuses.Select(c => c.Id).Should().Equal(CampusIds.Universities);
        result.Campuses.Should().OnlyContain(c => c.Category == MapPlaceCategories.Campus && c.ShortName != null);
        result.Pois.Should().OnlyContain(p => p.Category != MapPlaceCategories.Campus && p.ShortName == null);
        result.Campuses.Concat(result.Pois).Should().OnlyContain(p => p.DistanceMeters == null);
    }

    [Fact]
    public void GetPlaces_CoversSupermarketsMarketsAndSquares()
    {
        var pois = _sut.GetPlaces().Pois;

        pois.Count(p => p.Category == MapPlaceCategories.Supermarket).Should().Be(4);
        pois.Count(p => p.Category == MapPlaceCategories.Market).Should().Be(4);
        pois.Count(p => p.Category == MapPlaceCategories.Square).Should().Be(3);
    }

    [Fact]
    public void Places_HaveUniqueIdsAndCoordinatesInsideThaiNguyenCity()
    {
        var all = ThaiNguyenPlaces.All.ToList();

        all.Select(p => p.Id).Should().OnlyHaveUniqueItems();
        all.Should().OnlyContain(p =>
            !string.IsNullOrWhiteSpace(p.Name)
            && p.Address.EndsWith("TP. Thái Nguyên")
            && p.Latitude > 21.50 && p.Latitude < 21.65
            && p.Longitude > 105.75 && p.Longitude < 105.90);
    }

    [Fact]
    public void Campuses_MatchMauiCampusPickerCoordinates()
    {
        // Khớp ThaiNguyenCampusCatalog bên MAUI (T18.3).
        var ictu = ThaiNguyenPlaces.Campuses.Single(c => c.Id == CampusIds.IctuMain);
        ictu.ShortName.Should().Be("ICTU");
        (ictu.Latitude, ictu.Longitude).Should().Be((21.5850, 105.8066));

        var tnut = ThaiNguyenPlaces.Campuses.Single(c => c.Id == CampusIds.TnutMain);
        (tnut.Latitude, tnut.Longitude).Should().Be((21.5536, 105.8473));
    }

    [Theory]
    [InlineData("market", 0, 4)]
    [InlineData("MARKET", 0, 4)]
    [InlineData(" supermarket ", 0, 4)]
    [InlineData("square", 0, 3)]
    [InlineData("campus", 9, 0)]
    [InlineData("university", 9, 0)]
    public void GetPlaces_FiltersByCategory(string category, int campuses, int pois)
    {
        var result = _sut.GetPlaces(category);

        result.Campuses.Should().HaveCount(campuses);
        result.Pois.Should().HaveCount(pois);
        result.TotalCount.Should().Be(campuses + pois);
    }

    [Fact]
    public void GetPlaces_UnknownCategory_ThrowsValidationError()
    {
        var act = () => _sut.GetPlaces("karaoke");

        act.Should().Throw<RequestValidationException>()
            .Which.Errors.Should().ContainKey("category");
    }

    [Fact]
    public void GetPlaces_WithCampus_AddsDistanceAndSortsPoisNearestFirst()
    {
        var result = _sut.GetPlaces(MapPlaceCategories.Market, CampusIds.IctuMain);

        result.ReferenceCampusId.Should().Be(CampusIds.IctuMain);
        result.Pois.Should().OnlyContain(p => p.DistanceMeters >= 0);
        result.Pois.Select(p => p.DistanceMeters).Should().BeInAscendingOrder();
        result.Pois[0].Id.Should().Be("poi-cho-z115");
    }

    [Fact]
    public void GetPlaces_WithCampus_DistanceToItselfIsZero()
    {
        var result = _sut.GetPlaces(MapPlaceCategories.Campus, CampusIds.TnueMain);

        result.Campuses.Single(c => c.Id == CampusIds.TnueMain).DistanceMeters.Should().Be(0);
        result.Campuses.Select(c => c.Id).Should().Equal(CampusIds.Universities);
    }

    [Fact]
    public void GetPlaces_UnknownCampus_ThrowsValidationError()
    {
        var act = () => _sut.GetPlaces(campusId: "hust-main");

        act.Should().Throw<RequestValidationException>()
            .Which.Errors.Should().ContainKey("campusId");
    }

    [Fact]
    public void CampusLocations_KnowsAllNineUniversities()
    {
        foreach (var id in CampusIds.Universities)
        {
            CampusLocations.TryFind(id, out var campus).Should().BeTrue(id);
            campus!.Point.Should().HaveCount(2);
        }

        // Tên cũ của T09.1 giữ nguyên.
        CampusLocations.TryFind(CampusIds.IctuMain, out var ictu).Should().BeTrue();
        ictu!.Name.Should().Be("Cổng chính ICTU (Z115)");
    }

    [Fact]
    public void Seed_HasOnePublicRoomForEachNonIctuUniversity()
    {
        var multiCampus = ListingSeedData.Create().Where(l => l.Id.StartsWith("room-tn-")).ToList();

        multiCampus.Select(l => l.CampusId).Should()
            .BeEquivalentTo(CampusIds.Universities.Where(id => id != CampusIds.IctuMain));
        multiCampus.Should().OnlyContain(l => l.IsPublic());
        multiCampus.Select(l => l.Id).Should().OnlyHaveUniqueItems();
        multiCampus.Should().OnlyContain(l =>
            l.DistanceMeters > 0 && l.DistanceMeters < 1_000
            && Math.Abs(l.DistanceMeters - CampusLocations.DistanceFromCampusMeters(l.CampusId, l.Location.Coordinates)) < 1);
    }

    [Theory]
    [InlineData(CampusIds.TnusMain)]
    [InlineData(CampusIds.TnutMain)]
    [InlineData(CampusIds.IsTnuMain)]
    public async Task ListingApi_ReturnsSeededRoomForNewCampus(string campusId)
    {
        var service = new ListingService(new InMemoryListingRepository());

        var page = await service.GetListingsAsync(new ListingQueryRequest { CampusId = campusId });

        page.TotalCount.Should().Be(1);
        page.Items.Should().ContainSingle(i => i.CampusId == campusId && i.IsVerified);
    }

    [Fact]
    public void Controller_Get_ReturnsOkWithPlaces()
    {
        var controller = new PlacesController(_sut);

        var result = controller.Get(category: null, campusId: CampusIds.IctuMain);

        var ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        var body = ok.Value.Should().BeOfType<MapPlacesResponse>().Subject;
        body.TotalCount.Should().Be(20);
        body.ReferenceCampusId.Should().Be(CampusIds.IctuMain);
    }
}
