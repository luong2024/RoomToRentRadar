using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Api.Features.Amenities;
using RoomToRentRadar.Api.Features.Listings;
using RoomToRentRadar.Api.Tests.Infrastructure;
using RoomToRentRadar.Ports.Models.Amenities;
using RoomToRentRadar.Ports.Models.Auth;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Amenities;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Serialization;
using RoomToRentRadar.SqliteDataAccess;
using RoomToRentRadar.UseCases.Amenities;
using RoomToRentRadar.UseCases.Listings;

namespace RoomToRentRadar.Api.Tests.Integration;

[TestFixture]
public sealed class NearbyAmenitiesEndpointTests
{
    private static readonly Guid PublishedListingId = TestListingsSeed.IdFor(3);
    private static readonly string PublishedCell = GeoCellKey.Encode(PublishedLat, PublishedLng);
    private const double PublishedLat = 10.703;
    private const double PublishedLng = 106.703;

    private readonly FakeNearbyAmenitiesProvider _provider = new();
    private ListingsApiFactory _factory = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new ListingsApiFactory(services =>
        {
            services.RemoveAll<INearbyAmenitiesProvider>();
            services.AddSingleton<INearbyAmenitiesProvider>(_provider);
            // The limiter partition is per-IP and shared across the fixture run.
            services.Configure<NearbyAmenitiesOptions>(options => options.RateLimitPerMinute = 1000);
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
    public async Task GetNearbyAmenities_PublishedListing_ReturnsGroupsSortedByDistance()
    {
        _provider.Handler = (_, _, plans) => Respond(plans, radius => radius switch
        {
            3 => [
                Place("edu-1", "Alpha School", PublishedLat + 0.0027, PublishedLng, ["school"], "1 Alpha Street", 4.5),
                Place("health-1", "Gamma Hospital", PublishedLat + 0.0063, PublishedLng, ["hospital"], "3 Gamma Street", 4.0),
                Place("unknown-1", "Storage Yard", PublishedLat + 0.0009, PublishedLng, ["storage"])
            ],
            2 => [Place("sec-1", "Delta Police", PublishedLat + 0.0081, PublishedLng, ["police"])],
            1 => [Place("food-1", "Beta Cafe", PublishedLat + 0.0045, PublishedLng, ["cafe"], "2 Beta Street", 4.8)],
            _ => []
        });

        var response = await _client.GetAsync(Url(PublishedListingId));
        var payload = await ReadPayloadAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(payload.ListingId, Is.EqualTo(PublishedListingId));
            Assert.That(payload.Stale, Is.False);
            Assert.That(payload.Unavailable, Is.False);
            Assert.That(payload.Attribution, Is.EqualTo("Powered by Google"));
            Assert.That(
                payload.Groups.Select(group => group.Category),
                Is.EqualTo(new[]
                {
                    AmenityCategory.Education,
                    AmenityCategory.FoodLeisure,
                    AmenityCategory.Healthcare,
                    AmenityCategory.SecurityAdministration,
                    AmenityCategory.Transport,
                    AmenityCategory.Shopping
                }));
            Assert.That(payload.Groups.SelectMany(group => group.Items), Has.Exactly(4).Items,
                "the unmapped place type must be ignored");
            Assert.That(payload.Groups[4].Items, Is.Empty);
            Assert.That(payload.Groups[5].Items, Is.Empty);
        });

        var school = payload.Groups[0].Items.Single();
        var schoolLat = PublishedLat + 0.0027;

        Assert.Multiple(() =>
        {
            Assert.That(school.Name, Is.EqualTo("Alpha School"));
            Assert.That(school.Lat, Is.EqualTo(schoolLat));
            Assert.That(school.Lng, Is.EqualTo(PublishedLng));
            Assert.That(school.Address, Is.EqualTo("1 Alpha Street"));
            Assert.That(school.Rating, Is.EqualTo(4.5));
            Assert.That(school.DistanceMeters, Is.EqualTo(ExpectedMeters(schoolLat, PublishedLng)));
            Assert.That(school.DistanceText, Is.EqualTo(ExpectedText(schoolLat, PublishedLng)));
            Assert.That(payload.Groups[1].Items.Single().Name, Is.EqualTo("Beta Cafe"));
            Assert.That(payload.Groups[2].Items.Single().Name, Is.EqualTo("Gamma Hospital"));
            Assert.That(payload.Groups[3].Items.Single().Name, Is.EqualTo("Delta Police"));
        });

        Assert.Multiple(() =>
        {
            Assert.That(_provider.CallCount, Is.EqualTo(1));
            Assert.That(_provider.Calls[0].Lat, Is.EqualTo(PublishedLat));
            Assert.That(_provider.Calls[0].Lng, Is.EqualTo(PublishedLng));
            Assert.That(
                _provider.Calls[0].Plans.Select(plan => plan.RadiusKm),
                Is.EqualTo(new[] { 3d, 2d, 1.5d, 1d }));
            Assert.That(
                _provider.Calls[0].Plans.Select(plan => plan.MaxResults),
                Is.All.EqualTo(AmenitySearchPlanner.ProviderMaxResultsPerRequest));
        });
    }

