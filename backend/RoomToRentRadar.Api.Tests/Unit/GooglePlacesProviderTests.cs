using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Infrastructure.Places;
using RoomToRentRadar.Ports.Models.Places;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class GooglePlacesProviderTests
{
    private static readonly PlacesSearchRequest Request = new(
        10.703,
        106.703,
        3000,
        ["preschool", "school", "library"],
        10);

    [Test]
    public async Task SearchNearbyAsync_SuccessfulResponse_SendsBatchedRequestAndMapsPlaces()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(
            """
            {"places":[
              {"id":"p1","displayName":{"text":"  Test school "},"types":["school","primary_school"],
               "location":{"latitude":10.71,"longitude":106.71},"formattedAddress":" 1 Test st ","rating":4.6},
              {"id":"p2","displayName":{"text":"Library"},"types":["library"],
               "location":{"latitude":10.72,"longitude":106.72},"rating":9}
            ]}
            """)));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var results = await provider.SearchNearbyAsync(Request, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(handler.RequestCount, Is.EqualTo(1));
            Assert.That(handler.LastRequestUri?.AbsolutePath, Is.EqualTo("/v1/places:searchNearby"));
            Assert.That(handler.LastApiKey, Is.EqualTo("test-key"));
            Assert.That(
                handler.LastFieldMask,
                Is.EqualTo("places.id,places.displayName,places.types,places.location,places.formattedAddress,places.rating"));
            Assert.That(handler.LastBody, Does.Contain("\"includedTypes\":[\"preschool\",\"school\",\"library\"]"));
            Assert.That(handler.LastBody, Does.Contain("\"maxResultCount\":10"));
            Assert.That(handler.LastBody, Does.Contain("\"rankPreference\":\"DISTANCE\""));
            Assert.That(handler.LastBody, Does.Contain("\"latitude\":10.703"));
            Assert.That(handler.LastBody, Does.Contain("\"longitude\":106.703"));
            Assert.That(handler.LastBody, Does.Contain("\"radius\":3000"));

            Assert.That(results, Has.Count.EqualTo(2));
            Assert.That(results[0].ProviderId, Is.EqualTo("p1"));
            Assert.That(results[0].Name, Is.EqualTo("Test school"));
            Assert.That(results[0].Types, Is.EqualTo(new[] { "school", "primary_school" }));
            Assert.That(results[0].Lat, Is.EqualTo(10.71));
            Assert.That(results[0].Address, Is.EqualTo("1 Test st"));
            Assert.That(results[0].Rating, Is.EqualTo(4.6));
            Assert.That(results[1].Rating, Is.Null, "ratings outside 0..5 are dropped");
        });
    }

    [Test]
    public async Task SearchNearbyAsync_SkipsPlacesWithoutIdNameOrValidCoordinates()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(
            """
            {"places":[
              {"displayName":{"text":"No id"},"location":{"latitude":10.7,"longitude":106.7}},
              {"id":"no-name","location":{"latitude":10.7,"longitude":106.7}},
              {"id":"no-location","displayName":{"text":"No location"}},
              {"id":"bad-coords","displayName":{"text":"Bad"},"location":{"latitude":200,"longitude":106.7}},
              {"id":"ok","displayName":{"text":"Ok"},"location":{"latitude":10.7,"longitude":106.7}}
            ]}
            """)));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var results = await provider.SearchNearbyAsync(Request, CancellationToken.None);

        Assert.That(results.Select(result => result.ProviderId), Is.EqualTo(new[] { "ok" }));
    }

    [Test]
    public async Task SearchNearbyAsync_MissingPlacesArray_ReturnsEmptyList()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(
            JsonResponse("{}")));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var results = await provider.SearchNearbyAsync(Request, CancellationToken.None);

        Assert.That(results, Is.Empty);
    }

    [Test]
    public void SearchNearbyAsync_MissingApiKey_ThrowsNotConfiguredWithoutCallingTheProvider()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse("{}")));
        var provider = CreateProvider(handler, apiKey: null);

        var exception = Assert.ThrowsAsync<PlacesProviderException>(
            async () => await provider.SearchNearbyAsync(Request, CancellationToken.None));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.Code, Is.EqualTo("places_provider_not_configured"));
            Assert.That(handler.RequestCount, Is.Zero);
        });
    }

    [Test]
    public async Task SearchNearbyAsync_RateLimited_ThrowsRateLimitedCode()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var exception = Assert.ThrowsAsync<PlacesProviderException>(
            async () => await provider.SearchNearbyAsync(Request, CancellationToken.None));

        Assert.That(exception!.Code, Is.EqualTo("places_provider_rate_limited"));
    }

    [TestCase(HttpStatusCode.InternalServerError)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    [TestCase(HttpStatusCode.Forbidden)]
    public async Task SearchNearbyAsync_NonSuccessStatus_ThrowsProviderError(HttpStatusCode statusCode)
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(statusCode)));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var exception = Assert.ThrowsAsync<PlacesProviderException>(
            async () => await provider.SearchNearbyAsync(Request, CancellationToken.None));

        Assert.That(exception!.Code, Is.EqualTo("places_provider_error"));
    }

    [Test]
    public async Task SearchNearbyAsync_InvalidJson_ThrowsInvalidPayload()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(
            JsonResponse("not json")));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var exception = Assert.ThrowsAsync<PlacesProviderException>(
            async () => await provider.SearchNearbyAsync(Request, CancellationToken.None));

        Assert.That(exception!.Code, Is.EqualTo("places_provider_invalid_payload"));
    }

    [Test]
    public async Task SearchNearbyAsync_NetworkFailure_ThrowsUnreachable()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new HttpRequestException("connection refused"));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var exception = Assert.ThrowsAsync<PlacesProviderException>(
            async () => await provider.SearchNearbyAsync(Request, CancellationToken.None));

        Assert.That(exception!.Code, Is.EqualTo("places_provider_unreachable"));
    }

    [Test]
    public async Task SearchNearbyAsync_ProviderTimeout_ThrowsTimeout()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new TaskCanceledException("timed out"));
        var provider = CreateProvider(handler, apiKey: "test-key");

        var exception = Assert.ThrowsAsync<PlacesProviderException>(
            async () => await provider.SearchNearbyAsync(Request, CancellationToken.None));

        Assert.That(exception!.Code, Is.EqualTo("places_provider_timeout"));
    }

    [Test]
    public void SearchNearbyAsync_CallerCancellation_PropagatesOperationCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });
        var provider = CreateProvider(handler, apiKey: "test-key");

        Assert.That(
            async () => await provider.SearchNearbyAsync(Request, cancellation.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }

    private static GooglePlacesProvider CreateProvider(HttpMessageHandler handler, string? apiKey)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://places.googleapis.com/")
        };
        return new GooglePlacesProvider(
            client,
            Options.Create(new PlacesOptions { GooglePlacesApiKey = apiKey }),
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
