using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadarUnitTests.Api;

namespace RoomToRentRadarUnitTests.TestInfrastructure;

/// <summary>
/// Reusable <see cref="WebApplicationFactory{TEntryPoint}"/> host for API integration tests,
/// backed by an isolated SQLite database and deterministic JWT/mock configuration.
/// </summary>
public sealed class TestApiFactory : IDisposable
{
    private readonly WebApplicationFactory<Program> _factory;
    private readonly bool _ownsMediaRootPath;
    private bool _disposed;

    public TestApiFactory(TestApiHostOptions? options = null)
    {
        Options = options ?? new TestApiHostOptions();
        Jwt = new TestJwtTokenBuilder(Options.JwtSigningKey, Options.JwtIssuer, Options.JwtAudience);

        DatabasePath = Options.UseFileDatabase
            ? Path.Combine(Path.GetTempPath(), $"rtrr-api-test-{Guid.NewGuid():N}.db")
            : null;

        _ownsMediaRootPath = string.IsNullOrWhiteSpace(Options.MediaRootPath);
        MediaRootPath = _ownsMediaRootPath
            ? Path.Combine(Path.GetTempPath(), $"rtrr-media-test-{Guid.NewGuid():N}")
            : Options.MediaRootPath!;

        var connectionString = DatabasePath is null
            ? "Data Source=:memory:"
            : $"Data Source={DatabasePath}";

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment(Options.Environment);
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", connectionString);
            webHost.UseSetting("Sqlite:SeedDemoRooms", BoolSetting(Options.SeedDemoRooms));
            webHost.UseSetting("Sqlite:SeedExtendedDemoData", BoolSetting(Options.SeedExtendedDemoData));
            webHost.UseSetting("DemoData:SeedPhotos", BoolSetting(Options.SeedDemoPhotos));
            webHost.UseSetting("Media:RootPath", MediaRootPath);
            webHost.UseSetting("Media:PublicBaseUrl", Options.MediaPublicBaseUrl);
            webHost.UseSetting("Jwt:SigningKey", Options.JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", Options.JwtIssuer);
            webHost.UseSetting("Jwt:Audience", Options.JwtAudience);
            webHost.UseSetting("GoogleAuth:UseMockVerifier", BoolSetting(Options.UseMockSso));
            webHost.UseSetting("Push:UseMock", BoolSetting(Options.UseMockPush));
            webHost.UseSetting("Routing:UseMock", BoolSetting(Options.UseMockRouting));
            webHost.UseSetting("Routing:OpenRouteServiceApiKey", Options.OpenRouteServiceApiKey);

            if (Options.DisableMediaBackgroundJobs)
            {
                webHost.UseSetting("Media:PhotoCleanupEnabled", "false");
                webHost.UseSetting("Media:Reconciliation:Enabled", "false");
            }

            if (Options.ExtraSettings is not null)
            {
                foreach (var (key, value) in Options.ExtraSettings)
                {
                    webHost.UseSetting(key, value);
                }
            }

            webHost.ConfigureServices(services =>
            {
                TestEmailSenderCapture.Register(services, EmailCapture);
            });

            Options.ConfigureWebHost?.Invoke(webHost);
        });

        Client = _factory.CreateClient();
    }

    public TestEmailSenderCapture EmailCapture { get; } = new();

    public TestApiHostOptions Options { get; }

    public TestJwtTokenBuilder Jwt { get; }

    public HttpClient Client { get; }

    public string? DatabasePath { get; }

    public string MediaRootPath { get; }

    public WebApplicationFactory<Program> WebApp => _factory;

    public HttpClient CreateClient()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _factory.CreateClient();
    }

    public HttpClient CreateAuthenticatedClient(
        string userId,
        string role = "Student",
        bool isVerified = true,
        TimeSpan? lifetime = null)
    {
        var client = CreateClient();
        var token = GenerateJwt(userId, role, isVerified, lifetime);
        TestJwtTokenBuilder.AttachBearerToken(client, token);
        return client;
    }

    public string GenerateJwt(
        string userId,
        string role = "Student",
        bool isVerified = true,
        TimeSpan? lifetime = null) =>
        Jwt.CreateToken(userId, role, isVerified, lifetime);

    public SqliteConnectionLease OpenDatabaseConnection()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var dbContext = _factory.Services.GetRequiredService<SqliteDbContext>();
        return SqliteConnectionLease.Acquire(dbContext);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Client.Dispose();
        _factory.Dispose();
        SqliteConnection.ClearAllPools();
        SqliteTempFileCleanup.DeleteWithSidecars(DatabasePath);

        if (_ownsMediaRootPath && Directory.Exists(MediaRootPath))
        {
            try
            {
                Directory.Delete(MediaRootPath, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup for temporary media root directory.
            }
        }
    }

    private static string BoolSetting(bool value) => value ? "true" : "false";
}
