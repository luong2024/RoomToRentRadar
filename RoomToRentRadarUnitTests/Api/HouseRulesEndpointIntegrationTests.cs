using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.Application;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US11 / T11.1 end-to-end HTTP integration tests over SQLite:
/// <c>PUT /api/landlord/rooms/{roomId}/house-rules</c>,
/// <c>GET /api/landlord/rooms/{roomId}/house-rules/versions</c>,
/// and <c>GET /api/rooms/{roomId}</c> reflecting the latest version (AC1, AC3, BR-HR-01..02).
/// </summary>
[TestFixture]
public class HouseRulesEndpointIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";
    private const string StudentId = "hr-student-1";
    private const string RoomId = "hr-room-1";

    private string _landlordId = null!;
    private string _otherLandlordId = null!;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public async Task SetUp()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
            webHost.UseSetting("Sqlite:SeedDemoRooms", "false");
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", "RoomToRentRadar.Api");
            webHost.UseSetting("Jwt:Audience", "RoomToRentRadar.Client");
        });
        _client = _factory.CreateClient();

        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var rooms = scope.ServiceProvider.GetRequiredService<IRoomRepository>();

        var landlord1 = User.RegisterLocal(
            "landlord1@example.com",
            "hash",
            "Landlord One",
            UserRole.Landlord,
            "0987654321",
            null,
            DateTime.UtcNow);
        var landlord2 = User.RegisterLocal(
            "landlord2@example.com",
            "hash",
            "Landlord Two",
            UserRole.Landlord,
            "0987654322",
            null,
            DateTime.UtcNow);
        _landlordId = landlord1.Id;
        _otherLandlordId = landlord2.Id;

        await users.AddAsync(landlord1);
        await users.AddAsync(landlord2);

        var room = AppTestData.NewRoom(RoomId, landlordId: _landlordId, status: ListingStatus.Available, version: 1);
        await rooms.AddAsync(room);
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static string GenerateJwt(string userId, string role)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: "RoomToRentRadar.Api",
            audience: "RoomToRentRadar.Client",
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId),
                new Claim("role", role)
            ],
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static UpdateHouseRulesRequest SampleRules(
        GuestPolicy guestPolicy = GuestPolicy.DaytimeOnly,
        string? otherRules = "Keep hallway clean") =>
        new(
            QuietHoursStart: "22:00",
            QuietHoursEnd: "06:00",
            CurfewTime: "23:30",
            GuestPolicy: guestPolicy,
            GuestPolicyNote: "No overnight guests",
            CookingPolicy: CookingPolicy.SharedKitchenOnly,
            ParkingAvailable: true,
            ParkingRules: "Ground floor yard",
            PetsAllowed: false,
            SmokingAllowed: false,
            OtherRules: otherRules);

    [Test]
    public async Task UpdateAndListHouseRules_CreatesImmutableVersionsNewestFirstAndUpdatesRoomDetail()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", GenerateJwt(_landlordId, "Landlord"));

        var put1 = await _client.PutAsJsonAsync(
            $"/api/landlord/rooms/{RoomId}/house-rules",
            SampleRules(GuestPolicy.Allowed, "Version 1 rules"),
            JsonOptions);

        Assert.That(put1.StatusCode, Is.EqualTo(HttpStatusCode.OK), await put1.Content.ReadAsStringAsync());
        var v1 = await put1.Content.ReadFromJsonAsync<HouseRulesDto>(JsonOptions);
        Assert.That(v1!.VersionNumber, Is.EqualTo(1));

        var put2 = await _client.PutAsJsonAsync(
            $"/api/landlord/rooms/{RoomId}/house-rules",
            SampleRules(GuestPolicy.NotAllowed, "Version 2 rules"),
            JsonOptions);

        Assert.That(put2.StatusCode, Is.EqualTo(HttpStatusCode.OK), await put2.Content.ReadAsStringAsync());
        var v2 = await put2.Content.ReadFromJsonAsync<HouseRulesDto>(JsonOptions);
        Assert.That(v2!.VersionNumber, Is.EqualTo(2));

        var listResp = await _client.GetAsync($"/api/landlord/rooms/{RoomId}/house-rules/versions");
        Assert.That(listResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var versions = await listResp.Content.ReadFromJsonAsync<List<HouseRulesDto>>(JsonOptions);

        Assert.Multiple(() =>
        {
            Assert.That(versions, Has.Count.EqualTo(2));
            Assert.That(versions![0].VersionNumber, Is.EqualTo(2));
            Assert.That(versions[0].OtherRules, Is.EqualTo("Version 2 rules"));
            Assert.That(versions[1].VersionNumber, Is.EqualTo(1));
            Assert.That(versions[1].OtherRules, Is.EqualTo("Version 1 rules"));
        });

        // US11 AC1 + AC3: public room detail reflects the latest house-rules version.
        _client.DefaultRequestHeaders.Authorization = null;
        var detailResp = await _client.GetAsync($"/api/rooms/{RoomId}");
        Assert.That(detailResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var detail = await detailResp.Content.ReadFromJsonAsync<RoomDetailDto>(JsonOptions);

        Assert.Multiple(() =>
        {
            Assert.That(detail!.HouseRules, Is.Not.Null);
            Assert.That(detail.HouseRules!.VersionNumber, Is.EqualTo(2));
            Assert.That(detail.HouseRules.GuestPolicy, Is.EqualTo(GuestPolicy.NotAllowed));
            Assert.That(detail.HouseRules.QuietHoursStart, Is.EqualTo("22:00"));
        });
    }

    [Test]
    public async Task HouseRulesEndpoints_Unauthenticated_Returns401()
    {
        var putResp = await _client.PutAsJsonAsync(
            $"/api/landlord/rooms/{RoomId}/house-rules",
            SampleRules(),
            JsonOptions);
        var getResp = await _client.GetAsync($"/api/landlord/rooms/{RoomId}/house-rules/versions");

        Assert.Multiple(() =>
        {
            Assert.That(putResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(getResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task HouseRulesEndpoints_StudentRole_Returns403()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", GenerateJwt(StudentId, "Student"));

        var putResp = await _client.PutAsJsonAsync(
            $"/api/landlord/rooms/{RoomId}/house-rules",
            SampleRules(),
            JsonOptions);
        var getResp = await _client.GetAsync($"/api/landlord/rooms/{RoomId}/house-rules/versions");

        Assert.Multiple(() =>
        {
            Assert.That(putResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(getResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task HouseRulesEndpoints_ForeignRoom_Returns404AntiIdor()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", GenerateJwt(_otherLandlordId, "Landlord"));

        var putResp = await _client.PutAsJsonAsync(
            $"/api/landlord/rooms/{RoomId}/house-rules",
            SampleRules(),
            JsonOptions);
        var getResp = await _client.GetAsync($"/api/landlord/rooms/{RoomId}/house-rules/versions");

        Assert.Multiple(() =>
        {
            Assert.That(putResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(getResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task UpdateHouseRules_InvalidTimeFormat_Returns400ProblemDetails()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", GenerateJwt(_landlordId, "Landlord"));

        var badPayload = SampleRules() with { QuietHoursStart = "25:99" };
        var putResp = await _client.PutAsJsonAsync(
            $"/api/landlord/rooms/{RoomId}/house-rules",
            badPayload,
            JsonOptions);

        Assert.That(putResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(putResp.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));

        using var problem = JsonDocument.Parse(await putResp.Content.ReadAsStringAsync());
        Assert.That(problem.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo("INVALID_TIME_FORMAT"));
    }

    [Test]
    public async Task UpdateHouseRules_MissingRequiredBooleans_Returns400BadRequest()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", GenerateJwt(_landlordId, "Landlord"));

        using var content = new StringContent(
            """{"guestPolicy":"Allowed","cookingPolicy":"Allowed"}""",
            Encoding.UTF8,
            "application/json");
        var putResp = await _client.PutAsync($"/api/landlord/rooms/{RoomId}/house-rules", content);

        Assert.That(putResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task UpdateHouseRules_InvalidEnumValueInJson_Returns400BadRequest()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", GenerateJwt(_landlordId, "Landlord"));

        using var content = new StringContent(
            """{"guestPolicy":"Bogus","cookingPolicy":"Allowed","parkingAvailable":true,"petsAllowed":false,"smokingAllowed":false}""",
            Encoding.UTF8,
            "application/json");
        var putResp = await _client.PutAsync($"/api/landlord/rooms/{RoomId}/house-rules", content);

        Assert.That(putResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task ListHouseRulesVersions_NoRulesDeclared_Returns200EmptyArray()
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", GenerateJwt(_landlordId, "Landlord"));

        var getResp = await _client.GetAsync($"/api/landlord/rooms/{RoomId}/house-rules/versions");

        Assert.That(getResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var versions = await getResp.Content.ReadFromJsonAsync<List<HouseRulesDto>>(JsonOptions);
        Assert.That(versions, Is.Empty);
    }

    [Test]
    public async Task UpdateHouseRules_ConcurrencyConflict_Returns409ProblemDetails()
    {
        var conflictRepo = Substitute.For<IRoomRepository>();
        var room = AppTestData.NewRoom(RoomId, landlordId: _landlordId, status: ListingStatus.Available, version: 1);
        conflictRepo.GetOwnedByIdAsync(RoomId, _landlordId, Arg.Any<CancellationToken>()).Returns(room);
        conflictRepo.UpdateAsync(Arg.Any<Room>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new RoomToRentRadar.Domain.Exceptions.ConcurrencyConflictException("Version mismatch"));

        using var conflictFactory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.AddScoped<IRoomRepository>(_ => conflictRepo)));
        using var conflictClient = conflictFactory.CreateClient();
        conflictClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", GenerateJwt(_landlordId, "Landlord"));

        var putResp = await conflictClient.PutAsJsonAsync(
            $"/api/landlord/rooms/{RoomId}/house-rules",
            SampleRules(),
            JsonOptions);

        Assert.That(putResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(putResp.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));

        using var problem = JsonDocument.Parse(await putResp.Content.ReadAsStringAsync());
        Assert.That(problem.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo("CONCURRENCY_CONFLICT"));
    }
}
