using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>T05.4 — <c>getRoomDirections</c> client gateway (UC-18; BR-DIR-03).</summary>
[TestFixture]
public class HttpDirectionsGatewayTests
{
    private static readonly DirectionsRequest SampleRequest = new(
        new GeoPointDto(21.5851, 105.8066),
        TravelMode.Motorbike);

    [Test]
    public async Task GetRoomDirectionsAsync_PostsOriginAndMode_ToRoomDirectionsEndpoint()
    {
        var (gateway, stub, client) = Create(_ => JsonResponse(SampleDto()));
        using var _ = client;

        await gateway.GetRoomDirectionsAsync("room-1", SampleRequest);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/rooms/room-1/directions"));
            Assert.That(recorded.Authorization, Is.Null);
            Assert.That(recorded.BodyAsString, Does.Contain("\"origin\""));
            Assert.That(recorded.BodyAsString, Does.Contain("\"latitude\":21.5851"));
            Assert.That(recorded.BodyAsString, Does.Contain("\"longitude\":105.8066"));
            Assert.That(recorded.BodyAsString, Does.Contain("\"mode\":\"Motorbike\""));
        });
    }

    [Test]
    public async Task GetRoomDirectionsAsync_EscapesRoomIdInPath()
    {
        var (gateway, stub, client) = Create(_ => JsonResponse(SampleDto()));
        using var _ = client;

        await gateway.GetRoomDirectionsAsync("room/a b", SampleRequest);

        Assert.That(stub.Requests.Single().Uri.AbsolutePath, Is.EqualTo("/api/rooms/room%2Fa%20b/directions"));
    }

    [Test]
    public async Task GetRoomDirectionsAsync_ReturnsDeserializedDirectionsAndFallbackFlag()
    {
        var dto = SampleDto(isFallback: true);
        var (gateway, _, client) = Create(_ => JsonResponse(dto));
        using var __ = client;

        var result = await gateway.GetRoomDirectionsAsync("room-1", SampleRequest);

        Assert.Multiple(() =>
        {
            Assert.That(result.Mode, Is.EqualTo(TravelMode.Motorbike));
            Assert.That(result.IsFallback, Is.True);
            Assert.That(result.StraightLineMeters, Is.EqualTo(1000));
            Assert.That(result.DistanceMeters, Is.EqualTo(1250));
            Assert.That(result.DurationSeconds, Is.EqualTo(240));
            Assert.That(result.Path, Has.Count.EqualTo(2));
            Assert.That(result.Steps, Has.Count.EqualTo(1));
            Assert.That(result.Steps[0].Maneuver, Is.EqualTo(ManeuverType.Depart));
            Assert.That(result.Steps[0].StreetName, Is.EqualTo("Đường Z115"));
        });
    }

    [TestCase(HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed)]
    [TestCase(HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized)]
    [TestCase(HttpStatusCode.NotFound, ProblemCodes.RoomNotFound)]
    [TestCase(HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited)]
    public async Task GetRoomDirectionsAsync_ErrorResponse_ThrowsApiExceptionWithErrorCode(
        HttpStatusCode status,
        string errorCode)
    {
        var (gateway, _, client) = Create(_ => Problem(status, errorCode));
        using var __ = client;

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.GetRoomDirectionsAsync("room-1", SampleRequest));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(status));
            Assert.That(ex.ErrorCode, Is.EqualTo(errorCode));
        });

        await Task.CompletedTask;
    }

    [Test]
    public async Task GetRoomDirectionsAsync_InvalidInputs_Throw()
    {
        var (gateway, _, client) = Create(_ => JsonResponse(SampleDto()));
        using var __ = client;

        Assert.ThrowsAsync<ArgumentException>(async () => await gateway.GetRoomDirectionsAsync(" ", SampleRequest));
        Assert.ThrowsAsync<ArgumentNullException>(async () => await gateway.GetRoomDirectionsAsync("room-1", null!));

        await Task.CompletedTask;
    }

    private static (HttpDirectionsGateway Gateway, StubHttpMessageHandler Stub, HttpClient Client) Create(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var stub = new StubHttpMessageHandler(responder);
        var client = new HttpClient(stub) { BaseAddress = new Uri("http://localhost") };
        return (new HttpDirectionsGateway(client), stub, client);
    }

    private static DirectionsDto SampleDto(bool isFallback = false) => new(
        TravelMode.Motorbike,
        isFallback,
        1000,
        1250,
        240,
        [new GeoPointDto(21.5851, 105.8066), new GeoPointDto(21.5920, 105.8120)],
        [new DirectionStepDto(ManeuverType.Depart, "Đường Z115", 1250, 240, 0, 1, null)]);

    private static HttpResponseMessage JsonResponse(DirectionsDto dto) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            JsonSerializer.Serialize(dto, ApiResponseReader.JsonOptions),
            Encoding.UTF8,
            "application/json")
    };

    private static HttpResponseMessage Problem(HttpStatusCode status, string errorCode) => new(status)
    {
        Content = new StringContent(
            $$"""{"title":"Error","status":{{(int)status}},"errorCode":"{{errorCode}}"}""",
            Encoding.UTF8,
            "application/problem+json")
    };
}