    [Test]
    public async Task GetNearbyAmenities_WireFormat_UsesCamelCaseAndSnakeCaseEnums()
    {
        var response = await _client.GetAsync(Url(PublishedListingId));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var groups = root.GetProperty("groups");

        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("listingId").GetString(), Is.EqualTo(PublishedListingId.ToString()));
            Assert.That(root.GetProperty("stale").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("unavailable").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("attribution").GetString(), Is.EqualTo("Powered by Google"));
            Assert.That(root.TryGetProperty("fetchedAtUtc", out _), Is.True);
            Assert.That(groups.GetArrayLength(), Is.EqualTo(6));
            Assert.That(groups[0].GetProperty("category").GetString(), Is.EqualTo("education"));
            Assert.That(groups[5].GetProperty("category").GetString(), Is.EqualTo("security_administration"));
            Assert.That(groups[0].GetProperty("items").GetArrayLength(), Is.Zero);
        });
    }

    [Test]
    public async Task GetNearbyAmenities_ProviderReturnsNothing_ReturnsSixEmptyGroups()
    {
        var payload = await ReadPayloadAsync(await _client.GetAsync(Url(PublishedListingId)));

        Assert.Multiple(() =>
        {
            Assert.That(payload.Groups, Has.Count.EqualTo(6));
            Assert.That(payload.Groups.Select(group => group.Category), Is.EqualTo(Enum.GetValues<AmenityCategory>()));
            Assert.That(payload.Groups.SelectMany(group => group.Items), Is.Empty);
            Assert.That(payload.Stale, Is.False);
            Assert.That(payload.Unavailable, Is.False);
            Assert.That(_provider.CallCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task GetNearbyAmenities_ProviderFailsWithoutCache_ReturnsUnavailablePayload()
    {
        _provider.Handler = (_, _, _) =>
            Task.FromResult<IReadOnlyList<AmenityPlanResult>?>(null);

        var response = await _client.GetAsync(Url(PublishedListingId));
        var payload = await ReadPayloadAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(payload.Unavailable, Is.True);
            Assert.That(payload.Stale, Is.False);
            Assert.That(payload.Groups.SelectMany(group => group.Items), Is.Empty);
            Assert.That(payload.Attribution, Is.EqualTo("Powered by Google"));
        });

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.That(await dbContext.NearbyAmenitiesCache.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task GetNearbyAmenities_RepeatedRequestWithinTtl_ServesFromCache()
    {
        _provider.Handler = (_, _, plans) => Respond(
            plans,
            radius => radius == 3
                ? [Place("edu-1", "Alpha School", PublishedLat + 0.0027, PublishedLng, ["school"])]
                : []);

        var first = await ReadPayloadAsync(await _client.GetAsync(Url(PublishedListingId)));
        var second = await ReadPayloadAsync(await _client.GetAsync(Url(PublishedListingId)));

        Assert.Multiple(() =>
        {
            Assert.That(_provider.CallCount, Is.EqualTo(1), "the second request must be served from the cache");
            Assert.That(second.FetchedAtUtc, Is.EqualTo(first.FetchedAtUtc));
            Assert.That(
                second.Groups.SelectMany(group => group.Items).Select(item => item.Name),
                Is.EqualTo(first.Groups.SelectMany(group => group.Items).Select(item => item.Name)));
        });
    }

    [Test]
    public async Task GetNearbyAmenities_FirstFetch_WritesOneCacheRowPerPlanWithTtlAndGrace()
    {
        _provider.Handler = (_, _, plans) => Respond(
            plans,
            radius => radius == 3
                ? [Place("edu-1", "Alpha School", PublishedLat + 0.0027, PublishedLng, ["school"])]
                : []);

        await ReadPayloadAsync(await _client.GetAsync(Url(PublishedListingId)));

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entries = await dbContext.NearbyAmenitiesCache.ToListAsync();

        Assert.Multiple(() =>
        {
            Assert.That(entries, Has.Count.EqualTo(4));
            Assert.That(
                entries.Select(entry => entry.Key),
                Is.All.StartsWith(PublishedCell + ":"));
            Assert.That(
                entries.Select(entry => entry.ExpiresAtUtc - entry.FetchedAtUtc),
                Is.All.EqualTo(TimeSpan.FromDays(30)));
            Assert.That(
                entries.Select(entry => entry.StaleUntilUtc - entry.ExpiresAtUtc),
                Is.All.EqualTo(TimeSpan.FromDays(7)));
        });

        var withPlaces = entries.Single(entry => entry.PayloadJson.Contains("edu-1", StringComparison.Ordinal));
        using var document = JsonDocument.Parse(withPlaces.PayloadJson);
        var cachedPlace = document.RootElement[0];

        Assert.Multiple(() =>
        {
            Assert.That(cachedPlace.GetProperty("providerId").GetString(), Is.EqualTo("edu-1"));
            Assert.That(cachedPlace.GetProperty("name").GetString(), Is.EqualTo("Alpha School"));
            Assert.That(cachedPlace.GetProperty("types")[0].GetString(), Is.EqualTo("school"));
        });
    }

    [Test]
    public async Task GetNearbyAmenities_ExpiredCacheWithinGraceAndProviderFails_ReturnsStalePayload()
    {
        var first = await ReadPayloadAsync(await _client.GetAsync(Url(PublishedListingId)));
        await ShiftCacheWindowAsync(expiresIn: TimeSpan.FromDays(-1), staleIn: TimeSpan.FromDays(6));

        _provider.Handler = (_, _, _) =>
            Task.FromResult<IReadOnlyList<AmenityPlanResult>?>(null);
        var stale = await ReadPayloadAsync(await _client.GetAsync(Url(PublishedListingId)));

        Assert.Multiple(() =>
        {
            Assert.That(stale.Stale, Is.True);
            Assert.That(stale.Unavailable, Is.False);
            Assert.That(stale.FetchedAtUtc, Is.EqualTo(first.FetchedAtUtc));
            Assert.That(_provider.CallCount, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task GetNearbyAmenities_ExpiredCacheBeyondGraceAndProviderFails_ReturnsUnavailablePayload()
    {
        await ReadPayloadAsync(await _client.GetAsync(Url(PublishedListingId)));
        await ShiftCacheWindowAsync(expiresIn: TimeSpan.FromDays(-10), staleIn: TimeSpan.FromDays(-3));

        _provider.Handler = (_, _, _) =>
            Task.FromResult<IReadOnlyList<AmenityPlanResult>?>(null);
        var payload = await ReadPayloadAsync(await _client.GetAsync(Url(PublishedListingId)));

        Assert.Multiple(() =>
        {
            Assert.That(payload.Unavailable, Is.True);
            Assert.That(payload.Stale, Is.False);
            Assert.That(payload.Groups.SelectMany(group => group.Items), Is.Empty);
        });
    }

    [Test]
    public async Task GetNearbyAmenities_ExpiredCacheAndProviderSucceeds_RefreshesCachedData()
    {
        _provider.Handler = (_, _, plans) => Respond(
            plans,
            radius => radius == 3
                ? [Place("edu-1", "Alpha School", PublishedLat + 0.0027, PublishedLng, ["school"])]
                : []);

        var first = await ReadPayloadAsync(await _client.GetAsync(Url(PublishedListingId)));
        await ShiftCacheWindowAsync(expiresIn: TimeSpan.FromDays(-1), staleIn: TimeSpan.FromDays(6));

        _provider.Handler = (_, _, plans) => Respond(
            plans,
            radius => radius == 3
                ? [Place("edu-2", "Beta School", PublishedLat + 0.0027, PublishedLng, ["school"])]
                : []);
        var refreshed = await ReadPayloadAsync(await _client.GetAsync(Url(PublishedListingId)));

        Assert.Multiple(() =>
        {
            Assert.That(_provider.CallCount, Is.EqualTo(2));
            Assert.That(refreshed.Stale, Is.False);
            Assert.That(refreshed.Unavailable, Is.False);
            Assert.That(refreshed.Groups[0].Items.Single().Name, Is.EqualTo("Beta School"));
            Assert.That(refreshed.FetchedAtUtc, Is.GreaterThan(first.FetchedAtUtc));
        });

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.That(await dbContext.NearbyAmenitiesCache.CountAsync(), Is.EqualTo(4),
            "refreshing must update the rows instead of inserting duplicates");
    }

    [Test]
    public async Task GetNearbyAmenities_ConcurrentRequests_FetchOncePerCell()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _provider.Handler = async (_, _, plans) =>
        {
            entered.TrySetResult();
            await release.Task;
            return FakeNearbyAmenitiesProvider.EmptyResults(plans);
        };

        var firstRequest = _client.GetAsync(Url(PublishedListingId));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var secondRequest = _client.GetAsync(Url(PublishedListingId));
        await Task.Delay(150);

        release.TrySetResult();
        using var first = await firstRequest;
        using var second = await secondRequest;

        Assert.Multiple(() =>
        {
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(_provider.CallCount, Is.EqualTo(1),
                "concurrent requests for the same cell must share one provider fill");
        });
    }

    [Test]
    public async Task GetNearbyAmenities_MoreResultsThanLimit_KeepsNearestTenPerGroup()
    {
        var places = Enumerable.Range(0, 12)
            .Select(index => Place(
                $"edu-{index:D2}",
                $"School {index:D2}",
                PublishedLat + 0.001 * (index + 1),
                PublishedLng,
                ["school"]))
            .ToArray();

        _provider.Handler = (_, _, plans) => Respond(
            plans,
            radius => radius == 3 ? places : []);

        var payload = await ReadPayloadAsync(await _client.GetAsync(Url(PublishedListingId)));
        var education = payload.Groups.Single(group => group.Category == AmenityCategory.Education);

        Assert.Multiple(() =>
        {
            Assert.That(education.Items, Has.Count.EqualTo(10));
            Assert.That(education.Items[0].Name, Is.EqualTo("School 00"));
            Assert.That(education.Items[9].Name, Is.EqualTo("School 09"));
            Assert.That(
                education.Items.Select(item => item.DistanceMeters),
                Is.Ordered.Ascending);
        });
    }

    [Test]
    public async Task GetNearbyAmenities_SamePlaceInTwoPlans_AppearsOnceWithCategoryPrecedence()
    {
        _provider.Handler = (_, _, plans) => Respond(plans, radius => radius switch
        {
            3 => [Place("dup-1", "Dup Place", PublishedLat + 0.0027, PublishedLng, ["school", "cafe"])],
            1 => [Place("dup-1", "Dup Place", PublishedLat + 0.0027, PublishedLng, ["cafe"])],
            _ => []
        });

        var payload = await ReadPayloadAsync(await _client.GetAsync(Url(PublishedListingId)));

        Assert.Multiple(() =>
        {
            Assert.That(payload.Groups.SelectMany(group => group.Items), Has.Exactly(1).Items);
            Assert.That(
                payload.Groups.Single(group => group.Category == AmenityCategory.Education).Items.Single().Name,
                Is.EqualTo("Dup Place"));
            Assert.That(
                payload.Groups.Single(group => group.Category == AmenityCategory.FoodLeisure).Items,
                Is.Empty);
        });
    }

    [TestCase(20)]
    [TestCase(21)]
    [TestCase(22)]
    [TestCase(23)]
    [TestCase(24)]
    public async Task GetNearbyAmenities_NonPublishedListing_ReturnsNotFound(int seedIndex)
    {
        var response = await _client.GetAsync(Url(TestListingsSeed.IdFor(seedIndex)));
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(code, Is.EqualTo(ListingProblemFactory.ListingNotFound));
        });
        Assert.That(_provider.CallCount, Is.Zero);
    }

    [Test]
    public async Task GetNearbyAmenities_UnknownListing_ReturnsNotFound()
    {
        var response = await _client.GetAsync(Url(Guid.NewGuid()));
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(code, Is.EqualTo(ListingProblemFactory.ListingNotFound));
        });
        Assert.That(_provider.CallCount, Is.Zero);
    }

    [Test]
    public async Task GetNearbyAmenities_ListingWithoutCoordinates_Returns422()
    {
        var listingId = TestListingsSeed.IdFor(4);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var listing = await dbContext.Listings.SingleAsync(candidate => candidate.Id == listingId);
            listing.Lat = 0d;
            listing.Lng = 0d;
            await dbContext.SaveChangesAsync();
        }

        var response = await _client.GetAsync(Url(listingId));
        var code = await ReadProblemCodeAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            Assert.That(code, Is.EqualTo(NearbyAmenitiesProblemFactory.ListingMissingCoordinates));
        });
        Assert.That(_provider.CallCount, Is.Zero);

        await using var verifyScope = _factory.Services.CreateAsyncScope();
        var verifyContext = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.That(await verifyContext.NearbyAmenitiesCache.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task GetNearbyAmenities_AuthenticatedCaller_GetsPayload()
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await TestUsersSeed.SeedAsync(dbContext);
        }

        var loginResponse = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(TestUsersSeed.Email, TestUsersSeed.Password),
            ApiJson.Options);
        Assert.That(loginResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options);

        using var request = new HttpRequestMessage(HttpMethod.Get, Url(PublishedListingId));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);
        var response = await _client.SendAsync(request);
        var payload = await ReadPayloadAsync(response);

        Assert.Multiple(() =>
        {
            Assert.That(payload.ListingId, Is.EqualTo(PublishedListingId));
            Assert.That(payload.Unavailable, Is.False);
            Assert.That(_provider.CallCount, Is.EqualTo(1));
        });
    }

    private static IReadOnlyList<AmenityPlanResult> ResultsFor(
        IReadOnlyList<AmenitySearchPlan> plans,
        Func<double, ProviderPlace[]> placesForRadius)
        => plans
            .Select(plan => new AmenityPlanResult(plan, placesForRadius(plan.RadiusKm)))
            .ToArray();

    private static Task<IReadOnlyList<AmenityPlanResult>?> Respond(
        IReadOnlyList<AmenitySearchPlan> plans,
        Func<double, ProviderPlace[]> placesForRadius)
        => Task.FromResult<IReadOnlyList<AmenityPlanResult>?>(
            ResultsFor(plans, placesForRadius));

    private static ProviderPlace Place(
        string id,
        string name,
        double lat,
        double lng,
        string[] types,
        string? address = null,
        double? rating = null)
        => new(id, name, lat, lng, types, address, rating);

    private static int ExpectedMeters(double lat, double lng)
        => (int)Math.Round(
            GeoDistance.HaversineKm(PublishedLat, PublishedLng, lat, lng) * 1000d,
            MidpointRounding.AwayFromZero);

    private static string ExpectedText(double lat, double lng)
        => AmenityDistanceFormatter.Format(
            GeoDistance.HaversineKm(PublishedLat, PublishedLng, lat, lng));

    private async Task ShiftCacheWindowAsync(TimeSpan expiresIn, TimeSpan staleIn)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entries = await dbContext.NearbyAmenitiesCache.ToListAsync();
        var now = DateTime.UtcNow;

        foreach (var entry in entries)
        {
            entry.ExpiresAtUtc = now + expiresIn;
            entry.StaleUntilUtc = now + staleIn;
        }

        await dbContext.SaveChangesAsync();
    }

    private static string Url(Guid listingId)
        => $"/api/v1/listings/{listingId}/nearby-amenities";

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
public sealed class NearbyAmenitiesRateLimitTests
{
    private static readonly Guid PublishedListingId = TestListingsSeed.IdFor(3);

    private readonly FakeNearbyAmenitiesProvider _provider = new();
    private ListingsApiFactory _factory = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new ListingsApiFactory(services =>
        {
            services.RemoveAll<INearbyAmenitiesProvider>();
            services.AddSingleton<INearbyAmenitiesProvider>(_provider);
            services.Configure<NearbyAmenitiesOptions>(options => options.RateLimitPerMinute = 2);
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
    public async Task GetNearbyAmenities_ExceedingPerIpLimit_Returns429Problem()
    {
        var url = $"/api/v1/listings/{PublishedListingId}/nearby-amenities";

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
            Assert.That(code, Is.EqualTo(NearbyAmenitiesProblemFactory.RateLimited));
            Assert.That(third.Headers.Contains("Retry-After"), Is.True);
        });
    }
}
