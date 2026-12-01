using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Api.Features.Amenities;
using RoomToRentRadar.Api.Tests.Infrastructure;
using RoomToRentRadar.Ports.Models.Amenities;
using RoomToRentRadar.Ports.Models.Places;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Amenities;
using RoomToRentRadar.Shared.Serialization;
using RoomToRentRadar.SqliteDataAccess;
using RoomToRentRadar.UseCases.Listings;

namespace RoomToRentRadar.Api.Tests.Integration;

[TestFixture]
public sealed class AmenitiesEndpointTests
{
    private static readonly Guid PublishedListingId = TestListingsSeed.IdFor(3);
    private const double ListingLat = 10.703;
    private const double ListingLng = 106.703;
    private const double KmPerDegreeLatitude = 111.32;
    private const int MaxResultsPerGroup = 3;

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
            services.Configure<PlacesOptions>(options =>
            {
                options.RateLimitPerMinute = 1000;
                options.MaxResultsPerGroup = MaxResultsPerGroup;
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
        _provider.Reset();
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task GetForListing_ReturnsSixGroupsInFixedOrderWithConfiguredRadii()
    {
        _provider.Handler = SampleResults;

        var payload = await ReadPayloadAsync(
            await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));

        Assert.Multiple(() =>
        {
            Assert.That(
                payload.Groups.Select(group => group.Category),
                Is.EqualTo(AmenityCategoryMapping.CategoryOrder));
            Assert.That(
                payload.Groups.Select(group => group.RadiusKm),
                Is.EqualTo(new[] { 3d, 1d, 1.5d, 3d, 2d, 1d }));
            Assert.That(payload.Groups.Select(group => group.Items.Count), Is.All.EqualTo(1));
            Assert.That(payload.Groups.Single(g => g.Category == AmenityCategory.Education)
                .Items.Single().Name, Is.EqualTo("Test school"));
            Assert.That(payload.Attribution, Is.EqualTo("Powered by TestPlaces"));
            Assert.That(payload.Stale, Is.False);
            Assert.That(payload.Unavailable, Is.False);
            Assert.That(payload.FetchedAt, Is.Not.Null);
            Assert.That(_provider.CallCount, Is.EqualTo(6), "each group is one batched request");
        });

        var requestedCategories = _provider.Calls
            .Select(call => AmenityCategoryMapping.ProviderTypesByCategory
                .Single(pair => pair.Value.SequenceEqual(call.IncludedTypes))
                .Key)
            .ToList();
        Assert.That(
            requestedCategories,
            Is.EquivalentTo(AmenityCategoryMapping.CategoryOrder),
            "every group's full type set is batched into exactly one request");
    }

    [Test]
    public async Task GetForListing_GroupsAreSortedByDistanceAndCapped()
    {
        _provider.Handler = request => request.IncludedTypes.Contains("school")
            ? new[]
            {
                PlaceAt("edu-1", "Far school", 2.5, "primary_school"),
                PlaceAt("edu-2", "Near school", 0.5, "school"),
                PlaceAt("edu-3", "Mid school", 1.5, "school"),
                PlaceAt("edu-4", "Closest school", 0.25, "school"),
                PlaceAt("edu-5", "Near-far school", 2.0, "school")
            }
            : [];

        var payload = await ReadPayloadAsync(
            await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));
        var education = payload.Groups.Single(g => g.Category == AmenityCategory.Education);

        Assert.Multiple(() =>
        {
            Assert.That(education.Items, Has.Count.EqualTo(MaxResultsPerGroup));
            Assert.That(
                education.Items.Select(item => item.Id),
                Is.EqualTo(new[] { "edu-4", "edu-2", "edu-3" }));
            Assert.That(
                education.Items.Select(item => item.DistanceKm),
                Is.Ordered.Ascending);
            Assert.That(education.Items[0].DistanceKm, Is.EqualTo(0.25).Within(0.01));
            Assert.That(education.Items[1].DistanceKm, Is.EqualTo(0.5).Within(0.01));
            Assert.That(education.Items[2].DistanceKm, Is.EqualTo(1.5).Within(0.01));
        });
    }

