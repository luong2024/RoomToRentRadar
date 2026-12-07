using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Infrastructure.Adapters.Mocks;
using RoomToRentRadar.Infrastructure.Adapters.Routing;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// US05 / T05.4 / ADR-007: OpenRouteService POST GeoJSON directions adapter and mock tests
/// (driving-car/foot-walking, lng/lat order, maneuver mapping, unnamed "-", roundabout exit, timeout, quota, malformed JSON, unroutable).
/// </summary>
[TestFixture]
public class OpenRouteServiceDirectionsAdapterTests
{
    private const string ValidGeoJson = """
        {
          "type": "FeatureCollection",
          "features": [
            {
              "type": "Feature",
              "properties": {
                "summary": { "distance": 1841.2, "duration": 235.3 },
                "segments": [
                  {
                    "distance": 1841.2,
                    "duration": 235.3,
                    "steps": [
                      { "distance": 118.2, "duration": 21.3, "type": 11, "instruction": "Head northwest", "name": "-", "way_points": [0, 1] },
                      { "distance": 658.8, "duration": 47.4, "type": 0, "instruction": "Turn left onto Đường Z115", "name": "Đường Z115", "way_points": [1, 2] },
                      { "distance": 112.3, "duration": 4.8, "type": 7, "exit_number": 3, "instruction": "Enter roundabout", "name": "Đường Bắc Kạn", "way_points": [2, 3] },
                      { "distance": 0.0, "duration": 0.0, "type": 10, "instruction": "Arrive", "name": "-", "way_points": [3, 3] }
                    ]
                  }
                ]
              },
              "geometry": {
                "type": "LineString",
                "coordinates": [
                  [105.80662, 21.585112],
                  [105.80750, 21.586000],
                  [105.81100, 21.588000],
                  [105.81450, 21.589800]
                ]
              }
            }
          ]
        }
        """;

