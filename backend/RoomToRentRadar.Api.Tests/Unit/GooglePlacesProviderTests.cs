using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Infrastructure.Places;
using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class GooglePlacesProviderTests
{
    private const string FieldMask =
        "places.displayName,places.location,places.primaryType,places.types,places.formattedAddress,places.rating";

    private static readonly PlacesSearchRequest Request = new(
        10.75,
        106.7,
        1.5,
        [AmenityCategory.Education, AmenityCategory.Shopping]);

    [Test]
    public async Task SearchAsync_SuccessfulResponse_ParsesPlacesAndSendsContract()
    {
        const string json =
            """
            {
              "places": [
                {
                  "displayName": { "text": "Trường THPT Lê Quý Đôn", "languageCode": "vi" },
                  "location": { "latitude": 10.76, "longitude": 106.71 },
                  "primaryType": "secondary_school",
                  "types": ["secondary_school", "school"],
                  "formattedAddress": "123 Lê Lợi",
                  "rating": 4.5
                },
                {
                  "displayName": { "text": "Chợ Bến Thành" },
                  "location": { "latitude": 10.7725, "longitude": 106.698 }
                }
              ]
            }
            """;
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(json)));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var result = await provider.SearchAsync(Request, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.Places, Has.Count.EqualTo(2));

            var school = result.Places[0];
            Assert.That(school.Name, Is.EqualTo("Trường THPT Lê Quý Đôn"));
            Assert.That(school.PrimaryType, Is.EqualTo("secondary_school"));
            Assert.That(school.Types, Is.EqualTo(new[] { "secondary_school", "school" }));
            Assert.That(school.Latitude, Is.EqualTo(10.76));
            Assert.That(school.Longitude, Is.EqualTo(106.71));
            Assert.That(school.Address, Is.EqualTo("123 Lê Lợi"));
            Assert.That(school.Rating, Is.EqualTo(4.5));

            var market = result.Places[1];
            Assert.That(market.Name, Is.EqualTo("Chợ Bến Thành"));
            Assert.That(market.PrimaryType, Is.Null);
            Assert.That(market.Types, Is.Empty);
            Assert.That(market.Latitude, Is.EqualTo(10.7725));
            Assert.That(market.Longitude, Is.EqualTo(106.698));
            Assert.That(market.Address, Is.Null);
            Assert.That(market.Rating, Is.Null);

            Assert.That(handler.RequestCount, Is.EqualTo(1));
            Assert.That(handler.LastRequestUri?.AbsolutePath, Is.EqualTo("/v1/places:searchNearby"));
            Assert.That(handler.LastApiKey, Is.EqualTo("test-key"));
            Assert.That(handler.LastFieldMask, Is.EqualTo(FieldMask));
            Assert.That(handler.LastBody, Does.Contain("\"includedTypes\":[\"school\",\"primary_school\""));
            Assert.That(handler.LastBody, Does.Contain("\"supermarket\""));
            Assert.That(handler.LastBody, Does.Contain("\"maxResultCount\":20"));
            Assert.That(handler.LastBody, Does.Contain("\"rankPreference\":\"DISTANCE\""));
            Assert.That(handler.LastBody, Does.Contain("\"latitude\":10.75"));
            Assert.That(handler.LastBody, Does.Contain("\"longitude\":106.7"));
            Assert.That(handler.LastBody, Does.Contain("\"radius\":1500"));
            Assert.That(handler.LastBody, Does.Contain("\"languageCode\":\"vi\""));
            Assert.That(handler.LastBody, Does.Contain("\"regionCode\":\"VN\""));
        });
    }

    [Test]
    public async Task SearchAsync_MissingApiKey_ReturnsNullWithoutCallingTheProvider()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse("{}")));
        var provider = CreateProvider(handler, apiKey: " ");

        var result = await provider.SearchAsync(Request, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That(handler.RequestCount, Is.Zero);
        });
    }

    [Test]
    public async Task SearchAsync_QuotaExhausted_ReturnsNullWithoutCallingTheProvider()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse("{}")));
        var placesOptions = Options.Create(new GooglePlacesOptions { PlacesApiKey = "test-key" });
        var nearbyOptions = Options.Create(new NearbyOptions
        {
            RateLimitPerMinute = 1,
            DailyCallBudget = 1
        });
        var quotaGuard = new PlacesQuotaGuard(nearbyOptions);
        Assert.That(quotaGuard.TryAcquire(DateTime.UtcNow), Is.True);
        var provider = new GooglePlacesProvider(
            new HttpClient(handler) { BaseAddress = new Uri("https://places.googleapis.com/") },
            placesOptions,
            nearbyOptions,
            quotaGuard,
            NullLogger<GooglePlacesProvider>.Instance);

        var result = await provider.SearchAsync(Request, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That(handler.RequestCount, Is.Zero);
        });
    }

    [TestCase(HttpStatusCode.TooManyRequests)]
    [TestCase(HttpStatusCode.InternalServerError)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    public async Task SearchAsync_NonSuccessStatus_ReturnsNull(HttpStatusCode statusCode)
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(statusCode)));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var result = await provider.SearchAsync(Request, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That(handler.RequestCount, Is.EqualTo(1));
        });
    }

    [TestCase("{}")]
    [TestCase("""{"places":[]}""")]
    [TestCase("""{"places":"none"}""")]
    public async Task SearchAsync_NoPlaces_ReturnsEmptyResult(string responseBody)
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(responseBody)));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var result = await provider.SearchAsync(Request, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.Places, Is.Empty);
        });
    }

    [Test]
    public async Task SearchAsync_PlacesWithMissingNameOrLocation_AreSkipped()
    {
        const string json =
            """
            {
              "places": [
                { "location": { "latitude": 10.76, "longitude": 106.71 } },
                { "displayName": { "text": "No location" } },
                { "displayName": { "text": "Invalid coords" }, "location": { "latitude": 0, "longitude": 0 } },
                { "displayName": { "text": "Valid" }, "location": { "latitude": 10.77, "longitude": 106.69 } }
              ]
            }
            """;
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(json)));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var result = await provider.SearchAsync(Request, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.Places, Has.Count.EqualTo(1));
            Assert.That(result.Places[0].Name, Is.EqualTo("Valid"));
        });
    }

    [Test]
    public async Task SearchAsync_InvalidJson_ReturnsNull()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse("not json")));
        var provider = CreateProvider(handler, apiKey: "test-key");

        Assert.That(await provider.SearchAsync(Request, CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task SearchAsync_ProviderTimeout_ReturnsNull()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new TaskCanceledException("timed out"));
        var provider = CreateProvider(handler, apiKey: "test-key");

        Assert.That(await provider.SearchAsync(Request, CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task SearchAsync_CallerCancellation_PropagatesOperationCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });
        var provider = CreateProvider(handler, apiKey: "test-key");

        Assert.That(
            async () => await provider.SearchAsync(Request, cancellation.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public async Task SearchAsync_UnexpectedException_Propagates()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("unexpected"));
        var provider = CreateProvider(handler, apiKey: "test-key");

        Assert.That(
            async () => await provider.SearchAsync(Request, CancellationToken.None),
            Throws.TypeOf<InvalidOperationException>());
    }

    private static GooglePlacesProvider CreateProvider(HttpMessageHandler handler, string? apiKey)
    {
        var placesOptions = Options.Create(new GooglePlacesOptions { PlacesApiKey = apiKey });
        var nearbyOptions = Options.Create(new NearbyOptions());
        return new GooglePlacesProvider(
            new HttpClient(handler) { BaseAddress = new Uri("https://places.googleapis.com/") },
            placesOptions,
            nearbyOptions,
            new PlacesQuotaGuard(nearbyOptions),
            NullLogger<GooglePlacesProvider>.Instance);
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;

        public StubHttpMessageHandler(
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        {
            _respond = respond;
        }

        public int RequestCount { get; private set; }

        public Uri? LastRequestUri { get; private set; }

        public string? LastApiKey { get; private set; }

        public string? LastFieldMask { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            LastRequestUri = request.RequestUri;
            LastApiKey = ReadHeader(request, "X-Goog-Api-Key");
            LastFieldMask = ReadHeader(request, "X-Goog-FieldMask");
            LastBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return await _respond(request, cancellationToken);
        }

        private static string? ReadHeader(HttpRequestMessage request, string name)
            => request.Headers.TryGetValues(name, out var values)
                ? values.SingleOrDefault()
                : null;
    }
}
