using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Api.Features.Listings;
using RoomToRentRadar.Api.Features.Nearby;
using RoomToRentRadar.Api.Tests.Infrastructure;
using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.Shared.Serialization;
using RoomToRentRadar.SqliteDataAccess;
using RoomToRentRadar.UseCases.Listings;
using RoomToRentRadar.UseCases.Nearby;

namespace RoomToRentRadar.Api.Tests.Integration;

[TestFixture]
public sealed class NearbyEndpointTests
{
    private static readonly Guid PublishedListingId = TestListingsSeed.IdFor(3);
    private const double ListingLat = 10.703;
    private const double ListingLng = 106.703;

    private readonly FakePlacesProvider _provider = new();
    private ListingsApiFactory _factory = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new ListingsApiFactory(services =>
        {
            services.RemoveAll<IPlacesProvider>();
            services.AddSingleton<IPlacesProvider>(_provider);
            // The limiter partition is per-IP and shared across the fixture run, and
            // the quota guard singleton would otherwise reject calls past its budget.
            services.Configure<NearbyOptions>(options =>
            {
                options.RateLimitPerMinute = 1000;
                options.DailyCallBudget = 100_000;
            });
        });
        await _factory.InitializeDatabaseAsync();
        _client = _factory.CreateClient();
    }

    [SetUp]
    public async Task SetUp()
    {
        await _factory.ResetDataAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await TestListingsSeed.SeedAsync(dbContext);
        (_factory.Services.GetRequiredService<IMemoryCache>() as MemoryCache)?.Clear();
        _provider.Reset();
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task GetListingNearby_ProviderReturnsPlaces_ReturnsGroupedSortedItems()
    {
        _provider.Handler = _ => new PlacesSearchResult(
        [
            Place("School near", "school", ListingLat + 0.001, ListingLng),
            Place("School mid", "school", ListingLat + 0.002, ListingLng),
            Place("School far", "school", ListingLat + 0.003, ListingLng),
            Place("Clinic a", "pharmacy", ListingLat + 0.0015, ListingLng, rating: 4.2),
            Place("Clinic b", "hospital", ListingLat + 0.0025, ListingLng)
        ]);

        var response = await GetListingNearbyAsync(PublishedListingId, "categories=education,health");
        var payload = await ReadPayloadAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(payload.Stale, Is.False);
            Assert.That(payload.Unavailable, Is.False);
            Assert.That(payload.Attribution, Is.EqualTo("Powered by Google"));
            Assert.That(
                payload.Groups.Select(group => group.Category),
                Is.EqualTo(new[] { AmenityCategory.Education, AmenityCategory.Health }));
            Assert.That(payload.Groups.Select(group => group.RadiusKm), Is.All.EqualTo(3d));

            var schools = payload.Groups[0].Items;
            Assert.That(schools.Select(item => item.Name), Is.EqualTo(
                new[] { "School near", "School mid", "School far" }));
            Assert.That(
                schools.Select(item => item.DistanceM),
                Is.Ordered.Ascending);
            Assert.That(
                schools[0].DistanceM,
                Is.EqualTo(ExpectedMeters(ListingLat, ListingLng, ListingLat + 0.001, ListingLng)));
            Assert.That(payload.Groups[1].Items[0].Rating, Is.EqualTo(4.2));

            Assert.That(_provider.CallCount, Is.EqualTo(1));
            Assert.That(_provider.Calls[0].RadiusKm, Is.EqualTo(3d));
            Assert.That(
                _provider.Calls[0].Categories,
                Is.EquivalentTo(new[] { AmenityCategory.Education, AmenityCategory.Health }));
        });
    }

    [Test]
    public async Task GetListingNearby_CategoriesOmitted_PlansOneRequestPerDefaultRadius()
    {
        _provider.Handler = request => new PlacesSearchResult(
        [
            Place(
                $"place-{request.RadiusKm:0.###}",
                ProviderTypeFor(request.Categories[0]),
                request.Latitude + 0.0005,
                request.Longitude + 0.0005)
        ]);

        var response = await GetListingNearbyAsync(PublishedListingId, query: null);
        var payload = await ReadPayloadAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(_provider.CallCount, Is.EqualTo(4));
            // Plans now run in parallel, so the call order is nondeterministic.
            Assert.That(
                _provider.Calls.Select(call => call.RadiusKm),
                Is.EquivalentTo(new[] { 1d, 1.5d, 2d, 3d }));
            Assert.That(
                _provider.Calls.Select(call => call.Categories.Count),
                Is.EquivalentTo(new[] { 2, 1, 1, 2 }));
            Assert.That(
                payload.Groups.Select(group => group.Category),
                Is.EqualTo(new[]
                {
                    AmenityCategory.Shopping,
                    AmenityCategory.Transport,
                    AmenityCategory.Administration,
                    AmenityCategory.Education
                }));
            Assert.That(
                payload.Groups.Select(group => group.RadiusKm),
                Is.EqualTo(new[] { 1d, 1.5d, 2d, 3d }));
        });
    }

    [Test]
    public async Task GetListingNearby_Response_UsesSnakeCaseAndCamelCaseWireValues()
    {
        _provider.Handler = _ => new PlacesSearchResult(
        [
            Place("Quán cà phê", "cafe", ListingLat + 0.001, ListingLng, address: "1 Lê Lợi")
        ]);

        var response = await GetListingNearbyAsync(PublishedListingId, "categories=food_leisure");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;

        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("stale").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("unavailable").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("attribution").GetString(), Is.EqualTo("Powered by Google"));
            Assert.That(root.TryGetProperty("fetchedAtUtc", out _), Is.True);

            var group = root.GetProperty("groups")[0];
            Assert.That(group.GetProperty("category").GetString(), Is.EqualTo("food_leisure"));
            Assert.That(group.GetProperty("radiusKm").GetDouble(), Is.EqualTo(1d));

            var item = group.GetProperty("items")[0];
            Assert.That(item.GetProperty("name").GetString(), Is.EqualTo("Quán cà phê"));
            Assert.That(item.GetProperty("category").GetString(), Is.EqualTo("food_leisure"));
            Assert.That(item.GetProperty("distanceM").GetInt32(), Is.GreaterThan(0));
            Assert.That(item.GetProperty("latitude").GetDouble(), Is.EqualTo(ListingLat + 0.001));
            Assert.That(item.GetProperty("address").GetString(), Is.EqualTo("1 Lê Lợi"));
        });
    }

    [Test]
    public async Task GetListingNearby_RepeatedRequestWithinTtl_CallsProviderOnce()
    {
        _provider.Handler = _ => new PlacesSearchResult(
        [
            Place("School", "school", ListingLat + 0.001, ListingLng)
        ]);

        var first = await ReadPayloadAsync(
            await GetListingNearbyAsync(PublishedListingId, "categories=education"));
        var second = await ReadPayloadAsync(
            await GetListingNearbyAsync(PublishedListingId, "categories=education"));

        Assert.Multiple(() =>
        {
            Assert.That(_provider.CallCount, Is.EqualTo(1));
            Assert.That(
                second.Groups[0].Items.Select(item => item.Name),
                Is.EqualTo(first.Groups[0].Items.Select(item => item.Name)));
            Assert.That(second.Stale, Is.False);
        });
    }

    [Test]
    public async Task GetListingNearby_ConcurrentRequests_FetchesOnce()
    {
        _provider.Handler = _ =>
        {
            Thread.Sleep(75);
            return new PlacesSearchResult(
            [
                Place("School", "school", ListingLat + 0.001, ListingLng)
            ]);
        };

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10)
                .Select(_ => _client.GetAsync(
                    ListingNearbyUrl(PublishedListingId, "categories=education"))));

        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(
                    responses.Select(response => response.StatusCode),
                    Is.All.EqualTo(HttpStatusCode.OK));
                Assert.That(_provider.CallCount, Is.EqualTo(1));
            });
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Test]
    public async Task GetListingNearby_ExpiredWithinGrace_ProviderFails_ServesStale()
    {
        _provider.Handler = _ => new PlacesSearchResult(
        [
            Place("School", "school", ListingLat + 0.001, ListingLng)
        ]);
        await ReadPayloadAsync(await GetListingNearbyAsync(PublishedListingId, "categories=education"));

        await ExpireCacheRowAsync(
            "categories=education",
            expiresAtUtc: DateTime.UtcNow.AddMinutes(-1),
            staleUntilUtc: DateTime.UtcNow.AddHours(1));
        _provider.Handler = null;

        var response = await GetListingNearbyAsync(PublishedListingId, "categories=education");
        var payload = await ReadPayloadAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(payload.Stale, Is.True);
            Assert.That(payload.Unavailable, Is.False);
            Assert.That(payload.Groups, Has.Count.EqualTo(1));
            Assert.That(payload.Groups[0].Items[0].Name, Is.EqualTo("School"));
            Assert.That(_provider.CallCount, Is.EqualTo(2), "an expired entry must attempt a refresh");
        });
    }

    [Test]
    public async Task GetListingNearby_ExpiredBeyondGrace_ProviderFails_ReturnsUnavailableAndCleansUp()
    {
        _provider.Handler = _ => new PlacesSearchResult(
        [
            Place("School", "school", ListingLat + 0.001, ListingLng)
        ]);
        await ReadPayloadAsync(await GetListingNearbyAsync(PublishedListingId, "categories=education"));

        await ExpireCacheRowAsync(
            "categories=education",
            expiresAtUtc: DateTime.UtcNow.AddDays(-2),
            staleUntilUtc: DateTime.UtcNow.AddDays(-1));
        _provider.Handler = null;

        var response = await GetListingNearbyAsync(PublishedListingId, "categories=education");
        var payload = await ReadPayloadAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(payload.Stale, Is.False);
            Assert.That(payload.Unavailable, Is.True);
            Assert.That(payload.Attribution, Is.Null);
            Assert.That(payload.Groups, Is.Empty);
        });

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.That(
            await dbContext.NearbyAmenitiesCache.CountAsync(),
            Is.Zero,
            "entries past the stale window are deleted opportunistically");
    }

    [Test]
    public async Task GetListingNearby_ProviderFailure_SecondRequestSkipsProviderForNegativeTtl()
    {
        _provider.Handler = _ => null;

        var first = await ReadPayloadAsync(
            await GetListingNearbyAsync(PublishedListingId, "categories=education"));
        var second = await ReadPayloadAsync(
            await GetListingNearbyAsync(PublishedListingId, "categories=education"));

        Assert.Multiple(() =>
        {
            Assert.That(first.Unavailable, Is.True);
            Assert.That(second.Unavailable, Is.True);
            Assert.That(_provider.CallCount, Is.EqualTo(1), "the negative cache must protect the quota");
        });
    }

    [Test]
    public async Task GetListingNearby_ProviderReturnsEmpty_ReportsCleanEmptyResultAndCachesIt()
    {
        _provider.Handler = _ => new PlacesSearchResult([]);

        var first = await ReadPayloadAsync(
            await GetListingNearbyAsync(PublishedListingId, "categories=education"));
        var second = await ReadPayloadAsync(
            await GetListingNearbyAsync(PublishedListingId, "categories=education"));

        Assert.Multiple(() =>
        {
            Assert.That(first.Unavailable, Is.False);
            Assert.That(first.Stale, Is.False);
            Assert.That(first.Groups, Is.Empty);
            Assert.That(first.Attribution, Is.Null);
            Assert.That(second.Unavailable, Is.False);
            Assert.That(
                _provider.CallCount,
                Is.EqualTo(1),
                "a genuine empty result is cacheable, unlike a provider failure");
        });
    }

    [Test]
    public async Task GetListingNearby_PartialProviderFailure_FlagsUnavailableWithRemainingGroups()
    {
        _provider.Handler = request => request.RadiusKm == 1.5d
            ? null
            : new PlacesSearchResult(
            [
                Place(
                    $"place-{request.RadiusKm:0.###}",
                    ProviderTypeFor(request.Categories[0]),
                    request.Latitude + 0.0005,
                    request.Longitude + 0.0005)
            ]);

        var response = await GetListingNearbyAsync(PublishedListingId, query: null);
        var payload = await ReadPayloadAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(payload.Unavailable, Is.True);
            Assert.That(payload.Stale, Is.False);
            Assert.That(payload.Attribution, Is.EqualTo("Powered by Google"));
            Assert.That(
                payload.Groups.Select(group => group.Category),
                Is.EqualTo(new[]
                {
                    AmenityCategory.Shopping,
                    AmenityCategory.Administration,
                    AmenityCategory.Education
                }));
        });
    }

    [Test]
    public async Task GetListingNearby_CapsItemsPerCategoryAtTen()
    {
        _provider.Handler = _ => new PlacesSearchResult(
            Enumerable.Range(0, 15)
                .Select(index => Place(
                    $"School {index:D2}",
                    "school",
                    ListingLat + (index + 1) * 0.001,
                    ListingLng))
                .ToList());

        var payload = await ReadPayloadAsync(
            await GetListingNearbyAsync(PublishedListingId, "categories=education"));

        Assert.Multiple(() =>
        {
            Assert.That(payload.Groups, Has.Count.EqualTo(1));
            Assert.That(payload.Groups[0].Items, Has.Count.EqualTo(NearbyLimits.MaxPerGroup));
            Assert.That(payload.Groups[0].Items[0].Name, Is.EqualTo("School 00"));
            Assert.That(payload.Groups[0].Items[9].Name, Is.EqualTo("School 09"));
        });
    }

    [Test]
    public async Task GetListingNearby_UnknownProviderTypes_AreDropped()
    {
        _provider.Handler = _ => new PlacesSearchResult(
        [
            Place("Bakery", "bakery", ListingLat + 0.001, ListingLng),
            Place("Cafe", "cafe", ListingLat + 0.002, ListingLng)
        ]);

        var payload = await ReadPayloadAsync(
            await GetListingNearbyAsync(PublishedListingId, "categories=food_leisure"));

        Assert.Multiple(() =>
        {
            Assert.That(payload.Groups, Has.Count.EqualTo(1));
            Assert.That(payload.Groups[0].Items.Select(item => item.Name), Is.EqualTo(new[] { "Cafe" }));
        });
    }

    [TestCase(20)]
    [TestCase(21)]
    [TestCase(22)]
    [TestCase(23)]
    [TestCase(24)]
    public async Task GetListingNearby_NonPublishedListing_ReturnsNotFound(int seedIndex)
    {
        var response = await GetListingNearbyAsync(TestListingsSeed.IdFor(seedIndex), query: null);
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(code, Is.EqualTo(ListingProblemFactory.ListingNotFound));
        });
        Assert.That(_provider.CallCount, Is.Zero);
    }

    [Test]
    public async Task GetListingNearby_UnknownListing_ReturnsNotFound()
    {
        var response = await GetListingNearbyAsync(Guid.NewGuid(), query: null);
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(code, Is.EqualTo(ListingProblemFactory.ListingNotFound));
        });
    }

    [Test]
    public async Task GetListingNearby_UnknownCategory_ReturnsInvalidCategories()
    {
        var response = await GetListingNearbyAsync(PublishedListingId, "categories=education,nightlife");
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(code, Is.EqualTo(NearbyErrorCodes.InvalidCategories));
        });
        Assert.That(_provider.CallCount, Is.Zero);
    }

    [Test]
    public async Task GetAreaNearby_ValidRequest_UsesSingleRadiusForAllCategories()
    {
        _provider.Handler = request => new PlacesSearchResult(
        [
            Place("School", "school", request.Latitude + 0.001, request.Longitude),
            Place("Clinic", "clinic", request.Latitude + 0.002, request.Longitude)
        ]);

        var response = await _client.GetAsync(
            $"/api/v1/amenities/nearby?lat={Format(ListingLat)}&lng={Format(ListingLng)}&radius_km=2&categories=education,health");
        var payload = await ReadPayloadAsync(response);

        var school = payload.Groups[0].Items[0];
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(_provider.CallCount, Is.EqualTo(1));
            Assert.That(_provider.Calls[0].RadiusKm, Is.EqualTo(2d));
            Assert.That(payload.Groups.Select(group => group.RadiusKm), Is.All.EqualTo(2d));
            Assert.That(
                payload.Groups.Select(group => group.Category),
                Is.EqualTo(new[] { AmenityCategory.Education, AmenityCategory.Health }));
            Assert.That(
                school.DistanceM,
                Is.EqualTo(ExpectedMeters(ListingLat, ListingLng, school.Latitude, school.Longitude)));
        });
    }

    [Test]
    public async Task GetAreaNearby_SecondAnchorInSameCell_ServesSharedCacheWithRecomputedDistance()
    {
        _provider.Handler = request => new PlacesSearchResult(
        [
            Place("Bus station", "bus_station", request.Latitude + 0.0006, request.Longitude)
        ]);

        var cell = GeohashCell.Encode(ListingLat, ListingLng);
        var (cellLat, cellLng) = GeohashCell.DecodeCenter(cell);
        var secondLat = cellLat + 0.0002;
        var secondLng = cellLng + 0.0002;
        Assert.That(GeohashCell.Encode(secondLat, secondLng), Is.EqualTo(cell));

        var first = await ReadPayloadAsync(await _client.GetAsync(
            $"/api/v1/amenities/nearby?lat={Format(ListingLat)}&lng={Format(ListingLng)}&radius_km=1.5&categories=transport"));
        var second = await ReadPayloadAsync(await _client.GetAsync(
            $"/api/v1/amenities/nearby?lat={secondLat.ToString(System.Globalization.CultureInfo.InvariantCulture)}&lng={secondLng.ToString(System.Globalization.CultureInfo.InvariantCulture)}&radius_km=1.5&categories=transport"));

        var place = first.Groups[0].Items[0];
        Assert.Multiple(() =>
        {
            Assert.That(_provider.CallCount, Is.EqualTo(1), "anchors in one cell share a provider request");
            Assert.That(
                first.Groups[0].Items[0].DistanceM,
                Is.EqualTo(ExpectedMeters(ListingLat, ListingLng, place.Latitude, place.Longitude)));
            Assert.That(
                second.Groups[0].Items[0].DistanceM,
                Is.EqualTo(ExpectedMeters(secondLat, secondLng, place.Latitude, place.Longitude)));
        });
    }

    [Test]
    public async Task GetAreaNearby_MissingCoordinates_ReturnsCoordinatesMissing()
    {
        var response = await _client.GetAsync("/api/v1/amenities/nearby");
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(code, Is.EqualTo(NearbyErrorCodes.CoordinatesMissing));
        });
        Assert.That(_provider.CallCount, Is.Zero);
    }

    [TestCase("lat=999&lng=106.7")]
    [TestCase("lat=10.7&lng=999")]
    [TestCase("lat=0&lng=0")]
    [TestCase("lat=abc&lng=106.7")]
    public async Task GetAreaNearby_InvalidCoordinates_ReturnsCoordinatesMissing(string query)
    {
        var response = await _client.GetAsync($"/api/v1/amenities/nearby?{query}");
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(code, Is.EqualTo(NearbyErrorCodes.CoordinatesMissing));
        });
    }

    [TestCase("0.1")]
    [TestCase("6")]
    [TestCase("-1")]
    [TestCase("abc")]
    public async Task GetAreaNearby_InvalidRadius_ReturnsInvalidRadiusProblem(string radiusKm)
    {
        var response = await _client.GetAsync(
            $"/api/v1/amenities/nearby?lat={Format(ListingLat)}&lng={Format(ListingLng)}&radius_km={radiusKm}");
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(code, Is.EqualTo(NearbyErrorCodes.InvalidRadius));
        });
        Assert.That(_provider.CallCount, Is.Zero);
    }

    private Task<HttpResponseMessage> GetListingNearbyAsync(Guid listingId, string? query)
        => _client.GetAsync(ListingNearbyUrl(listingId, query));

    private static string ListingNearbyUrl(Guid listingId, string? query)
        => $"/api/v1/listings/{listingId}/nearby-amenities"
           + (string.IsNullOrWhiteSpace(query) ? string.Empty : $"?{query}");

    private async Task ExpireCacheRowAsync(string query, DateTime expiresAtUtc, DateTime staleUntilUtc)
    {
        var radius = query.Contains("education", StringComparison.Ordinal) ? 3d : 1.5d;
        IReadOnlyList<AmenityCategory> categories = query.Contains("education", StringComparison.Ordinal)
            ? new List<AmenityCategory> { AmenityCategory.Education }
            : [AmenityCategory.Transport];
        var cacheKey = NearbyCacheKey.Build(
            GeohashCell.Encode(ListingLat, ListingLng),
            radius,
            categories,
            "google");

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entry = await dbContext.NearbyAmenitiesCache.SingleAsync(row => row.CacheKey == cacheKey);
        entry.ExpiresAtUtc = expiresAtUtc;
        entry.StaleUntilUtc = staleUntilUtc;
        await dbContext.SaveChangesAsync();
    }

    private static string Format(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    private static PlacesPlace Place(
        string name,
        string providerType,
        double latitude,
        double longitude,
        string? address = null,
        double? rating = null)
        => new(name, providerType, [providerType], latitude, longitude, address, rating);

    private static string ProviderTypeFor(AmenityCategory category) => category switch
    {
        AmenityCategory.Education => "school",
        AmenityCategory.Shopping => "supermarket",
        AmenityCategory.Transport => "bus_station",
        AmenityCategory.Health => "hospital",
        AmenityCategory.Administration => "police",
        _ => "cafe"
    };

    private static int ExpectedMeters(double fromLat, double fromLng, double toLat, double toLng)
        => (int)Math.Round(
            GeoDistance.HaversineKm(fromLat, fromLng, toLat, toLng) * 1000d,
            MidpointRounding.AwayFromZero);

    private static async Task<NearbyAmenitiesDto> ReadPayloadAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var payload = await response.Content.ReadFromJsonAsync<NearbyAmenitiesDto>(ApiJson.Options);
        Assert.That(payload, Is.Not.Null);
        return payload!;
    }

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out var code)
            ? code.GetString()
            : null;
    }
}