    [TestCase(TravelMode.Motorbike, "driving-car")]
    [TestCase(TravelMode.Walking, "foot-walking")]
    public async Task GetDirectionsAsync_ValidResponse_PostsLngLatAndMapsStepsAndPath(TravelMode mode, string expectedProfile)
    {
        Uri? recordedUri = null;
        HttpMethod? recordedMethod = null;
        string? recordedAuth = null;
        string? recordedBody = null;

        var handler = new DelegateHttpMessageHandler(async (request, ct) =>
        {
            recordedUri = request.RequestUri;
            recordedMethod = request.Method;
            recordedAuth = request.Headers.TryGetValues("Authorization", out var vals) ? vals.FirstOrDefault() : null;
            recordedBody = await request.Content!.ReadAsStringAsync(ct);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ValidGeoJson, Encoding.UTF8, "application/geo+json")
            };
        });

        using var httpClient = new HttpClient(handler);
        var sut = new OpenRouteServiceDirectionsAdapter(httpClient, new RoutingSettings
        {
            OpenRouteServiceApiKey = "  test-ors-key  ",
            TimeoutSeconds = 3
        });

        var result = await sut.GetDirectionsAsync(21.5851, 105.8066, 21.5898, 105.8145, mode);

        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(recordedMethod, Is.EqualTo(HttpMethod.Post));
            Assert.That(recordedUri!.AbsoluteUri, Is.EqualTo($"https://api.heigit.org/openrouteservice/v2/directions/{expectedProfile}/geojson"));
            Assert.That(recordedAuth, Is.EqualTo("test-ors-key"));

            using var bodyDoc = JsonDocument.Parse(recordedBody!);
            var coords = bodyDoc.RootElement.GetProperty("coordinates");
            Assert.That(coords[0][0].GetDouble(), Is.EqualTo(105.8066).Within(1e-6));
            Assert.That(coords[0][1].GetDouble(), Is.EqualTo(21.5851).Within(1e-6));
            Assert.That(coords[1][0].GetDouble(), Is.EqualTo(105.8145).Within(1e-6));
            Assert.That(coords[1][1].GetDouble(), Is.EqualTo(21.5898).Within(1e-6));

            Assert.That(result!.DistanceMeters, Is.EqualTo(1841));
            Assert.That(result.DurationSeconds, Is.EqualTo(235));
            Assert.That(result.Path, Has.Count.EqualTo(4));
            Assert.That(result.Path[0].Latitude, Is.EqualTo(21.585112).Within(1e-6));
            Assert.That(result.Path[0].Longitude, Is.EqualTo(105.80662).Within(1e-6));

            Assert.That(result.Steps, Has.Count.EqualTo(4));
            Assert.That(result.Steps[0].Maneuver, Is.EqualTo(ManeuverType.Depart));
            Assert.That(result.Steps[0].StreetName, Is.Null); // "-" treated as unnamed
            Assert.That(result.Steps[1].Maneuver, Is.EqualTo(ManeuverType.TurnLeft));
            Assert.That(result.Steps[1].StreetName, Is.EqualTo("Đường Z115"));
            Assert.That(result.Steps[1].PathStartIndex, Is.EqualTo(1));
            Assert.That(result.Steps[1].PathEndIndex, Is.EqualTo(2));
            Assert.That(result.Steps[2].Maneuver, Is.EqualTo(ManeuverType.EnterRoundabout));
            Assert.That(result.Steps[2].RoundaboutExit, Is.EqualTo(3));
            Assert.That(result.Steps[3].Maneuver, Is.EqualTo(ManeuverType.Arrive));
            Assert.That(result.Steps[3].PathStartIndex, Is.EqualTo(3));
            Assert.That(result.Steps[3].PathEndIndex, Is.EqualTo(3));
        });
    }

    [TestCase(0, ManeuverType.TurnLeft)]
    [TestCase(1, ManeuverType.TurnRight)]
    [TestCase(2, ManeuverType.SharpLeft)]
    [TestCase(3, ManeuverType.SharpRight)]
    [TestCase(4, ManeuverType.SlightLeft)]
    [TestCase(5, ManeuverType.SlightRight)]
    [TestCase(6, ManeuverType.Continue)]
    [TestCase(7, ManeuverType.EnterRoundabout)]
    [TestCase(8, ManeuverType.ExitRoundabout)]
    [TestCase(9, ManeuverType.UTurn)]
    [TestCase(10, ManeuverType.Arrive)]
    [TestCase(11, ManeuverType.Depart)]
    [TestCase(12, ManeuverType.KeepLeft)]
    [TestCase(13, ManeuverType.KeepRight)]
    [TestCase(99, ManeuverType.Continue)]
    public async Task GetDirectionsAsync_AllStepTypes_MapExpectedManeuver(int orsType, ManeuverType expected)
    {
        var json = $$"""
        {
          "features": [{
            "properties": {
              "summary": { "distance": 100, "duration": 20 },
              "segments": [{
                "steps": [{ "distance": 100, "duration": 20, "type": {{orsType}}, "name": "Z115", "way_points": [0, 1] }]
              }]
            },
            "geometry": { "coordinates": [[105.8066, 21.5851], [105.8075, 21.5860]] }
          }]
        }
        """;

        var handler = new DelegateHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        }));
        using var httpClient = new HttpClient(handler);
        var sut = new OpenRouteServiceDirectionsAdapter(httpClient, new RoutingSettings { OpenRouteServiceApiKey = "key" });

        var result = await sut.GetDirectionsAsync(21.5851, 105.8066, 21.5860, 105.8075, TravelMode.Motorbike);

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Steps[0].Maneuver, Is.EqualTo(expected));
    }

    [TestCase(HttpStatusCode.TooManyRequests)]
    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.BadRequest)]
    [TestCase(HttpStatusCode.InternalServerError)]
    public async Task GetDirectionsAsync_HttpErrorOrUnroutable_ReturnsNullForFallback(HttpStatusCode status)
    {
        var handler = new DelegateHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent("""{"error":{"code":2010,"message":"Could not find routable point"}}""", Encoding.UTF8, "application/json")
        }));
        using var httpClient = new HttpClient(handler);
        var sut = new OpenRouteServiceDirectionsAdapter(httpClient, new RoutingSettings { OpenRouteServiceApiKey = "key" });

        var result = await sut.GetDirectionsAsync(21.5851, 105.8066, 21.5898, 105.8145, TravelMode.Motorbike);

        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task GetDirectionsAsync_Timeout_CancelsAndReturnsNull()
    {
        var handler = new DelegateHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var httpClient = new HttpClient(handler);
        var sut = new OpenRouteServiceDirectionsAdapter(httpClient, new RoutingSettings
        {
            OpenRouteServiceApiKey = "key",
            TimeoutSeconds = 1
        });

        var result = await sut.GetDirectionsAsync(21.5851, 105.8066, 21.5898, 105.8145, TravelMode.Motorbike);

        Assert.That(result, Is.Null);
    }

    [TestCase("{bad-json")]
    [TestCase("""{"features":[]}""")]
    [TestCase("[]")]
    [TestCase("""{"features":[null]}""")]
    [TestCase("""{"features":[{"properties":{"summary":{"distance":"far","duration":10},"segments":[]},"geometry":{"coordinates":[[105.80,21.58],[105.81,21.59]]}}]}""")]
    [TestCase("""{"features":[{"properties":{"summary":{"distance":100,"duration":10},"segments":[{"steps":[{"type":"left","distance":100,"duration":10,"way_points":[0,1]}]}]},"geometry":{"coordinates":[[105.80,21.58],[105.81,21.59]]}}]}""")]
    [TestCase("""{"features":[{"properties":{"summary":{"distance":100,"duration":10},"segments":[]},"geometry":{"coordinates":[]}}]}""")]
    public async Task GetDirectionsAsync_MalformedOrEmptyResponse_ReturnsNull(string payload)
    {
        var handler = new DelegateHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        }));
        using var httpClient = new HttpClient(handler);
        var sut = new OpenRouteServiceDirectionsAdapter(httpClient, new RoutingSettings { OpenRouteServiceApiKey = "key" });

        var result = await sut.GetDirectionsAsync(21.5851, 105.8066, 21.5898, 105.8145, TravelMode.Motorbike);

        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task GetDirectionsAsync_MissingApiKey_SkipsHttpAndReturnsNull()
    {
        var called = false;
        var handler = new DelegateHttpMessageHandler((_, _) =>
        {
            called = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var httpClient = new HttpClient(handler);
        var sut = new OpenRouteServiceDirectionsAdapter(httpClient, new RoutingSettings { OpenRouteServiceApiKey = null });

        var result = await sut.GetDirectionsAsync(21.5851, 105.8066, 21.5898, 105.8145, TravelMode.Motorbike);

        Assert.Multiple(() =>
        {
            Assert.That(called, Is.False);
            Assert.That(result, Is.Null);
        });
    }

    [Test]
    public async Task GetDirectionsAsync_CallerCancelled_PropagatesOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new DelegateHttpMessageHandler((_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var httpClient = new HttpClient(handler);
        var sut = new OpenRouteServiceDirectionsAdapter(httpClient, new RoutingSettings { OpenRouteServiceApiKey = "key" });

        await Assert.ThatAsync(
            () => sut.GetDirectionsAsync(21.5851, 105.8066, 21.5898, 105.8145, TravelMode.Motorbike, cts.Token),
            Throws.TypeOf<OperationCanceledException>());
    }

    [Test]
    public async Task MockDirectionsAdapter_ValidRoute_ReturnsConsistentPathAndStepIndices()
    {
        var sut = new MockDirectionsAdapter();

        var result = await sut.GetDirectionsAsync(21.5851, 105.8066, 21.5898, 105.8145, TravelMode.Motorbike);

        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.DistanceMeters, Is.GreaterThan(0));
            Assert.That(result.DurationSeconds, Is.GreaterThan(0));
            Assert.That(result.Path, Has.Count.GreaterThanOrEqualTo(3));
            Assert.That(result.Steps, Has.Count.GreaterThanOrEqualTo(3));
            Assert.That(result.Steps[0].Maneuver, Is.EqualTo(ManeuverType.Depart));
            Assert.That(result.Steps[^1].Maneuver, Is.EqualTo(ManeuverType.Arrive));
            Assert.That(result.Steps.All(s =>
                s.PathStartIndex >= 0 &&
                s.PathEndIndex >= s.PathStartIndex &&
                s.PathEndIndex < result.Path.Count), Is.True);
        });
    }

    private sealed class DelegateHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public DelegateHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
            => _handler = handler;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _handler(request, cancellationToken);
    }
}
