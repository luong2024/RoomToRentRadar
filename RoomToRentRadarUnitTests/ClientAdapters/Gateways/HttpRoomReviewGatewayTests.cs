using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

[TestFixture]
public class HttpRoomReviewGatewayTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 8, 8, 0, 0, DateTimeKind.Utc);
    private static readonly Uri ApiBase = new("http://10.0.2.2:5000");

    private static (HttpRoomReviewGateway Gateway, StubHttpMessageHandler Stub, HttpClient Client) Create(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var stub = new StubHttpMessageHandler(responder);
        var client = new HttpClient(stub) { BaseAddress = ApiBase };
        return (new HttpRoomReviewGateway(client), stub, client);
    }

    [Test]
    public async Task ListReviewsAsync_ValidRoom_BuildsPagingQueryAndDeserializesSummaryAndItems()
    {
        var payload = new RoomReviewsPageDto(
            new RoomRatingSummaryDto(4.5, 2, new StarBreakdownDto(1, 1, 0, 0, 0), RatingTier.High),
            new PagedResult<RoomReviewDto>(
                [
                    new RoomReviewDto("rev-2", "room-1", "stu-2", "Student Two", 5, "Clean!", FixedNow, FixedNow, "1"),
                    new RoomReviewDto("rev-1", "room-1", "stu-1", "Student One", 4, null, FixedNow.AddHours(-1), FixedNow.AddHours(-1), "1")
                ],
                2, 1, 10));

        var (gateway, stub, client) = Create(_ => Json(payload));
        using var _ = client;

        var result = await gateway.ListReviewsAsync("room/1", pageNumber: 1, pageSize: 10);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/rooms/room%2F1/reviews?pageNumber=1&pageSize=10"));
            Assert.That(result.Summary.AverageRating, Is.EqualTo(4.5));
            Assert.That(result.Summary.TotalReviews, Is.EqualTo(2));
            Assert.That(result.Reviews.Items, Has.Count.EqualTo(2));
            Assert.That(result.Reviews.Items[0].Id, Is.EqualTo("rev-2"));
        });
    }

    [Test]
    public async Task CreateReviewAsync_ValidPayload_PostsJsonAndReturnsCreatedReview()
    {
        var created = new RoomReviewDto("rev-1", "room-1", "stu-1", "Student One", 5, "Great room", FixedNow, FixedNow, "1");
        var (gateway, stub, client) = Create(_ => Json(created, HttpStatusCode.Created));
        using var _ = client;

        var result = await gateway.CreateReviewAsync("room-1", new CreateRoomReviewRequest(5, "Great room"));

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/rooms/room-1/reviews"));
            Assert.That(result.Id, Is.EqualTo("rev-1"));
            Assert.That(result.Rating, Is.EqualTo(5));
            Assert.That(result.ConcurrencyToken, Is.EqualTo("1"));
        });
    }

    [Test]
    public async Task UpdateReviewAsync_UnquotedToken_QuotesIfMatchHeaderAndReturnsUpdatedReview()
    {
        var updated = new RoomReviewDto("rev-1", "room-1", "stu-1", "Student One", 4, "Edited", FixedNow, FixedNow.AddMinutes(5), "2");
        var (gateway, stub, client) = Create(_ => Json(updated));
        using var _ = client;

        var result = await gateway.UpdateReviewAsync("room-1", "rev-1", "1", new UpdateRoomReviewRequest(4, "Edited"));

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Put));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/rooms/room-1/reviews/rev-1"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"1\""));
            Assert.That(result.ConcurrencyToken, Is.EqualTo("2"));
        });
    }

    [Test]
    public async Task UpdateReviewAsync_AlreadyQuotedToken_PreservesSingleQuotes()
    {
        var updated = new RoomReviewDto("rev-1", "room-1", "stu-1", "Student One", 4, "Edited", FixedNow, FixedNow, "2");
        var (gateway, stub, client) = Create(_ => Json(updated));
        using var _ = client;

        await gateway.UpdateReviewAsync("room-1", "rev-1", "\"1\"", new UpdateRoomReviewRequest(4, "Edited"));

        Assert.That(stub.Requests.Single().Headers["If-Match"].Single(), Is.EqualTo("\"1\""));
    }

    [Test]
    public async Task DeleteReviewAsync_ValidIds_SendsDeleteAndCompletesOn204()
    {
        var (gateway, stub, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        using var _ = client;

        await gateway.DeleteReviewAsync("room-1", "rev-1");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Delete));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/rooms/room-1/reviews/rev-1"));
        });
    }

    [TestCase(HttpStatusCode.Unauthorized, "UNAUTHORIZED")]
    [TestCase(HttpStatusCode.Forbidden, "FORBIDDEN_ROLE")]
    [TestCase(HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT")]
    [TestCase(HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH")]
    public async Task MutatingRequests_WhenServerReturnsProblemDetails_ThrowsApiExceptionWithStatusAndCode(
        HttpStatusCode statusCode,
        string errorCode)
    {
        var (gateway, _, client) = Create(_ => Problem(statusCode, errorCode, "Rejected"));
        using var _ = client;

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.UpdateReviewAsync("room-1", "rev-1", "1", new UpdateRoomReviewRequest(5, "Test")));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(statusCode));
            Assert.That(ex.ErrorCode, Is.EqualTo(errorCode));
        });
    }

    [Test]
    public async Task GatewayMethods_WhenRequiredIdentifiersBlank_ThrowArgumentException()
    {
        var (gateway, _, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var _ = client;

        Assert.ThrowsAsync<ArgumentException>(async () => await gateway.ListReviewsAsync(" "));
        Assert.ThrowsAsync<ArgumentException>(async () => await gateway.CreateReviewAsync("", new CreateRoomReviewRequest(5)));
        Assert.ThrowsAsync<ArgumentException>(async () => await gateway.UpdateReviewAsync("room-1", "rev-1", " ", new UpdateRoomReviewRequest(5)));
        Assert.ThrowsAsync<ArgumentException>(async () => await gateway.DeleteReviewAsync("room-1", ""));
        await Task.CompletedTask;
    }

    private static HttpResponseMessage Json<T>(T value, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(value, ApiResponseReader.JsonOptions),
                Encoding.UTF8,
                "application/json")
        };

    private static HttpResponseMessage Problem(HttpStatusCode statusCode, string errorCode, string detail) =>
        new(statusCode)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { title = "Error", status = (int)statusCode, detail, errorCode }),
                Encoding.UTF8,
                "application/problem+json")
        };
}
