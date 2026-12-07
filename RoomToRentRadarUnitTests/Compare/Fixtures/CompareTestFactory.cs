using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadarUnitTests.Compare.Fixtures;

/// <summary>
/// US10 / T10.2 isolated API test host backed by SQLite with demo seeding disabled, plus JWT token
/// helpers for Guest, Student, Landlord (owner / non-owner), and Admin callers.
/// </summary>
public sealed class CompareTestFactory : IDisposable
{
    public const string JwtSigningKey = "compare-integration-test-signing-key-32-bytes-long!!";
    public const string JwtIssuer = "RoomToRentRadar.Api";
    public const string JwtAudience = "RoomToRentRadar.Client";
    public const string MediaPublicBaseUrl = "http://localhost";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly WebApplicationFactory<Program> _factory;
    private bool _disposed;

    public CompareTestFactory(bool useFileDatabase = false)
    {
        DatabasePath = useFileDatabase
            ? Path.Combine(Path.GetTempPath(), $"rtrr-compare-{Guid.NewGuid():N}.db")
            : null;

        var connectionString = DatabasePath is null ? "Data Source=:memory:" : $"Data Source={DatabasePath}";
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", connectionString);
            webHost.UseSetting("Sqlite:SeedDemoRooms", "false");
            webHost.UseSetting("Sqlite:SeedExtendedDemoData", "false");
            webHost.UseSetting("DemoData:SeedPhotos", "false");
            webHost.UseSetting("Media:PublicBaseUrl", MediaPublicBaseUrl);
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", JwtIssuer);
            webHost.UseSetting("Jwt:Audience", JwtAudience);
            webHost.UseSetting("Routing:OpenRouteServiceApiKey", "test-ors-api-key");
        });

        Client = _factory.CreateClient();
    }

    public HttpClient Client { get; }

    public string? DatabasePath { get; }

    public WebApplicationFactory<Program> WebApp => _factory;

    public void Seed(
        IReadOnlyList<CompareSeedRoom> rooms,
        IReadOnlyList<CompareSeedUser>? users = null)
    {
        using var lease = OpenConnection();
        CompareDatasetSeeder.Seed(lease.Connection, rooms, users);
    }

    public void UpdateRoomStatus(string roomId, ListingStatus newStatus)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        using var lease = OpenConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = "UPDATE Rooms SET Status = @status WHERE Id = @id;";
        cmd.Parameters.AddWithValue("@status", newStatus.ToString());
        cmd.Parameters.AddWithValue("@id", roomId);
        cmd.ExecuteNonQuery();
    }

    public long QueryScalar(string sql)
    {
        using var lease = OpenConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public static string GenerateJwt(string userId, string role)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: JwtIssuer,
            audience: JwtAudience,
            claims:
            [
                new Claim("sub", userId),
                new Claim("role", role),
                new Claim(ClaimTypes.Role, role),
                new Claim("is_verified", "true"),
                new Claim("jti", Guid.NewGuid().ToString("N"))
            ],
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public Task<HttpResponseMessage> GetAsAsync(
        string requestUri,
        string? userId = null,
        string? role = null,
        CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        if (!string.IsNullOrWhiteSpace(userId) && !string.IsNullOrWhiteSpace(role))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", GenerateJwt(userId, role));
        }

        return Client.SendAsync(request, ct);
    }

    public SqliteConnectionLease OpenConnection()
    {
        var dbContext = _factory.Services.GetRequiredService<SqliteDbContext>();
        var connection = dbContext.CreateOpenConnection();
        return new SqliteConnectionLease(connection, ownsConnection: !dbContext.OwnsSharedConnection);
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

        if (DatabasePath is null)
        {
            return;
        }

        foreach (var suffix in new[] { string.Empty, "-wal", "-shm", "-journal" })
        {
            var path = DatabasePath + suffix;
            if (File.Exists(path))
            {
                try
                {
                    File.Delete(path);
                }
                catch (IOException)
                {
                    // Best effort cleanup for temp SQLite side files.
                }
            }
        }
    }

    public sealed class SqliteConnectionLease : IDisposable
    {
        private readonly bool _ownsConnection;

        public SqliteConnectionLease(SqliteConnection connection, bool ownsConnection)
        {
            Connection = connection;
            _ownsConnection = ownsConnection;
        }

        public SqliteConnection Connection { get; }

        public void Dispose()
        {
            if (_ownsConnection)
            {
                Connection.Dispose();
            }
        }
    }
}
