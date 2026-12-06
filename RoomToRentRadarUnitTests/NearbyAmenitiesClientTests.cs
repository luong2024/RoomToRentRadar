using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class NearbyAmenitiesClientTests
{
    [Test]
    public async Task GetForAreaAsync_SendsInvariantCoordinatesRadiusAndCategoryWireValues()
    {
        Uri? requestedUri = null;
        var handler = new StubHandler(request =>
        {
            requestedUri = request.RequestUri;
            return Task.FromResult(JsonResponse(Response()));
        });

        var result = await Client(handler).GetForAreaAsync(
            10.703,
            106.703,
            1.5,
            [AmenityCategory.Education, AmenityCategory.FoodLeisure]);

        Assert.Multiple(() =>
        {
            Assert.That(requestedUri!.AbsolutePath, Is.EqualTo("/api/v1/amenities/nearby"));
            Assert.That(requestedUri.Query, Is.EqualTo(
                "?lat=10.703&lng=106.703&radius_km=1.5&categories=education,food_leisure"));
            Assert.That(result.Outcome, Is.EqualTo(NearbyAmenitiesFetchOutcome.Found));
            Assert.That(result.Amenities, Is.Not.Null);
            Assert.That(result.Amenities!.Attribution, Is.EqualTo("Powered by Google"));
            Assert.That(result.Amenities.Stale, Is.True);
            Assert.That(result.Amenities.Unavailable, Is.False);
            Assert.That(result.Amenities.Groups, Has.Count.EqualTo(2));
            Assert.That(result.Amenities.Groups[0].Category, Is.EqualTo(AmenityCategory.Education));
            Assert.That(result.Amenities.Groups[0].RadiusKm, Is.EqualTo(3d));
            Assert.That(result.Amenities.Groups[0].Items[0].Name, Is.EqualTo("Trường ĐH Bách Khoa"));
            Assert.That(result.Amenities.Groups[0].Items[0].DistanceM, Is.EqualTo(300));
            Assert.That(result.Amenities.Groups[1].Category, Is.EqualTo(AmenityCategory.FoodLeisure));
        });
    }

    [Test]
    public async Task GetForAreaAsync_WithoutCategories_OmitsTheQueryParameter()
    {
        Uri? requestedUri = null;
        var handler = new StubHandler(request =>
        {
            requestedUri = request.RequestUri;
            return Task.FromResult(JsonResponse(Response()));
        });

        await Client(handler).GetForAreaAsync(10.5, 106.25, 3);

        Assert.That(requestedUri!.Query, Is.EqualTo("?lat=10.5&lng=106.25&radius_km=3"));
    }

    [Test]
    public async Task GetForAreaAsync_NotFound_ReturnsNotFoundOutcome()
    {
        var handler = new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));

        var result = await Client(handler).GetForAreaAsync(10.7, 106.7, 1);

        Assert.That(result.Outcome, Is.EqualTo(NearbyAmenitiesFetchOutcome.NotFound));
    }

    [Test]
    public async Task GetForAreaAsync_BadRequest_ReturnsMissingCoordinatesOutcome()
    {
        var handler = new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)));

        var result = await Client(handler).GetForAreaAsync(10.7, 106.7, 1);

        Assert.That(result.Outcome, Is.EqualTo(NearbyAmenitiesFetchOutcome.MissingCoordinates));
    }

    [Test]
    public async Task GetForAreaAsync_TooManyRequests_ReturnsRetryAfter()
    {
        var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(
                TimeSpan.FromSeconds(45));
            return Task.FromResult(response);
        });

        var result = await Client(handler).GetForAreaAsync(10.7, 106.7, 1);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(NearbyAmenitiesFetchOutcome.RateLimited));
            Assert.That(result.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(45)));
        });
    }

    [Test]
    public void GetForAreaAsync_ServerError_Throws()
    {
        var handler = new StubHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.InternalServerError)));

        Assert.ThrowsAsync<HttpRequestException>(() => Client(handler).GetForAreaAsync(10.7, 106.7, 1));
    }

    private static NearbyAmenitiesClient Client(HttpMessageHandler handler)
        => new(new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") });

    private static NearbyAmenitiesDto Response() => new(
        new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc),
        Stale: true,
        Unavailable: false,
        "Powered by Google",
        [
            new NearbyAmenityGroupDto(AmenityCategory.Education, 3d,
            [
                new NearbyAmenityItemDto(
                    "Trường ĐH Bách Khoa", AmenityCategory.Education, 300,
                    10.7725, 106.6578, "268 Lý Thường Kiệt", 4.6)
            ]),
            new NearbyAmenityGroupDto(AmenityCategory.FoodLeisure, 1d, [])
        ]);

    private static HttpResponseMessage JsonResponse<T>(T value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            JsonSerializer.Serialize(value, ApiJson.Options),
            Encoding.UTF8,
            "application/json")
    };

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => respond(request);
    }
}
