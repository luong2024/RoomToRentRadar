using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US10 / T10.1 end-to-end integration tests for <c>GET /api/rooms/compare</c>
/// (UC-13, BR-CPR-02, BR-LST-04a, BR-CMP-01).
/// </summary>
[TestFixture]
public class CompareRoomsEndpointIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
            webHost.UseSetting("Sqlite:SeedDemoRooms", "false");
            webHost.UseSetting("Sqlite:SeedExtendedDemoData", "false");
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", "RoomToRentRadar.Api");
            webHost.UseSetting("Jwt:Audience", "RoomToRentRadar.Client");
        });
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task CompareRooms_AnonymousGuestWithTwoRooms_Returns200PreservingOrder()
    {
        SeedLandlordAndRoom("ll-1", "cmp-1", "Phòng trọ khép kín số 1 gần ICTU", ListingStatus.Available, 2_200_000, 22);
        SeedLandlordAndRoom("ll-1", "cmp-2", "Phòng trọ đã cho thuê số 2 gần ICTU", ListingStatus.Rented, 1_700_000, 19);

        var response = await _client.GetAsync("/api/rooms/compare?ids=cmp-2,cmp-1&campusId=ICTU");
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("campusId").GetString(), Is.EqualTo("ICTU"));
            var rooms = root.GetProperty("rooms");
            Assert.That(rooms.GetArrayLength(), Is.EqualTo(2));
            Assert.That(rooms[0].GetProperty("id").GetString(), Is.EqualTo("cmp-2"));
            Assert.That(rooms[0].GetProperty("status").GetString(), Is.EqualTo(nameof(ListingStatus.Rented)));
            Assert.That(rooms[1].GetProperty("id").GetString(), Is.EqualTo("cmp-1"));
            Assert.That(rooms[1].GetProperty("status").GetString(), Is.EqualTo(nameof(ListingStatus.Available)));

            // BR-CPR-04: cmp-2 = rent 1,700,000 / deposit 1,700,000 / area 19 m², seed utilities fully priced.
            var cmp2Metrics = rooms[0].GetProperty("valueMetrics");
            var cmp2Breakdown = cmp2Metrics.GetProperty("monthlyCostBreakdown");
            Assert.That(cmp2Metrics.GetProperty("rentPerM2Vnd").GetInt64(), Is.EqualTo(89_474));
            Assert.That(cmp2Metrics.GetProperty("estimatedMonthlyCostPerM2Vnd").GetInt64(), Is.EqualTo(118_947));
            Assert.That(cmp2Metrics.GetProperty("estimatedMoveInCostVnd").GetInt64(), Is.EqualTo(3_400_000));
            Assert.That(cmp2Breakdown.GetProperty("estimatedMonthlyTotalVnd").GetInt64(), Is.EqualTo(2_260_000));
            Assert.That(rooms[0].GetProperty("estimatedMonthlyTotalVnd").GetInt64(), Is.EqualTo(2_260_000));
            Assert.That(cmp2Breakdown.GetProperty("isUtilityPricingComplete").GetBoolean(), Is.True);
            Assert.That(cmp2Breakdown.GetProperty("hasOtherFeesNote").GetBoolean(), Is.False);
            Assert.That(cmp2Breakdown.GetProperty("assumedElectricityKwh").GetInt64(), Is.EqualTo(100));
            Assert.That(cmp2Breakdown.GetProperty("assumedWaterCubicMeters").GetInt64(), Is.EqualTo(4));
            Assert.That(cmp2Breakdown.GetProperty("waterPriceUnit").GetString(), Is.EqualTo("PerCubicMeter"));

            // BR-CPR-04: cmp-1 = rent 2,200,000 / deposit 2,200,000 / area 22 m², same seed utilities.
            var cmp1Metrics = rooms[1].GetProperty("valueMetrics");
            var cmp1Breakdown = cmp1Metrics.GetProperty("monthlyCostBreakdown");
            Assert.That(cmp1Metrics.GetProperty("rentPerM2Vnd").GetInt64(), Is.EqualTo(100_000));
            Assert.That(cmp1Metrics.GetProperty("estimatedMonthlyCostPerM2Vnd").GetInt64(), Is.EqualTo(125_455));
            Assert.That(cmp1Metrics.GetProperty("estimatedMoveInCostVnd").GetInt64(), Is.EqualTo(4_400_000));
            Assert.That(cmp1Breakdown.GetProperty("estimatedMonthlyTotalVnd").GetInt64(), Is.EqualTo(2_760_000));
            Assert.That(rooms[1].GetProperty("estimatedMonthlyTotalVnd").GetInt64(), Is.EqualTo(2_760_000));
        });
    }

    [TestCase("/api/rooms/compare")]
    [TestCase("/api/rooms/compare?ids=cmp-1")]
    [TestCase("/api/rooms/compare?ids=cmp-1,cmp-2,cmp-3,cmp-4")]
    [TestCase("/api/rooms/compare?ids=cmp-1,cmp-1")]
    [TestCase("/api/rooms/compare?ids=cmp-1,,cmp-2")]
    public async Task CompareRooms_InvalidIdsQuery_Returns400ValidationFailed(string url)
    {
        var response = await _client.GetAsync(url);
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), body);
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        using var doc = JsonDocument.Parse(body);
        Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task CompareRooms_UnknownCampus_Returns400CampusNotFound()
    {
        SeedLandlordAndRoom("ll-1", "cmp-1", "Phòng trọ khép kín số 1 gần ICTU", ListingStatus.Available, 2_000_000, 20);
        SeedLandlordAndRoom("ll-1", "cmp-2", "Phòng trọ khép kín số 2 gần ICTU", ListingStatus.Available, 2_100_000, 21);

        var response = await _client.GetAsync("/api/rooms/compare?ids=cmp-1,cmp-2&campusId=NO_SUCH_CAMPUS");
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), body);
        using var doc = JsonDocument.Parse(body);
        Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.CampusNotFound));
    }

    [Test]
    public async Task CompareRooms_HiddenOrMissingRoom_Returns404RoomNotFound()
    {
        SeedLandlordAndRoom("ll-1", "cmp-ok", "Phòng trọ công khai gần ICTU", ListingStatus.Available, 2_000_000, 20);
        SeedLandlordAndRoom("ll-1", "cmp-hidden", "Phòng đang chờ kiểm duyệt ICTU", ListingStatus.PendingReview, 1_500_000, 18);

        var hiddenResp = await _client.GetAsync("/api/rooms/compare?ids=cmp-ok,cmp-hidden");
        var missingResp = await _client.GetAsync("/api/rooms/compare?ids=cmp-ok,does-not-exist");
        var hiddenBody = await hiddenResp.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(hiddenResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), hiddenBody);
            Assert.That(missingResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            using var hiddenDoc = JsonDocument.Parse(hiddenBody);
            Assert.That(hiddenDoc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.RoomNotFound));
        });
    }

    private void SeedLandlordAndRoom(
        string landlordId,
        string roomId,
        string title,
        ListingStatus status,
        long rentVnd,
        double areaM2)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SqliteDbContext>();
        using var lease = SqliteConnectionLease.Acquire(db);

        using (var userCmd = lease.CreateCommand())
        {
            userCmd.CommandText = """
                INSERT OR IGNORE INTO Users
                    (Id, Email, NormalizedEmail, PasswordHash, FullName, PhoneNumber, Role, AuthProvider,
                     IsVerified, FailedLoginCount, SelectedCampusId, PreferredLanguage, CreatedAtUtc, UpdatedAtUtc, Version)
                VALUES
                    (@id, @email, @normEmail, 'hash', 'Landlord Test', '0912345678', 'Landlord', 'Local',
                     1, 0, 'ICTU', 'vi', '2026-11-01T00:00:00Z', '2026-11-01T00:00:00Z', 1);
                """;
            userCmd.Parameters.AddWithValue("@id", landlordId);
            userCmd.Parameters.AddWithValue("@email", $"{landlordId}@example.com");
            userCmd.Parameters.AddWithValue("@normEmail", $"{landlordId}@example.com".ToLowerInvariant());
            userCmd.ExecuteNonQuery();
        }

        using (var roomCmd = lease.CreateCommand())
        {
            roomCmd.CommandText = """
                INSERT INTO Rooms
                    (Id, LandlordId, Title, Description, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                     MaxOccupants, Furnishing, AvailableFrom, AddressLine, Ward, District, Latitude, Longitude,
                     ElectricityPriceVndPerKwh, WaterPriceVnd, WaterPriceUnit, InternetFeeVnd, ParkingFeeVnd,
                     Status, NeedsReReview, IsSafetyVerified, VerifiedAtUtc, PublishedAtUtc, CreatedAtUtc, LastUpdatedAtUtc, Version)
                VALUES
                    (@id, @ll, @title, 'Description', 'BoardingRoom', @rent, @rent, @area,
                     2, 'Basic', '2026-11-01', '123 Z115', 'Tân Thịnh', 'TP. Thái Nguyên', 21.5865, 105.8075,
                     3500, 15000, 'PerCubicMeter', 100000, 50000,
                     @status, 0, 1, '2026-11-02T00:00:00Z', '2026-11-02T00:00:00Z', '2026-11-01T00:00:00Z', '2026-11-10T00:00:00Z', 1);
                """;
            roomCmd.Parameters.AddWithValue("@id", roomId);
            roomCmd.Parameters.AddWithValue("@ll", landlordId);
            roomCmd.Parameters.AddWithValue("@title", title);
            roomCmd.Parameters.AddWithValue("@rent", rentVnd);
            roomCmd.Parameters.AddWithValue("@area", areaM2);
            roomCmd.Parameters.AddWithValue("@status", status.ToString());
            roomCmd.ExecuteNonQuery();
        }
    }
}
