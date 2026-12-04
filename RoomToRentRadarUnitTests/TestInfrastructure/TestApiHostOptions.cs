using Microsoft.AspNetCore.Hosting;

namespace RoomToRentRadarUnitTests.TestInfrastructure;

/// <summary>
/// Immutable configuration options for <see cref="TestApiFactory"/>.
/// Defaults isolate SQLite in-memory, disable demo seeding, and provide deterministic JWT settings.
/// </summary>
public sealed record TestApiHostOptions
{
    public string Environment { get; init; } = "Development";

    public bool UseFileDatabase { get; init; }

    public bool SeedDemoRooms { get; init; }

    public bool SeedExtendedDemoData { get; init; }

    public bool SeedDemoPhotos { get; init; }

    public bool UseMockSso { get; init; } = true;

    public bool UseMockPush { get; init; } = true;

    public bool UseMockRouting { get; init; }

    public bool DisableMediaBackgroundJobs { get; init; } = true;

    public string? MediaRootPath { get; init; }

    public string MediaPublicBaseUrl { get; init; } = "http://localhost";

    public string OpenRouteServiceApiKey { get; init; } = "test-ors-api-key";

    public string JwtSigningKey { get; init; } = TestJwtTokenBuilder.DefaultSigningKey;

    public string JwtIssuer { get; init; } = TestJwtTokenBuilder.DefaultIssuer;

    public string JwtAudience { get; init; } = TestJwtTokenBuilder.DefaultAudience;

    public IReadOnlyDictionary<string, string?>? ExtraSettings { get; init; }

    public Action<IWebHostBuilder>? ConfigureWebHost { get; init; }
}
