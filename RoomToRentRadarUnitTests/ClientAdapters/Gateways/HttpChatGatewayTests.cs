using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>
/// US14 / T14.2: unit tests for <see cref="HttpChatGateway"/> covering all 6 Chat REST operations,
/// <c>MediaUrlRewriter</c> on pinned room thumbnails, error code mapping, and argument validation.
/// </summary>
[TestFixture]
public class HttpChatGatewayTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 6, 8, 0, 0, DateTimeKind.Utc);
    private static readonly Uri ApiBase = new("http://10.0.2.2:5000");

    private static (HttpChatGateway Gateway, StubHttpMessageHandler Stub, HttpClient Client) Create(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var stub = new StubHttpMessageHandler(responder);
        var client = new HttpClient(stub) { BaseAddress = ApiBase };
        return (new HttpChatGateway(client), stub, client);
    }

    [Test]
    public async Task StartConversationAsync_PostsRoomConversationsAndRewritesCoverThumbUrl()
    {
        var payload = SampleConversation("conv-1", "http://localhost:5000/media/rooms/r1/thumb.jpg");
        var (gateway, stub, client) = Create(_ => Json(payload, HttpStatusCode.Created));
        using var _ = client;

        var result = await gateway.StartConversationAsync(" room/1 ");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/rooms/room%2F1/conversations"));
            Assert.That(result.Id, Is.EqualTo("conv-1"));
            Assert.That(result.Room.CoverThumbUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/r1/thumb.jpg"));
        });
    }

    [Test]
    public async Task StartConversationAsync_BlankRoomId_ThrowsArgumentException()
    {
        var (gateway, _, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var _ = client;

        Assert.ThrowsAsync<ArgumentException>(async () => await gateway.StartConversationAsync("   "));
        await Task.CompletedTask;
    }

    [Test]
    public async Task ListMyConversationsAsync_GetsPagedListAndRewritesCoverThumbUrls()
    {
        var payload = new PagedResult<ConversationDto>(
            [SampleConversation("conv-1", "http://localhost:5000/media/rooms/r1/thumb.jpg")],
            TotalCount: 1,
            PageNumber: 2,
            PageSize: 15);
        var (gateway, stub, client) = Create(_ => Json(payload));
        using var _ = client;

        var result = await gateway.ListMyConversationsAsync(pageNumber: 2, pageSize: 15);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/me/conversations?pageNumber=2&pageSize=15"));
            Assert.That(result.Items, Has.Count.EqualTo(1));
            Assert.That(result.Items[0].Room.CoverThumbUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/r1/thumb.jpg"));
        });
    }

    [Test]
    public async Task GetConversationAsync_GetsHeaderAndRewritesCoverThumbUrl()
    {
        var payload = SampleConversation("conv-9", "http://127.0.0.1:5000/media/rooms/r9/thumb.jpg");
        var (gateway, stub, client) = Create(_ => Json(payload));
        using var _ = client;

        var result = await gateway.GetConversationAsync("conv-9");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/conversations/conv-9"));
            Assert.That(result.Room.CoverThumbUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/r9/thumb.jpg"));
        });
    }

    [Test]
    public async Task GetConversationMessagesAsync_IncludesEncodedCursorWhenProvided()
    {
        var payload = new MessagePage([SampleMessage("msg-1", "conv-1")], NextBefore: "cursor-2");
        var (gateway, stub, client) = Create(_ => Json(payload));
        using var _ = client;

        var page = await gateway.GetConversationMessagesAsync("conv-1", before: "abc+def/1=", limit: 25);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/conversations/conv-1/messages?limit=25&before=abc%2Bdef%2F1%3D"));
            Assert.That(page.Items, Has.Count.EqualTo(1));
            Assert.That(page.NextBefore, Is.EqualTo("cursor-2"));
        });
    }

    [Test]
    public async Task GetConversationMessagesAsync_WithoutCursor_OmitsBeforeParameter()
    {
        var payload = new MessagePage([], NextBefore: null);
        var (gateway, stub, client) = Create(_ => Json(payload));
        using var _ = client;

        await gateway.GetConversationMessagesAsync("conv-1");

        var recorded = stub.Requests.Single();
        Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/conversations/conv-1/messages?limit=30"));
    }

    [Test]
    public async Task SendMessageAsync_PostsCamelCaseRequestAndReadsMessageDto()
    {
        var clientMessageId = Guid.NewGuid().ToString("D");
        var responseDto = SampleMessage("msg-1", "conv-1", clientMessageId);
        var (gateway, stub, client) = Create(_ => Json(responseDto, HttpStatusCode.Created));
        using var _ = client;

        var result = await gateway.SendMessageAsync("conv-1", new SendMessageRequest(clientMessageId, "Xin chào"));

        var recorded = stub.Requests.Single();
        using var bodyDoc = JsonDocument.Parse(recorded.BodyAsString!);
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/conversations/conv-1/messages"));
            Assert.That(bodyDoc.RootElement.GetProperty("clientMessageId").GetString(), Is.EqualTo(clientMessageId));
            Assert.That(bodyDoc.RootElement.GetProperty("body").GetString(), Is.EqualTo("Xin chào"));
            Assert.That(result.Id, Is.EqualTo("msg-1"));
        });
    }

    [Test]
    public async Task SendMessageAsync_RateLimited429_ThrowsApiExceptionWithRateLimitedCode()
    {
        var (gateway, _, client) = Create(_ => Problem(HttpStatusCode.TooManyRequests, "RATE_LIMITED", "Too many messages."));
        using var _ = client;

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.SendMessageAsync("conv-1", new SendMessageRequest(Guid.NewGuid().ToString("D"), "Spam")));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            Assert.That(ex.ErrorCode, Is.EqualTo("RATE_LIMITED"));
        });
    }

    [Test]
    public async Task MarkConversationReadAsync_PostsReadEndpointAndThrowsOnNotFound()
    {
        var (gateway, stub, client) = Create(req =>
            req.RequestUri!.AbsolutePath.Contains("missing", StringComparison.Ordinal)
                ? Problem(HttpStatusCode.NotFound, "NOT_FOUND", "Conversation not found.")
                : new HttpResponseMessage(HttpStatusCode.NoContent));
        using var _ = client;

        await gateway.MarkConversationReadAsync("conv-1");
        Assert.That(stub.Requests.Single().Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(stub.Requests.Single().Uri.PathAndQuery, Is.EqualTo("/api/conversations/conv-1/read"));

        var ex = Assert.ThrowsAsync<ApiException>(async () => await gateway.MarkConversationReadAsync("missing"));
        Assert.That(ex!.ErrorCode, Is.EqualTo("NOT_FOUND"));
    }

    private static ConversationDto SampleConversation(string id, string? coverThumbUrl) => new(
        id,
        new ConversationRoomDto("room-1", "Phòng gần ICTU", coverThumbUrl, 2_000_000, ListingStatus.Available),
        new ConversationPartyDto("landlord-1", "Chủ Trọ", UserRole.Landlord),
        "Chào bạn",
        FixedNow,
        1,
        true,
        FixedNow);

    private static MessageDto SampleMessage(string id, string convId, string? clientMessageId = null) => new(
        id,
        convId,
        "student-1",
        clientMessageId ?? Guid.NewGuid().ToString("D"),
        "Xin chào",
        FixedNow);

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body, ApiResponseReader.JsonOptions), Encoding.UTF8, "application/json")
        };

    private static HttpResponseMessage Problem(HttpStatusCode status, string errorCode, string detail) =>
        new(status)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { status = (int)status, errorCode, detail }),
                Encoding.UTF8,
                "application/problem+json")
        };
}
