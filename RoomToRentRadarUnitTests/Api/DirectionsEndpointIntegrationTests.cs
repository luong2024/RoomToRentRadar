using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Api.Middlewares;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US05 / T05.4 / UC-18 / BR-DIR-01..03 / BR-LOC-02:
/// integration tests for POST /api/rooms/{roomId}/directions, rate limiting, no audit, and coordinate privacy.
/// </summary>
[TestFixture]
public class DirectionsEndpointIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private string _dbPath = null!;
    private CapturingLoggerProvider _loggerProvider = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"rtr_dir_test_{Guid.NewGuid():N}.db");
        _loggerProvider = new CapturingLoggerProvider();
        _factory = CreateFactory(_dbPath, _loggerProvider);
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
        _loggerProvider.Dispose();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { /* ignore */ }
            }
        }
    }

    [Test]
    public void GetRoomDirections_Action_HasPostAuthorizeReadOnlyAndRateLimiting()
    {
        var action = typeof(RoomsController).GetMethod(nameof(RoomsController.GetRoomDirections));

        Assert.That(action, Is.Not.Null);
        Assert.Multiple(() =>
        {
            var post = action!.GetCustomAttribute<HttpPostAttribute>();
            Assert.That(post, Is.Not.Null);
            Assert.That(post!.Template, Is.EqualTo("{roomId}/directions"));
            Assert.That(action.GetCustomAttribute<AuthorizeAttribute>(), Is.Not.Null);
            Assert.That(action.GetCustomAttribute<AllowAnonymousAttribute>(), Is.Null);
            Assert.That(action.GetCustomAttribute<ReadOnlyEndpointAttribute>(), Is.Not.Null);
            var rateLimit = action.GetCustomAttribute<EnableRateLimitingAttribute>();
            Assert.That(rateLimit, Is.Not.Null);
            Assert.That(rateLimit!.PolicyName, Is.EqualTo("directions"));
        });
    }

    [Test]
    public async Task PostDirections_Anonymous_Returns401ProblemDetails()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/rooms/seed-z115/directions",
            new DirectionsRequest(new GeoPointDto(21.5851, 105.8066), TravelMode.Motorbike),
            JsonOptions);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.Unauthorized));
    }

    [TestCase("Student", true)]
    [TestCase("Landlord", false)]
    [TestCase("Admin", true)]
    public async Task PostDirections_AnySignedInRole_Returns200WithPathAndSteps(string role, bool isVerified)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/rooms/seed-z115/directions")
        {
            Content = JsonContent.Create(
                new DirectionsRequest(new GeoPointDto(21.5851, 105.8066), TravelMode.Motorbike),
                options: JsonOptions)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt($"user-{role}", role, isVerified));

        var response = await _client.SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var dto = await response.Content.ReadFromJsonAsync<DirectionsDto>(JsonOptions);
        Assert.That(dto, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(dto!.Mode, Is.EqualTo(TravelMode.Motorbike));
            Assert.That(dto.IsFallback, Is.False);
            Assert.That(dto.DistanceMeters, Is.GreaterThan(0));
            Assert.That(dto.DurationSeconds, Is.GreaterThan(0));
            Assert.That(dto.Path, Has.Count.GreaterThanOrEqualTo(2));
            Assert.That(dto.Steps, Has.Count.GreaterThanOrEqualTo(2));
        });
    }

    [Test]
    public async Task PostDirections_BusOrInvalidCoordinates_Returns400WithoutEchoingCoordinates()
    {
        var token = CreateJwt("student-bad", "Student", true);

        using var busReq = new HttpRequestMessage(HttpMethod.Post, "/api/rooms/seed-z115/directions")
        {
            Content = JsonContent.Create(
                new DirectionsRequest(new GeoPointDto(21.585123, 105.806678), TravelMode.Bus),
                options: JsonOptions)
        };
        busReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var busResp = await _client.SendAsync(busReq);
        var busBody = await busResp.Content.ReadAsStringAsync();

        using var coordReq = new HttpRequestMessage(HttpMethod.Post, "/api/rooms/seed-z115/directions")
        {
            Content = JsonContent.Create(
                new DirectionsRequest(new GeoPointDto(95.123456, 105.806678), TravelMode.Motorbike),
                options: JsonOptions)
        };
        coordReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var coordResp = await _client.SendAsync(coordReq);
        var coordBody = await coordResp.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(busResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(busResp.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
            Assert.That(busBody, Does.Contain(ProblemCodes.ValidationFailed));
            Assert.That(busBody, Does.Not.Contain("21.585123"));
            Assert.That(busBody, Does.Not.Contain("105.806678"));

            Assert.That(coordResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(coordBody, Does.Contain(ProblemCodes.ValidationFailed));
            Assert.That(coordBody, Does.Not.Contain("95.123456"));
            Assert.That(coordBody, Does.Not.Contain("105.806678"));
            Assert.That(_loggerProvider.JoinedMessages, Does.Not.Contain("21.585123"));
            Assert.That(_loggerProvider.JoinedMessages, Does.Not.Contain("95.123456"));
            Assert.That(_loggerProvider.JoinedMessages, Does.Not.Contain("105.806678"));
        });
    }

    [Test]
    public async Task PostDirections_MissingRoom_Returns404ProblemDetails()
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/rooms/does-not-exist/directions")
        {
            Content = JsonContent.Create(
                new DirectionsRequest(new GeoPointDto(21.5851, 105.8066), TravelMode.Walking),
                options: JsonOptions)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt("student-404", "Student", true));

        var response = await _client.SendAsync(req);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.RoomNotFound));
    }

    [Test]
    public async Task PostDirections_ValidOrFallback_WritesZeroAuditRowsAndZeroCoordinatesInLogs()
    {
        var token = CreateJwt("student-privacy", "Student", true);
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/rooms/seed-z115/directions")
        {
            Content = JsonContent.Create(
                new DirectionsRequest(new GeoPointDto(21.584321, 105.805432), TravelMode.Walking),
                options: JsonOptions)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _client.SendAsync(req);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var scope = _factory.Services.CreateScope();
        var auditRepo = scope.ServiceProvider.GetRequiredService<IAuditLogRepository>();
        var auditPage = await auditRepo.QueryAsync(new AuditLogQueryRequest());
        var auditCount = auditPage.TotalCount;

        Assert.Multiple(() =>
        {
            Assert.That(auditCount, Is.EqualTo(0));
            Assert.That(_loggerProvider.JoinedMessages, Does.Not.Contain("21.584321"));
            Assert.That(_loggerProvider.JoinedMessages, Does.Not.Contain("105.805432"));
        });
    }

    [Test]
    public async Task PostDirections_DistanceOver50Km_Returns200StraightLineFallback()
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/rooms/seed-z115/directions")
        {
            Content = JsonContent.Create(
                new DirectionsRequest(new GeoPointDto(21.0285, 105.8542), TravelMode.Motorbike),
                options: JsonOptions)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt("student-far", "Student", true));

        var response = await _client.SendAsync(req);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var dto = await response.Content.ReadFromJsonAsync<DirectionsDto>(JsonOptions);
        Assert.That(dto, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(dto!.IsFallback, Is.True);
            Assert.That(dto.StraightLineMeters, Is.GreaterThan(50_000));
            Assert.That(dto.Path, Is.Empty);
            Assert.That(dto.Steps, Is.Empty);
        });
    }

    [Test]
    public async Task PostDirections_Exceeds10PerMinutePerUser_Returns429RateLimitedWhileOtherUserSucceeds()
    {
        var userAToken = CreateJwt("student-rate-a", "Student", true);
        var userBToken = CreateJwt("student-rate-b", "Student", true);

        for (var i = 0; i < 10; i++)
        {
            using var okReq = new HttpRequestMessage(HttpMethod.Post, "/api/rooms/seed-z115/directions")
            {
                Content = JsonContent.Create(
                    new DirectionsRequest(new GeoPointDto(21.5851, 105.8066), TravelMode.Motorbike),
                    options: JsonOptions)
            };
            okReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userAToken);
            var okResp = await _client.SendAsync(okReq);
            Assert.That(okResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"Request {i + 1} should succeed.");
        }

        using var blockedReq = new HttpRequestMessage(HttpMethod.Post, "/api/rooms/seed-z115/directions")
        {
            Content = JsonContent.Create(
                new DirectionsRequest(new GeoPointDto(21.5851, 105.8066), TravelMode.Motorbike),
                options: JsonOptions)
        };
        blockedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userAToken);
        var blockedResp = await _client.SendAsync(blockedReq);

        using var otherUserReq = new HttpRequestMessage(HttpMethod.Post, "/api/rooms/seed-z115/directions")
        {
            Content = JsonContent.Create(
                new DirectionsRequest(new GeoPointDto(21.5851, 105.8066), TravelMode.Motorbike),
                options: JsonOptions)
        };
        otherUserReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userBToken);
        var otherUserResp = await _client.SendAsync(otherUserReq);

        var blockedBody = await blockedResp.Content.ReadAsStringAsync();
        Assert.Multiple(() =>
        {
            Assert.That(blockedResp.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            Assert.That(blockedResp.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
            using var doc = JsonDocument.Parse(blockedBody);
            Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.RateLimited));
            Assert.That(otherUserResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    private static WebApplicationFactory<Program> CreateFactory(string dbPath, CapturingLoggerProvider loggerProvider) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Sqlite:ConnectionString", $"Data Source={dbPath}");
            builder.UseSetting("Sqlite:SeedDemoRooms", "true");
            builder.UseSetting("Sqlite:SeedExtendedDemoData", "false");
            builder.UseSetting("Jwt:SigningKey", JwtSigningKey);
            builder.UseSetting("GoogleAuth:UseMockVerifier", "true");
            builder.UseSetting("Routing:UseMock", "true");
            builder.UseSetting("Media:PhotoCleanupEnabled", "false");
            builder.ConfigureLogging(logging => logging.AddProvider(loggerProvider));
        });

    private static string CreateJwt(string userId, string role, bool isVerified)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: "RoomToRentRadar.Api",
            audience: "RoomToRentRadar.Client",
            claims:
            [
                new Claim("sub", userId),
                new Claim("email", $"{userId}@ictu.edu.vn"),
                new Claim("role", role),
                new Claim("is_verified", isVerified ? "true" : "false"),
                new Claim("jti", Guid.NewGuid().ToString("N"))
            ],
            expires: DateTime.UtcNow.AddMinutes(15),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly List<string> _messages = [];
        public string JoinedMessages => string.Join("\n", _messages);
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(_messages);
        public void Dispose() { }

        private sealed class CapturingLogger(List<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (messages)
                {
                    messages.Add(formatter(state, exception));
                }
            }
        }
    }
}