    [Test]
    public async Task GetForListing_EmptyProviderResults_ReturnEmptyListsNotErrors()
    {
        _provider.Handler = _ => [];

        var payload = await ReadPayloadAsync(
            await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));

        Assert.Multiple(() =>
        {
            Assert.That(payload.Groups, Has.Count.EqualTo(6));
            Assert.That(payload.Groups.Select(group => group.Items), Is.All.Empty);
            Assert.That(payload.Unavailable, Is.False);
            Assert.That(payload.Stale, Is.False);
            Assert.That(payload.FetchedAt, Is.Not.Null);
        });
    }

    [Test]
    public async Task GetForListing_UnmappedProviderTypes_AreIgnored()
    {
        _provider.Handler = _ => [PlaceAt("x-1", "Casino", 0.1, "casino")];

        var payload = await ReadPayloadAsync(
            await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));

        Assert.That(payload.Groups.Select(group => group.Items), Is.All.Empty);
    }

    [Test]
    public async Task GetForListing_DistanceIsRecomputedServerSideWithHaversine()
    {
        var place = PlaceAt("edu-1", "Library", 1.2, "library");
        _provider.Handler = _ => [place];
        var expectedKm = Math.Round(
            GeoDistance.HaversineKm(ListingLat, ListingLng, place.Lat, place.Lng),
            3,
            MidpointRounding.AwayFromZero);

        var payload = await ReadPayloadAsync(
            await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));
        var item = payload.Groups.Single(g => g.Category == AmenityCategory.Education).Items.Single();

        Assert.Multiple(() =>
        {
            Assert.That(item.Id, Is.EqualTo("edu-1"));
            Assert.That(item.Category, Is.EqualTo(AmenityCategory.Education));
            Assert.That(item.DistanceKm, Is.EqualTo(expectedKm));
            Assert.That(item.Address, Is.EqualTo("Library address"));
            Assert.That(item.Rating, Is.EqualTo(4.4));
        });
    }

    [Test]
    public async Task GetForListing_PlacesBeyondGroupRadius_AreExcluded()
    {
        _provider.Handler = request =>
        {
            if (request.IncludedTypes.Contains("market"))
            {
                // 1.2 km away, outside the 1 km shopping cap.
                return [PlaceAt("shop-1", "Too far market", 1.2, "market")];
            }

            if (request.IncludedTypes.Contains("school"))
            {
                // 2.5 km away, inside the 3 km education cap.
                return [PlaceAt("edu-1", "Far school", 2.5, "school")];
            }

            return [];
        };

        var payload = await ReadPayloadAsync(
            await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));

        Assert.Multiple(() =>
        {
            Assert.That(
                payload.Groups.Single(g => g.Category == AmenityCategory.Shopping).Items,
                Is.Empty);
            Assert.That(
                payload.Groups.Single(g => g.Category == AmenityCategory.Education).Items,
                Has.Count.EqualTo(1));
            Assert.That(
                _provider.Calls.Single(call => call.IncludedTypes.Contains("market")).RadiusMeters,
                Is.EqualTo(1000));
            Assert.That(
                _provider.Calls.Single(call => call.IncludedTypes.Contains("school")).RadiusMeters,
                Is.EqualTo(3000));
        });
    }

    [Test]
    public async Task GetForListing_RepeatedRequest_IsServedFromCache()
    {
        _provider.Handler = SampleResults;

        var first = await ReadPayloadAsync(
            await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));
        var second = await ReadPayloadAsync(
            await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));

        var cachedRows = await CountCacheRowsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_provider.CallCount, Is.EqualTo(6), "the second request must use the cache");
            Assert.That(second.FetchedAt, Is.EqualTo(first.FetchedAt));
            Assert.That(second.Attribution, Is.EqualTo(first.Attribution));
            Assert.That(second.Groups.Select(g => g.Items.Count), Is.EqualTo(first.Groups.Select(g => g.Items.Count)));
            Assert.That(cachedRows, Is.EqualTo(6));
        });
    }

    [Test]
    public async Task GetForListing_ExpiredCache_RefetchesAndRefreshesFetchedAt()
    {
        _provider.Handler = SampleResults;
        var first = await ReadPayloadAsync(
            await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));

        await ExpireCacheRowsAsync(DateTime.UtcNow.AddMinutes(-1));

        var second = await ReadPayloadAsync(
            await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));

        Assert.Multiple(() =>
        {
            Assert.That(_provider.CallCount, Is.EqualTo(12), "expired groups are refreshed lazily");
            Assert.That(second.FetchedAt!.Value, Is.GreaterThan(first.FetchedAt!.Value));
            Assert.That(second.Stale, Is.False);
            Assert.That(second.Unavailable, Is.False);
        });
    }

    [Test]
    public async Task GetForListing_ProviderFailsWithinGrace_ServesStaleCacheAndFlagsIt()
    {
        _provider.Handler = SampleResults;
        var first = await ReadPayloadAsync(
            await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));

        await ExpireCacheRowsAsync(DateTime.UtcNow.AddMinutes(-1));
        _provider.Handler = null;
        _provider.Failure = new PlacesProviderException(
            "places_provider_unavailable",
            "The places provider is unavailable.");

        var stale = await ReadPayloadAsync(
            await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));

        Assert.Multiple(() =>
        {
            Assert.That(stale.Stale, Is.True);
            Assert.That(stale.Unavailable, Is.False);
            Assert.That(stale.FetchedAt, Is.EqualTo(first.FetchedAt));
            Assert.That(
                stale.Groups.Select(g => g.Items.Count),
                Is.EqualTo(first.Groups.Select(g => g.Items.Count)));
            Assert.That(_provider.CallCount, Is.EqualTo(12), "the provider is retried once per group");
        });
    }

    [Test]
    public async Task GetForListing_ProviderFailsWithoutCache_ReturnsEmptyUnavailable200()
    {
        _provider.Failure = new PlacesProviderException(
            "places_provider_timeout",
            "The places provider timed out.");

        var response = await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId));
        var payload = await ReadPayloadAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(payload.Unavailable, Is.True);
            Assert.That(payload.Stale, Is.False);
            Assert.That(payload.FetchedAt, Is.Null);
            Assert.That(payload.Groups, Has.Count.EqualTo(6));
            Assert.That(payload.Groups.Select(group => group.Items), Is.All.Empty);
        });
    }

    [Test]
    public async Task GetForListing_ConcurrentIdenticalRequests_CoalesceProviderCalls()
    {
        _provider.Handler = SampleResults;
        _provider.Delay = TimeSpan.FromMilliseconds(120);
        var url = ListingAmenitiesUrl(PublishedListingId);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => _client.GetAsync(url)));

        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(
                    responses.Select(response => response.StatusCode),
                    Is.All.EqualTo(HttpStatusCode.OK));
                Assert.That(
                    _provider.CallCount,
                    Is.EqualTo(6),
                    "single-flight must collapse concurrent identical group fetches");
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

    [TestCase(20)]
    [TestCase(21)]
    [TestCase(22)]
    [TestCase(23)]
    [TestCase(24)]
    public async Task GetForListing_NonPublishedListing_ReturnsNotFound(int seedIndex)
    {
        var response = await _client.GetAsync(ListingAmenitiesUrl(TestListingsSeed.IdFor(seedIndex)));
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(code, Is.EqualTo(AmenitiesErrorCodes.ListingNotFound));
        });
        Assert.That(_provider.CallCount, Is.Zero);
    }

    [Test]
    public async Task GetForListing_UnknownListing_ReturnsNotFound()
    {
        var response = await _client.GetAsync(ListingAmenitiesUrl(Guid.NewGuid()));
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(code, Is.EqualTo(AmenitiesErrorCodes.ListingNotFound));
        });
    }

    [Test]
    public async Task GetForListing_ListingWithoutCoordinates_Returns422()
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var listing = await dbContext.Listings.SingleAsync(x => x.Id == PublishedListingId);
            listing.Lat = 0d;
            listing.Lng = 0d;
            await dbContext.SaveChangesAsync();
        }

        var response = await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId));
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(code, Is.EqualTo(AmenitiesErrorCodes.ListingMissingCoordinates));
        });
        Assert.That(_provider.CallCount, Is.Zero);
    }

    [Test]
    public async Task GetForArea_FilteredCategories_ReturnsOnlyThoseGroupsInFixedOrder()
    {
        _provider.Handler = SampleResults;

        var payload = await ReadPayloadAsync(
            await _client.GetAsync(AreaUrl($"lat={ListingLat}&lng={ListingLng}&categories=transport,education")));

        Assert.Multiple(() =>
        {
            Assert.That(
                payload.Groups.Select(group => group.Category),
                Is.EqualTo(new[] { AmenityCategory.Education, AmenityCategory.Transport }));
            Assert.That(_provider.CallCount, Is.EqualTo(2));
            Assert.That(
                _provider.Calls.SelectMany(call => call.IncludedTypes),
                Is.EquivalentTo(
                    AmenityCategoryMapping.ProviderTypesByCategory[AmenityCategory.Education]
                        .Concat(AmenityCategoryMapping.ProviderTypesByCategory[AmenityCategory.Transport])));
        });
    }

    [Test]
    public async Task GetForArea_WithoutCategories_FetchesAllSixGroups()
    {
        _provider.Handler = SampleResults;

        var payload = await ReadPayloadAsync(
            await _client.GetAsync(AreaUrl($"lat={ListingLat}&lng={ListingLng}")));

        Assert.Multiple(() =>
        {
            Assert.That(payload.Groups, Has.Count.EqualTo(6));
            Assert.That(_provider.CallCount, Is.EqualTo(6));
        });
    }

    [TestCase("lng=106.703")]
    [TestCase("lat=abc&lng=106.703")]
    [TestCase("lat=91&lng=106.703")]
    [TestCase("lat=10.703&lng=-181")]
    [TestCase("lat=0&lng=0")]
    public async Task GetForArea_InvalidLocation_ReturnsInvalidLocation(string query)
    {
        var response = await _client.GetAsync(AreaUrl(query));
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(code, Is.EqualTo(AmenitiesErrorCodes.InvalidLocation));
        });
        Assert.That(_provider.CallCount, Is.Zero);
    }

    [Test]
    public async Task GetForArea_UnknownCategory_ReturnsInvalidCategory()
    {
        var response = await _client.GetAsync(
            AreaUrl($"lat={ListingLat}&lng={ListingLng}&categories=casino"));
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(code, Is.EqualTo(AmenitiesErrorCodes.InvalidCategory));
        });
        Assert.That(_provider.CallCount, Is.Zero);
    }

    [Test]
    public async Task GetForArea_SharesTheCacheWithListingRequests()
    {
        _provider.Handler = SampleResults;

        await ReadPayloadAsync(await _client.GetAsync(ListingAmenitiesUrl(PublishedListingId)));
        var area = await ReadPayloadAsync(
            await _client.GetAsync(AreaUrl($"lat={ListingLat}&lng={ListingLng}")));

        Assert.Multiple(() =>
        {
            Assert.That(_provider.CallCount, Is.EqualTo(6), "the area request reuses the listing cache");
            Assert.That(area.Groups.Select(g => g.Items.Count), Is.All.EqualTo(1));
        });
    }

    private IReadOnlyList<PlaceResult> SampleResults(PlacesSearchRequest request)
    {
        if (request.IncludedTypes.Contains("school"))
        {
            return [PlaceAt("edu-1", "Test school", 0.5, "primary_school")];
        }

        if (request.IncludedTypes.Contains("market"))
        {
            return [PlaceAt("shop-1", "Test market", 0.3, "market")];
        }

        if (request.IncludedTypes.Contains("bus_station"))
        {
            return [PlaceAt("transport-1", "Test bus station", 0.2, "bus_station")];
        }

        if (request.IncludedTypes.Contains("hospital"))
        {
            return [PlaceAt("health-1", "Test clinic", 0.6, "doctor")];
        }

        if (request.IncludedTypes.Contains("police"))
        {
            return [PlaceAt("admin-1", "Test ward office", 0.4, "local_government_office")];
        }

        if (request.IncludedTypes.Contains("cafe"))
        {
            return [PlaceAt("food-1", "Test cafe", 0.1, "cafe")];
        }

        return [];
    }

    private static PlaceResult PlaceAt(string id, string name, double offsetKm, params string[] types)
        => new(
            id,
            name,
            types,
            ListingLat + offsetKm / KmPerDegreeLatitude,
            ListingLng,
            $"{name} address",
            4.4);

    private async Task<int> CountCacheRowsAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await dbContext.PlacesCacheEntries.CountAsync();
    }

    private async Task ExpireCacheRowsAsync(DateTime expiresAt)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entries = await dbContext.PlacesCacheEntries.ToListAsync();
        foreach (var entry in entries)
        {
            entry.ExpiresAt = expiresAt;
        }

        await dbContext.SaveChangesAsync();
    }

    private static string ListingAmenitiesUrl(Guid listingId)
        => $"/api/v1/listings/{listingId}/amenities";

    private static string AreaUrl(string query) => $"/api/v1/amenities/nearby?{query}";

    private static async Task<NearbyAmenitiesResponse> ReadPayloadAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var payload = await response.Content.ReadFromJsonAsync<NearbyAmenitiesResponse>(ApiJson.Options);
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
public sealed class AmenitiesRateLimitTests
{
    private static readonly Guid PublishedListingId = TestListingsSeed.IdFor(3);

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
            services.Configure<PlacesOptions>(options => options.RateLimitPerMinute = 2);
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
        _provider.Reset();
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task GetAmenities_ExceedingPerIpLimit_Returns429Problem()
    {
        _provider.Handler = _ => [];
        var url = $"/api/v1/listings/{PublishedListingId}/amenities";

        var first = await _client.GetAsync(url);
        var second = await _client.GetAsync(url);
        var third = await _client.GetAsync(url);

        using var document = JsonDocument.Parse(await third.Content.ReadAsStringAsync());

        Assert.Multiple(() =>
        {
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(third.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            Assert.That(document.RootElement.GetProperty("code").GetString(),
                Is.EqualTo(AmenitiesProblemFactory.RateLimitedCode));
            Assert.That(third.Headers.Contains("Retry-After"), Is.True);
        });
    }
}

[TestFixture]
public sealed class AmenitiesBudgetTests
{
    private static readonly Guid PublishedListingId = TestListingsSeed.IdFor(3);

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
            services.Configure<PlacesOptions>(options =>
            {
                options.RateLimitPerMinute = 1000;
                options.BudgetMaxProviderCallsPerDay = 2;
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
        _provider.Reset();
        _provider.Handler = _ => [];
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task ExhaustedDailyBudget_ServesUnavailableWithoutCallingTheProvider()
    {
        var first = await ReadPayloadAsync(await _client.GetAsync(
            $"/api/v1/amenities/nearby?lat=10.703&lng=106.703&categories=education,transport"));
        var second = await ReadPayloadAsync(await _client.GetAsync(
            $"/api/v1/amenities/nearby?lat=10.703&lng=106.703&categories=shopping"));

        Assert.Multiple(() =>
        {
            Assert.That(first.Unavailable, Is.False);
            Assert.That(second.Unavailable, Is.True);
            Assert.That(second.Groups, Has.Count.EqualTo(1));
            Assert.That(second.Groups[0].Items, Is.Empty);
            Assert.That(_provider.CallCount, Is.EqualTo(2), "the budget guard blocks further provider calls");
        });
    }

    private static async Task<NearbyAmenitiesResponse> ReadPayloadAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var payload = await response.Content.ReadFromJsonAsync<NearbyAmenitiesResponse>(ApiJson.Options);
        Assert.That(payload, Is.Not.Null);
        return payload!;
    }
}
