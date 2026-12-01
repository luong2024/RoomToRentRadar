using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Infrastructure.Amenities;
using RoomToRentRadar.Ports.Models.Amenities;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class GooglePlacesNearbyProviderTests
{
    private static readonly AmenitySearchPlan[] Plans =
    [
        new(["school", "hospital"], 3d, 20),
        new(["cafe"], 1d, 20)
    ];

    [Test]
    public async Task SearchAsync_SuccessfulResponse_ParsesOnlyValidPlaces()
    {
        const string json =
            """
            {
              "places": [
                {
                  "id": "place-1",
                  "displayName": { "text": "Bach Khoa University" },
                  "location": { "latitude": 10.7721, "longitude": 106.6578 },
                  "types": ["university", "point_of_interest"],
                  "primaryType": "university",
                  "formattedAddress": "268 Ly Thuong Kiet",
                  "rating": 4.5
                },
                {
                  "id": "place-2",
                  "displayName": { "text": "Cafe Near" },
                  "location": { "latitude": 10.704, "longitude": 106.704 },
                  "types": ["point_of_interest"],
                  "primaryType": "cafe",
                  "formattedAddress": "1 Street"
                },
                { "displayName": { "text": "Missing id" } },
                { "id": "no-name", "location": { "latitude": 1, "longitude": 1 } }
              ]
            }
            """;

        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(json)));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var results = await provider.SearchAsync(10.703, 106.703, Plans, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(results, Is.Not.Null);
            Assert.That(results!, Has.Count.EqualTo(2));
            Assert.That(handler.RequestCount, Is.EqualTo(2));
            Assert.That(handler.LastRequestUri?.AbsolutePath, Is.EqualTo("/v1/places:searchNearby"));
            Assert.That(handler.LastApiKey, Is.EqualTo("test-key"));
            Assert.That(handler.LastFieldMask, Does.Contain("places.id"));
            Assert.That(handler.LastBody, Does.Contain("\"includedTypes\":[\"cafe\"]"));
            Assert.That(handler.LastBody, Does.Contain("\"radius\":1000"));
            Assert.That(handler.LastBody, Does.Contain("\"latitude\":10.703"));

            var places = results![0].Places;
            Assert.That(places, Has.Count.EqualTo(2));
            Assert.That(places[0].ProviderId, Is.EqualTo("place-1"));
            Assert.That(places[0].Name, Is.EqualTo("Bach Khoa University"));
            Assert.That(places[0].Lat, Is.EqualTo(10.7721));
            Assert.That(places[0].Lng, Is.EqualTo(106.6578));
            Assert.That(places[0].Types, Does.Contain("university"));
            Assert.That(places[0].Address, Is.EqualTo("268 Ly Thuong Kiet"));
            Assert.That(places[0].Rating, Is.EqualTo(4.5));
            Assert.That(places[1].Types, Does.Contain("cafe"));
            Assert.That(places[1].Rating, Is.Null);
        });
    }

    [Test]
    public async Task SearchAsync_MissingApiKey_ReturnsNullWithoutCallingTheProvider()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse("""{"places":[]}""")));
        var provider = CreateProvider(handler, apiKey: null);

        var results = await provider.SearchAsync(
            10.703,
            106.703,
            Plans,
            CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(results, Is.Null);
            Assert.That(handler.RequestCount, Is.Zero);
        });
    }

    [Test]
    public async Task SearchAsync_ProviderError_ReturnsNull()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var results = await provider.SearchAsync(
            10.703,
            106.703,
            Plans,
            CancellationToken.None);

        Assert.That(results, Is.Null);
    }

    [Test]
    public async Task SearchAsync_InvalidJson_ReturnsNull()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse("{not-json")));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var results = await provider.SearchAsync(
            10.703,
            106.703,
            Plans,
            CancellationToken.None);

        Assert.That(results, Is.Null);
    }

    [Test]
    public async Task SearchAsync_DailyBudgetExhausted_ReturnsNullWithoutCallingTheProvider()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse("""{"places":[]}""")));
        var provider = CreateProvider(
            handler,
            apiKey: "test-key",
            new NearbyAmenitiesOptions { ProviderCallsPerDay = 0 });

        var results = await provider.SearchAsync(
            10.703,
            106.703,
            Plans,
            CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(results, Is.Null);
            Assert.That(handler.RequestCount, Is.Zero);
        });
    }

    [Test]
    public void SearchAsync_CancellationRequested_Propagates()
    {
        var cancellation = new CancellationTokenSource();
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });
        var provider = CreateProvider(handler, apiKey: "test-key");

        Assert.That(
            async () => await provider.SearchAsync(
                10.703,
                106.703,
                Plans,
                cancellation.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }

    private static GooglePlacesNearbyProvider CreateProvider(
        HttpMessageHandler handler,
        string? apiKey,
        NearbyAmenitiesOptions? options = null)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://places.googleapis.com/")
        };
        var settings = options ?? new NearbyAmenitiesOptions();
        settings.GooglePlacesApiKey = apiKey;

        return new GooglePlacesNearbyProvider(
            client,
            Options.Create(settings),
            NullLogger<GooglePlacesNearbyProvider>.Instance);
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>
            _respond;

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
