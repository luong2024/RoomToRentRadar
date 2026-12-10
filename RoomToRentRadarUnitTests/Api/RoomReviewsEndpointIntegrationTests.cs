using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;

namespace RoomToRentRadarUnitTests.Api;

[TestFixture]
public class RoomReviewsEndpointIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";
    private const string Password = "StrongPass123";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    private TestEmailSenderCapture _emailCapture = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _emailCapture = new TestEmailSenderCapture();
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
            webHost.ConfigureServices(services => TestEmailSenderCapture.Register(services, _emailCapture));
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
    public async Task CreateUpdateListDelete_FullFlow_EnforcesRbacEtagAndAntiIdor()
    {
        var landlord = await RegisterAsync("landlord-rev@example.com", "Landlord A", UserRole.Landlord);
        var student1 = await RegisterAsync("student1-rev@ictu.edu.vn", "Student One", UserRole.Student);
        var student2 = await RegisterAsync("student2-rev@ictu.edu.vn", "Student Two", UserRole.Student);
        SeedRoom("room-rev-1", landlord.UserId);

        // Anonymous POST -> 401
        var anonPost = await _client.PostAsJsonAsync("/api/rooms/room-rev-1/reviews", new CreateRoomReviewRequest(5, "Hi"));
        Assert.That(anonPost.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        // Landlord POST -> 403
        var landlordPost = await SendJsonAsync(HttpMethod.Post, "/api/rooms/room-rev-1/reviews", landlord.Token, new CreateRoomReviewRequest(5, "Own"));
        Assert.That(landlordPost.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        // Student1 POST -> 201 + ETag
        var createResp = await SendJsonAsync(HttpMethod.Post, "/api/rooms/room-rev-1/reviews", student1.Token, new CreateRoomReviewRequest(4, "Good room"));
        Assert.That(createResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = await createResp.Content.ReadFromJsonAsync<RoomReviewDto>(JsonOptions);
        Assert.That(created, Is.Not.Null);
        Assert.That(createResp.Headers.ETag?.Tag, Is.EqualTo("\"1\""));

        // Duplicate POST by Student1 -> 409
        var dupResp = await SendJsonAsync(HttpMethod.Post, "/api/rooms/room-rev-1/reviews", student1.Token, new CreateRoomReviewRequest(5, "Dup"));
        Assert.That(dupResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        // PUT without If-Match -> 428
        var missingIfMatch = await SendJsonAsync(HttpMethod.Put, $"/api/rooms/room-rev-1/reviews/{created!.Id}", student1.Token, new UpdateRoomReviewRequest(5, "Updated"));
        Assert.That(missingIfMatch.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionRequired));

        // PUT by Student2 (anti-IDOR) -> 404
        var otherUpdate = await SendJsonAsync(HttpMethod.Put, $"/api/rooms/room-rev-1/reviews/{created.Id}", student2.Token, new UpdateRoomReviewRequest(1, "Hijack"), ifMatch: "\"1\"");
        Assert.That(otherUpdate.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        // PUT by Student1 with valid If-Match -> 200 + ETag "2"
        var validUpdate = await SendJsonAsync(HttpMethod.Put, $"/api/rooms/room-rev-1/reviews/{created.Id}", student1.Token, new UpdateRoomReviewRequest(5, "Updated!"), ifMatch: "\"1\"");
        Assert.That(validUpdate.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(validUpdate.Headers.ETag?.Tag, Is.EqualTo("\"2\""));

        // PUT with stale If-Match "1" -> 412 PreconditionFailed
        var staleUpdate = await SendJsonAsync(HttpMethod.Put, $"/api/rooms/room-rev-1/reviews/{created.Id}", student1.Token, new UpdateRoomReviewRequest(4, "Stale"), ifMatch: "\"1\"");
        Assert.That(staleUpdate.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));

        // GET anonymous -> 200 with summary & newest review
        var getResp = await _client.GetAsync("/api/rooms/room-rev-1/reviews?pageNumber=1&pageSize=10");
        Assert.That(getResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var page = await getResp.Content.ReadFromJsonAsync<RoomReviewsPageDto>(JsonOptions);
        Assert.Multiple(() =>
        {
            Assert.That(page, Is.Not.Null);
            Assert.That(page!.Summary.TotalReviews, Is.EqualTo(1));
            Assert.That(page.Summary.AverageRating, Is.EqualTo(5.0));
            Assert.That(page.Reviews.Items, Has.Count.EqualTo(1));
            Assert.That(page.Reviews.Items[0].Comment, Is.EqualTo("Updated!"));
        });

        // DELETE by Student2 (anti-IDOR) -> 404 NotFound
        var otherDelete = await SendJsonAsync<object>(HttpMethod.Delete, $"/api/rooms/room-rev-1/reviews/{created.Id}", student2.Token, null);
        Assert.That(otherDelete.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        // DELETE by Student1 -> 204
        var deleteResp = await SendJsonAsync<object>(HttpMethod.Delete, $"/api/rooms/room-rev-1/reviews/{created.Id}", student1.Token, null);
        Assert.That(deleteResp.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
    }

    [Test]
    public async Task Create_InvalidPayloadAndHiddenOrMissingRoom_Returns400And404()
    {
        var landlord = await RegisterAsync("landlord-neg@example.com", "Landlord Neg", UserRole.Landlord);
        var student = await RegisterAsync("student-neg@ictu.edu.vn", "Student Neg", UserRole.Student);
        SeedRoom("room-avail-neg", landlord.UserId, ListingStatus.Available);
        SeedRoom("room-pending-neg", landlord.UserId, ListingStatus.PendingReview);

        var badRatingLow = await SendJsonAsync(HttpMethod.Post, "/api/rooms/room-avail-neg/reviews", student.Token, new CreateRoomReviewRequest(0, "Bad"));
        var badRatingHigh = await SendJsonAsync(HttpMethod.Post, "/api/rooms/room-avail-neg/reviews", student.Token, new CreateRoomReviewRequest(6, "Bad"));
        var badComment = await SendJsonAsync(HttpMethod.Post, "/api/rooms/room-avail-neg/reviews", student.Token, new CreateRoomReviewRequest(4, new string('x', 501)));

        var missingGet = await _client.GetAsync("/api/rooms/room-does-not-exist/reviews");
        var missingPost = await SendJsonAsync(HttpMethod.Post, "/api/rooms/room-does-not-exist/reviews", student.Token, new CreateRoomReviewRequest(5, "Hi"));
        var hiddenGet = await _client.GetAsync("/api/rooms/room-pending-neg/reviews");
        var hiddenPost = await SendJsonAsync(HttpMethod.Post, "/api/rooms/room-pending-neg/reviews", student.Token, new CreateRoomReviewRequest(5, "Hi"));

        Assert.Multiple(() =>
        {
            Assert.That(badRatingLow.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(badRatingHigh.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(badComment.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(missingGet.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(missingPost.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(hiddenGet.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(hiddenPost.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    private async Task<(string Token, string UserId)> RegisterAsync(string email, string fullName, UserRole role)
    {
        var resp = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(
            Email: email,
            Password: Password,
            FullName: fullName,
            Role: role.ToString(),
            PhoneNumber: role == UserRole.Landlord ? "0912345678" : null,
            AcceptedTerms: true,
            TermsVersion: "1.0"));
        resp.EnsureSuccessStatusCode();

        var verifyResp = await _client.PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest(email, _emailCapture.GetRequiredOtp(email)));
        verifyResp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await verifyResp.Content.ReadAsStringAsync());
        var token = doc.RootElement.GetProperty("accessToken").GetString()!;
        var userId = doc.RootElement.GetProperty("user").GetProperty("id").GetString()!;
        return (token, userId);
    }

    private void SeedRoom(string roomId, string landlordId, ListingStatus status = ListingStatus.Available)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SqliteDbContext>();
        using var lease = SqliteConnectionLease.Acquire(db);
        using var cmd = lease.CreateCommand();
        var now = DateTime.UtcNow.ToString("O");
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                AddressLine, Ward, District, Latitude, Longitude, Status,
                NeedsReReview, IsSafetyVerified, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, 'Room Rev Test', 'BoardingRoom', 1500000, 1500000, 20,
                '123 Quyet Thang', 'Quyet Thang', 'Thai Nguyen', 21.585, 105.806, @status,
                0, 0, @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", roomId);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@now", now);
        cmd.ExecuteNonQuery();
    }

    private async Task<HttpResponseMessage> SendJsonAsync<T>(
        HttpMethod method,
        string url,
        string token,
        T? body,
        string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        return await _client.SendAsync(request);
    }
}
