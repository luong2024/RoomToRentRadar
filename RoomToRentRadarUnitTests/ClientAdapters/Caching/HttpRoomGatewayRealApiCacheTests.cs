using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Client.Adapters.Mocks;

namespace RoomToRentRadarUnitTests.ClientAdapters.Caching;

[TestFixture]
public class HttpRoomGatewayRealApiCacheTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";

    private string _tempDir = null!;
    private string _dbPath = null!;
    private WebApplicationFactory<Program> _factory = null!;

    [OneTimeSetUp]
    public void InitSqlite() => SQLitePCL.Batteries_V2.Init();

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rtr-real-api-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "roomtorentradar-cache.db3");
        _factory = CreateFactory();
    }

    [TearDown]
    public void TearDown()
    {
        _factory.Dispose();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test]
    [CancelAfter(30000)]
    public async Task GetRoomDetailAsync_AgainstRealApi_SecondCallReceives304AndReturnsSameDto()
    {
        var tracker = new ETagTrackingHandler(_factory.Server.CreateHandler());
        var apiOptions = new ApiOptions { BaseUrl = new Uri("http://localhost") };

        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(new InMemorySessionStore());
        services.ConfigureHttpClientDefaults(builder => builder.ConfigurePrimaryHttpMessageHandler(() => tracker));
        services.AddClientAdapters(apiOptions);
        services.AddOfflineCache(apiOptions, new CacheOptions(_dbPath));

        using var provider = services.BuildServiceProvider();
        var gateway = provider.GetRequiredService<IRoomDetailGateway>();

        var first = await gateway.GetRoomDetailAsync("seed-z115", "ICTU");
        var second = await gateway.GetRoomDetailAsync("seed-z115", "ICTU");

        Assert.That(tracker.Responses, Has.Count.EqualTo(2));
        Assert.That((int)tracker.Responses[0].StatusCode, Is.EqualTo(200));
        Assert.That(tracker.Responses[0].RequestIfNoneMatch, Is.Null);
        Assert.That((int)tracker.Responses[1].StatusCode, Is.EqualTo(304));
        Assert.That(tracker.Responses[1].RequestIfNoneMatch, Is.Not.Null.And.Not.Empty);
        Assert.That(
            JsonSerializer.Serialize(second, ApiResponseReader.JsonOptions),
            Is.EqualTo(JsonSerializer.Serialize(first, ApiResponseReader.JsonOptions)));
    }

    private static WebApplicationFactory<Program> CreateFactory()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"rtr-cache-api-{Guid.NewGuid():N}.db");
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Sqlite", $"Data Source={dbPath}");
            builder.UseSetting("Jwt:SigningKey", JwtSigningKey);
            builder.UseSetting("DemoData:SeedOnStartup", "true");
            builder.UseSetting("Database:MigrateOnStartup", "true");
        });
    }

    private sealed class ETagTrackingHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public List<(System.Net.HttpStatusCode StatusCode, string? RequestIfNoneMatch)> Responses { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var sentIfNoneMatch = request.Headers.IfNoneMatch.FirstOrDefault()?.ToString();
            var response = await base.SendAsync(request, cancellationToken);
            Responses.Add((response.StatusCode, sentIfNoneMatch));
            return response;
        }
    }
}
