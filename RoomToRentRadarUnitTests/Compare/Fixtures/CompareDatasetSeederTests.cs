using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.Compare.Fixtures;

/// <summary>
/// US10 / T10.2 fixture self-checks: confirms that <see cref="CompareDatasetSeeder"/> persists cleanly into
/// SQLite via <see cref="CompareTestFactory"/> and that <see cref="CompareOracle"/> matches the live API
/// (<c>GET /api/rooms/{roomId}</c>) on distance, estimated monthly total, safety score, cover photo, and
/// BR-LST-04a visibility rules.
/// </summary>
[TestFixture]
public class CompareDatasetSeederTests
{
    private CompareTestFactory _factory = null!;
    private IReadOnlyList<CompareSeedRoom> _dataset = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _dataset = CompareDatasetSeeder.CreateDataset();
        _factory = new CompareTestFactory();
        _factory.Seed(_dataset);
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _factory.Dispose();
    }

    [Test]
    public void CreateDataset_CoversAllRequiredStatusesWaterUnitsAndSafetyModes()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_dataset, Has.Count.EqualTo(8));
            Assert.That(_dataset.Count(r => r.Status == ListingStatus.Available), Is.EqualTo(4));
            Assert.That(_dataset.Count(r => r.Status == ListingStatus.Rented), Is.EqualTo(1));
            Assert.That(_dataset.Count(r => r.Status == ListingStatus.Unpublished), Is.EqualTo(1));
            Assert.That(_dataset.Count(r => r.Status == ListingStatus.PendingReview), Is.EqualTo(1));
            Assert.That(_dataset.Count(r => r.Status == ListingStatus.Suspended), Is.EqualTo(1));
            Assert.That(_dataset.Select(r => r.WaterPriceUnit).Distinct(), Does.Contain(WaterPriceUnit.PerCubicMeter));
            Assert.That(_dataset.Select(r => r.WaterPriceUnit).Distinct(), Does.Contain(WaterPriceUnit.PerPerson));
            Assert.That(_dataset.Select(r => r.WaterPriceUnit).Distinct(), Does.Contain(WaterPriceUnit.Included));
            Assert.That(_dataset.Any(r => r.IsSafetyVerified), Is.True);
            Assert.That(_dataset.Any(r => !r.IsSafetyVerified), Is.True);
        });
    }

    [Test]
    public void Seed_PersistsAllRoomsUsersAndChildTablesInSqlite()
    {
        var expectedAmenities = _dataset.Sum(r => r.Amenities.Count);
        var expectedSafety = _dataset.Sum(r => r.SafetyFeatures.Count);
        var expectedPhotos = _dataset.Sum(r => r.Photos.Count);

        Assert.Multiple(() =>
        {
            Assert.That(_factory.QueryScalar("SELECT COUNT(1) FROM Rooms;"), Is.EqualTo(8));
            Assert.That(_factory.QueryScalar("SELECT COUNT(1) FROM Users WHERE Id LIKE 'cmp-%';"), Is.EqualTo(5));
            Assert.That(_factory.QueryScalar("SELECT COUNT(1) FROM RoomAmenities;"), Is.EqualTo(expectedAmenities));
            Assert.That(_factory.QueryScalar("SELECT COUNT(1) FROM RoomSafetyFeatures;"), Is.EqualTo(expectedSafety));
            Assert.That(_factory.QueryScalar("SELECT COUNT(1) FROM RoomPhotos;"), Is.EqualTo(expectedPhotos));
            Assert.That(
                _factory.QueryScalar("SELECT COUNT(1) FROM Rooms WHERE IsSafetyVerified = 1 AND (VerifiedAtUtc IS NULL OR VerifiedByUserId IS NULL);"),
                Is.EqualTo(0),
                "docs/erd.md §4.4: every room with IsSafetyVerified=1 must carry VerifiedAtUtc and VerifiedByUserId.");
        });
    }

    [TestCase(CompareDatasetSeeder.CheapSmallId)]
    [TestCase(CompareDatasetSeeder.MidBalancedId)]
    [TestCase(CompareDatasetSeeder.BigSafeId)]
    [TestCase(CompareDatasetSeeder.TieRentId)]
    [TestCase(CompareDatasetSeeder.RentedCheapestId)]
    [TestCase(CompareDatasetSeeder.UnpublishedId)]
    public async Task LiveRoomDetailApi_PublicSeededRooms_MatchCompareOracleExactly(string roomId)
    {
        var seed = _dataset.Single(r => r.Id == roomId);
        var ictu = CompareDatasetSeeder.Campus("ICTU");
        var expected = CompareDatasetSeeder.ToExpectedCompareDto(seed, ictu, CompareTestFactory.MediaPublicBaseUrl);

        var response = await _factory.GetAsAsync($"/api/rooms/{roomId}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var detail = await response.Content.ReadFromJsonAsync<RoomDetailDto>(CompareTestFactory.JsonOptions);
        Assert.That(detail, Is.Not.Null);

        var actualCoverThumbUrl = detail!.Photos.FirstOrDefault()?.ThumbUrl;

        Assert.Multiple(() =>
        {
            Assert.That(detail.Title, Is.EqualTo(expected.Title));
            Assert.That(detail.Status, Is.EqualTo(expected.Status));
            Assert.That(detail.MonthlyRentVnd, Is.EqualTo(expected.MonthlyRentVnd));
            Assert.That(detail.DepositVnd, Is.EqualTo(expected.DepositVnd));
            Assert.That(detail.AreaM2, Is.EqualTo(expected.AreaM2));
            Assert.That(detail.RoomType, Is.EqualTo(expected.RoomType));
            Assert.That(detail.DistanceKm, Is.EqualTo(expected.DistanceKm), "BR-SRCH-03 distance parity");
            Assert.That(detail.Utilities.EstimatedMonthlyTotalVnd, Is.EqualTo(expected.EstimatedMonthlyTotalVnd), "BR-LST-03 utility parity");
            Assert.That(detail.Safety.Score, Is.EqualTo(expected.SafetyScore), "BR-LST-08 safety score parity");
            Assert.That(detail.Safety.IsVerified, Is.EqualTo(expected.IsSafetyVerified));
            Assert.That(detail.Amenities, Is.EqualTo(expected.Amenities));
            Assert.That(actualCoverThumbUrl, Is.EqualTo(expected.CoverThumbUrl), "BR-MED-05 lowest SortOrder cover parity");
        });
    }

    [Test]
    public async Task LiveRoomDetailApi_StudentProfileCampusAndExplicitCampus_MatchCompareOracle()
    {
        var bigSafe = _dataset.Single(r => r.Id == CompareDatasetSeeder.BigSafeId);
        var tueba = CompareDatasetSeeder.Campus("TUEBA");
        var tnue = CompareDatasetSeeder.Campus("TNUE");

        var profileResponse = await _factory.GetAsAsync(
            $"/api/rooms/{CompareDatasetSeeder.BigSafeId}",
            CompareDatasetSeeder.StudentTuebaId,
            "Student");
        var explicitResponse = await _factory.GetAsAsync(
            $"/api/rooms/{CompareDatasetSeeder.BigSafeId}?campusId=TNUE",
            CompareDatasetSeeder.StudentTuebaId,
            "Student");

        Assert.Multiple(() =>
        {
            Assert.That(profileResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(explicitResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });

        var profileDetail = await profileResponse.Content.ReadFromJsonAsync<RoomDetailDto>(CompareTestFactory.JsonOptions);
        var explicitDetail = await explicitResponse.Content.ReadFromJsonAsync<RoomDetailDto>(CompareTestFactory.JsonOptions);

        Assert.Multiple(() =>
        {
            Assert.That(profileDetail!.DistanceKm, Is.EqualTo(CompareOracle.CalculateDistanceKm(bigSafe.Latitude, bigSafe.Longitude, tueba)));
            Assert.That(explicitDetail!.DistanceKm, Is.EqualTo(CompareOracle.CalculateDistanceKm(bigSafe.Latitude, bigSafe.Longitude, tnue)));
            Assert.That(explicitDetail.DistanceKm, Is.LessThan(profileDetail.DistanceKm), "BigSafe is seeded 0.2 km from TNUE.");
        });
    }

    [TestCase(CompareDatasetSeeder.PendingId)]
    [TestCase(CompareDatasetSeeder.SuspendedId)]
    public async Task LiveRoomDetailApi_HiddenSeededRooms_EnforceAntiIdorForNonOwnersAndAllowOwnerAndAdmin(string hiddenRoomId)
    {
        // BR-LST-04a: Guest, Student, and non-owner Landlord get 404 ROOM_NOT_FOUND; Owner and Admin get 200 OK.
        var guestResponse = await _factory.GetAsAsync($"/api/rooms/{hiddenRoomId}");
        var studentResponse = await _factory.GetAsAsync($"/api/rooms/{hiddenRoomId}", CompareDatasetSeeder.StudentTuebaId, "Student");
        var otherLandlordResponse = await _factory.GetAsAsync($"/api/rooms/{hiddenRoomId}", CompareDatasetSeeder.OtherLandlordId, "Landlord");
        var ownerResponse = await _factory.GetAsAsync($"/api/rooms/{hiddenRoomId}", CompareDatasetSeeder.OwnerLandlordId, "Landlord");
        var adminResponse = await _factory.GetAsAsync($"/api/rooms/{hiddenRoomId}", CompareDatasetSeeder.AdminUserId, "Admin");

        var guestBody = await guestResponse.Content.ReadAsStringAsync();
        using var guestDoc = JsonDocument.Parse(guestBody);

        Assert.Multiple(() =>
        {
            Assert.That(guestResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(guestDoc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.RoomNotFound));
            Assert.That(studentResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(otherLandlordResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(ownerResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(adminResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }
}
