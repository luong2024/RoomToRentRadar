using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Infrastructure.Places;
using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.UseCases.Nearby;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class OsmPlacesProviderTests
{
    private static readonly Uri OverpassUri =
        new("https://overpass.example.test/api/interpreter");

    private static readonly PlacesSearchRequest Request = new(
        10.75,
        106.7,
        1.5,
        [AmenityCategory.Education, AmenityCategory.Shopping]);

    [Test]
    public async Task SearchAsync_SuccessfulResponse_ParsesNodesAndWays()
    {
        const string json =
            """
            {
              "version": 0.6,
              "elements": [
                {
                  "type": "node",
                  "id": 1,
                  "lat": 10.76,
                  "lon": 106.71,
                  "tags": {
                    "name": "Truong THPT Le Quy Don",
                    "name:vi": "Trường THPT Lê Quý Đôn",
                    "amenity": "school",
                    "addr:housenumber": "12",
                    "addr:street": "Lê Lợi"
                  }
                },
                {
                  "type": "way",
                  "id": 2,
                  "center": { "lat": 10.7725, "lon": 106.698 },
                  "tags": {
                    "name": "Chợ Bến Thành",
                    "shop": "supermarket",
                    "addr:full": "Lê Lợi, Quận 1"
                  }
                },
                {
                  "type": "node",
                  "id": 3,
                  "lat": 10.77,
                  "lon": 106.69,
                  "tags": { "shop": "supermarket" }
                },
                {
                  "type": "node",
                  "id": 4,
                  "lat": 0,
                  "lon": 0,
                  "tags": { "name": "Nowhere", "amenity": "school" }
                },
                {
                  "type": "node",
                  "id": 5,
                  "lat": 10.78,
                  "lon": 106.68,
                  "tags": { "name": "Nightclub", "amenity": "nightclub" }
                },
                {
                  "type": "way",
                  "id": 6,
                  "tags": { "name": "No center", "amenity": "school" }
                }
              ]
            }
            """;
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(json)));
        var provider = CreateProvider(handler);

        var result = await provider.SearchAsync(Request, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.Places, Has.Count.EqualTo(2));

            var school = result.Places[0];
            Assert.That(school.Name, Is.EqualTo("Trường THPT Lê Quý Đôn"));
            Assert.That(school.PrimaryType, Is.EqualTo("school"));
            Assert.That(school.Types, Is.EqualTo(new[] { "school" }));
            Assert.That(school.Latitude, Is.EqualTo(10.76));
            Assert.That(school.Longitude, Is.EqualTo(106.71));
            Assert.That(school.Address, Is.EqualTo("12 Lê Lợi"));
            Assert.That(school.Rating, Is.Null);

            var market = result.Places[1];
            Assert.That(market.Name, Is.EqualTo("Chợ Bến Thành"));
            Assert.That(market.PrimaryType, Is.EqualTo("supermarket"));
            Assert.That(market.Types, Is.EqualTo(new[] { "supermarket" }));
            Assert.That(market.Latitude, Is.EqualTo(10.7725));
            Assert.That(market.Longitude, Is.EqualTo(106.698));
            Assert.That(market.Address, Is.EqualTo("Lê Lợi, Quận 1"));
            Assert.That(market.Rating, Is.Null);

            Assert.That(handler.RequestCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SearchAsync_Request_SendsOverpassFormPost()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(
            JsonResponse("""{"elements":[]}""")));
        var provider = CreateProvider(handler);

        await provider.SearchAsync(Request, CancellationToken.None);

        // FormUrlEncodedContent writes form bodies with '+' for spaces, which UrlDecode keeps.
        var query = WebUtility.UrlDecode((handler.LastBody ?? string.Empty).Replace('+', ' '));
        Assert.Multiple(() =>
        {
            Assert.That(handler.LastMethod, Is.EqualTo(HttpMethod.Post));
            Assert.That(handler.LastRequestUri?.AbsoluteUri, Is.EqualTo(OverpassUri.AbsoluteUri));
            Assert.That(handler.LastContentType, Is.EqualTo("application/x-www-form-urlencoded"));
            Assert.That(query, Does.StartWith("data=[out:json][timeout:25];("));
            Assert.That(query, Does.Contain("around:1500,10.75,106.7"));
            Assert.That(query, Does.Contain("[\"amenity\"=\"school\"]"));
            Assert.That(query, Does.Contain("[\"amenity\"=\"library\"]"));
            Assert.That(query, Does.Contain("[\"shop\"=\"supermarket\"]"));
            Assert.That(query, Does.Contain("[\"shop\"=\"mall\"]"));
            Assert.That(query, Does.Not.Contain("[\"amenity\"=\"hospital\"]"));
            Assert.That(query, Does.EndWith(");out center tags qt 300;"));
        });
    }

    [Test]
    public async Task SearchAsync_Request_EmitsEachTagFilterOnce()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(
            JsonResponse("""{"elements":[]}""")));
        var provider = CreateProvider(handler);
        var request = new PlacesSearchRequest(
            10.75,
            106.7,
            3d,
            [AmenityCategory.FoodLeisure, AmenityCategory.FoodLeisure]);

        await provider.SearchAsync(request, CancellationToken.None);

        var query = WebUtility.UrlDecode((handler.LastBody ?? string.Empty).Replace('+', ' '));
        Assert.Multiple(() =>
        {
            Assert.That(
                query.Split("[\"amenity\"=\"restaurant\"]").Length - 1,
                Is.EqualTo(1),
                "repeated categories must not duplicate clauses");
            Assert.That(query, Does.Not.Contain("[\"amenity\"=\"school\"]"));
        });
    }

    [TestCase(HttpStatusCode.BadRequest)]
    [TestCase(HttpStatusCode.TooManyRequests)]
    [TestCase(HttpStatusCode.InternalServerError)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    public async Task SearchAsync_NonSuccessStatus_ReturnsNull(HttpStatusCode statusCode)
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(statusCode)));
        var provider = CreateProvider(handler);

        var result = await provider.SearchAsync(Request, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That(handler.RequestCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SearchAsync_EmptyElementsArray_ReturnsEmptyResult()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(
            JsonResponse("""{"elements":[]}""")));
        var provider = CreateProvider(handler);

        var result = await provider.SearchAsync(Request, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.Places, Is.Empty);
        });
    }

    [TestCase("{}")]
    [TestCase("""{"elements":"none"}""")]
    [TestCase("""{"remark":"runtime error: Query timed out"}""")]
    public async Task SearchAsync_MalformedOrFailedResponse_ReturnsNull(string responseBody)
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse(responseBody)));
        var provider = CreateProvider(handler);

        Assert.That(await provider.SearchAsync(Request, CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task SearchAsync_InvalidJson_ReturnsNull()
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(JsonResponse("not json")));
        var provider = CreateProvider(handler);

        Assert.That(await provider.SearchAsync(Request, CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task SearchAsync_ProviderTimeout_ReturnsNull()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new TaskCanceledException("timed out"));
        var provider = CreateProvider(handler);

        Assert.That(await provider.SearchAsync(Request, CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task SearchAsync_TransportFailure_ReturnsNull()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new HttpRequestException("connection refused"));
        var provider = CreateProvider(handler);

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
        var provider = CreateProvider(handler);

        Assert.That(
            async () => await provider.SearchAsync(Request, cancellation.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public void TagMappings_EverySynthesisedGoogleType_MapsToItsCategory()
    {
        foreach (var mapping in OsmPlacesProvider.TagMappings)
        {
            var place = new PlacesPlace(
                "Test place",
                mapping.GoogleType,
                [mapping.GoogleType],
                10.7,
                106.7,
                null,
                null);

            Assert.That(
                PlacesTypeMapper.TryMap(place, out var category),
                Is.True,
                $"Google type '{mapping.GoogleType}' (OSM {mapping.Key}={mapping.Value}) is not mapped");
            Assert.That(
                category,
                Is.EqualTo(mapping.Category),
                $"Google type '{mapping.GoogleType}' maps to the wrong category");
        }
    }

    private static OsmPlacesProvider CreateProvider(HttpMessageHandler handler)
        => new(
            new HttpClient(handler) { BaseAddress = OverpassUri },
            Options.Create(new NearbyOptions()),
            NullLogger<OsmPlacesProvider>.Instance);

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

        public HttpMethod? LastMethod { get; private set; }

        public string? LastContentType { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            LastRequestUri = request.RequestUri;
            LastMethod = request.Method;
            LastContentType = request.Content?.Headers.ContentType?.MediaType;
            LastBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return await _respond(request, cancellationToken);
        }
    }
}
