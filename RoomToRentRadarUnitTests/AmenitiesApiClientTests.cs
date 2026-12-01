using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Amenities;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class AmenitiesApiClientTests
{
    private static readonly Guid ListingId = Guid.Parse("5b6c7d8e-9f00-4a1b-8c2d-3e4f5a6b7c8d");

    [Test]
    public async Task GetForListingAsync_UsesListingAmenitiesEndpointAndReadsGroups()
    {
        var handler = new StubHandler(request =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(
                request.RequestUri!.AbsolutePath,
                Is.EqualTo($"/api/v1/listings/{ListingId}/amenities"));
            return Task.FromResult(JsonResponse(Response()));
        });

        var result = await Client(handler).GetForListingAsync(ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(AmenitiesFetchOutcome.Found));
            Assert.That(result.Amenities, Is.Not.Null);
            Assert.That(result.Amenities!.Attribution, Is.EqualTo("Powered by Google"));
            Assert.That(result.Amenities.Stale, Is.True);
            Assert.That(result.Amenities.Unavailable, Is.False);
            Assert.That(result.Amenities.Groups, Has.Count.EqualTo(2));
            Assert.That(result.Amenities.Groups[0].Category, Is.EqualTo(AmenityCategory.Education));
            Assert.That(result.Amenities.Groups[0].RadiusKm, Is.EqualTo(3d));
            Assert.That(result.Amenities.Groups[0].Items[0].Name, Is.EqualTo("Trường ĐH Bách Khoa"));
            Assert.That(result.Amenities.Groups[0].Items[0].DistanceKm, Is.EqualTo(0.3));
            Assert.That(result.Amenities.Groups[1].Category, Is.EqualTo(AmenityCategory.FoodLeisure));
        });
    }

    [Test]
    public async Task GetForAreaAsync_SendsInvariantCoordinatesAndCategoryWireValues()
    {
        Uri? requestedUri = null;
        var handler = new StubHandler(request =>
        {
            requestedUri = request.RequestUri;
            return Task.FromResult(JsonResponse(Response()));
        });

        await Client(handler).GetForAreaAsync(
            10.703,
            106.703,
            [AmenityCategory.Education, AmenityCategory.FoodLeisure]);

        Assert.Multiple(() =>
        {
            Assert.That(requestedUri!.AbsolutePath, Is.EqualTo("/api/v1/amenities/nearby"));
            Assert.That(requestedUri.Query, Is.EqualTo(
                "?lat=10.703&lng=106.703&categories=education,food_leisure"));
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

        await Client(handler).GetForAreaAsync(10.5, 106.25);

        Assert.That(requestedUri!.Query, Is.EqualTo("?lat=10.5&lng=106.25"));
    }

    [Test]
    public async Task GetForListingAsync_NotFound_ReturnsNotFoundOutcome()
    {
        var handler = new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));

        var result = await Client(handler).GetForListingAsync(ListingId);

        Assert.That(result.Outcome, Is.EqualTo(AmenitiesFetchOutcome.NotFound));
    }

    [Test]
    public async Task GetForListingAsync_UnprocessableEntity_ReturnsMissingCoordinatesOutcome()
    {
        var handler = new StubHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)));

        var result = await Client(handler).GetForListingAsync(ListingId);

        Assert.That(result.Outcome, Is.EqualTo(AmenitiesFetchOutcome.MissingCoordinates));
    }

    [Test]
    public async Task GetForListingAsync_TooManyRequests_ReturnsRetryAfter()
    {
        var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(
                TimeSpan.FromSeconds(45));
            return Task.FromResult(response);
        });

        var result = await Client(handler).GetForListingAsync(ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(AmenitiesFetchOutcome.RateLimited));
            Assert.That(result.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(45)));
        });
    }

    [Test]
    public void GetForListingAsync_ServerError_Throws()
    {
        var handler = new StubHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.InternalServerError)));

        Assert.ThrowsAsync<HttpRequestException>(() => Client(handler).GetForListingAsync(ListingId));
    }

    private static AmenitiesApiClient Client(HttpMessageHandler handler)
        => new(new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") });

    private static NearbyAmenitiesResponse Response() => new(
        new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc),
        Stale: true,
        Unavailable: false,
        "Powered by Google",
        [
            new AmenityGroupDto(AmenityCategory.Education, 3d,
            [
                new NearbyAmenityDto(
                    "place-1", "Trường ĐH Bách Khoa", AmenityCategory.Education,
                    10.7725, 106.6578, 0.3, "268 Lý Thường Kiệt", 4.6)
            ]),
            new AmenityGroupDto(AmenityCategory.FoodLeisure, 1d, [])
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