[TestFixture]
public sealed class NearbyRateLimitTests
{
    private static readonly Guid PublishedListingId = TestListingsSeed.IdFor(3);

    private ListingsApiFactory _factory = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new ListingsApiFactory(services =>
            services.Configure<NearbyOptions>(options =>
            {
                // The real provider is resolved here: keeping it on Google without a key makes it
                // answer null immediately, so this fixture never reaches the network.
                options.Provider = "google";
                options.RateLimitPerMinute = 2;
            }));
        await _factory.InitializeDatabaseAsync();
        _client = _factory.CreateClient();
    }

    [SetUp]
    public async Task SetUp()
    {
        await _factory.ResetDataAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await TestListingsSeed.SeedAsync(dbContext);
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task GetListingNearby_ExceedingPerIpLimit_Returns429Problem()
    {
        var url = $"/api/v1/listings/{PublishedListingId}/nearby-amenities?categories=education";

        var first = await _client.GetAsync(url);
        var second = await _client.GetAsync(url);
        var third = await _client.GetAsync(url);

        using var document = JsonDocument.Parse(await third.Content.ReadAsStringAsync());
        var code = document.RootElement.TryGetProperty("code", out var codeElement)
            ? codeElement.GetString()
            : null;

        Assert.Multiple(() =>
        {
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(third.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            Assert.That(code, Is.EqualTo(NearbyProblemFactory.RateLimited));
            Assert.That(third.Headers.Contains("Retry-After"), Is.True);
        });
    }
}
