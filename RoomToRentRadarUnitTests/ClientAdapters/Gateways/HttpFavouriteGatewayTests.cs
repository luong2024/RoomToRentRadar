using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

[TestFixture]
public class HttpFavouriteGatewayTests
{
    [Test]
    public async Task ListMyFavouritesAsync_BuildsQueryAndRewritesCoverUrls()
    {
        HttpRequestMessage? captured = null;
        var payload = new PagedResult<FavouriteDto>(
        [
            new FavouriteDto(
                new RoomCardDto(
                    "room-1",
                    "Cozy room near ICTU",
                    2_500_000,
                    22,
                    RoomType.BoardingRoom,
                    1.2,
                    true,
                    ListingStatus.Available,
                    "http://localhost:5000/media/thumb.jpg",
                    21.5851,
                    105.8066,
                    new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc),
                    true,
                    Furnishing.Full),
                new DateTime(2026, 11, 25, 10, 0, 0, DateTimeKind.Utc))
        ], 1, 2, 15);

        var handler = new RecordingHandler(req =>
        {
            captured = req;
            return JsonResponse(payload);
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://10.0.2.2:5000") };
        var sut = new HttpFavouriteGateway(client);

        var result = await sut.ListMyFavouritesAsync("ICTU", pageNumber: 2, pageSize: 15);

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(captured.RequestUri!.PathAndQuery, Is.EqualTo("/api/me/favourites?campusId=ICTU&pageNumber=2&pageSize=15"));
        Assert.That(result.Items, Has.Count.EqualTo(1));
        Assert.That(result.Items[0].Room.CoverThumbUrl, Is.EqualTo("http://10.0.2.2:5000/media/thumb.jpg"));
    }

    [Test]
    public async Task AddFavouriteAsync_SendsPutToEscapedRoomEndpoint()
    {
        HttpRequestMessage? captured = null;
        var handler = new RecordingHandler(req =>
        {
            captured = req;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var sut = new HttpFavouriteGateway(client);

        await sut.AddFavouriteAsync("room 1");

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.Method, Is.EqualTo(HttpMethod.Put));
        Assert.That(captured.RequestUri!.AbsolutePath, Is.EqualTo("/api/me/favourites/room%201"));
    }

    [Test]
    public async Task AddFavouriteAsync_WhenConflict409_ThrowsApiException()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent("{\"errorCode\":\"FAVOURITE_LIMIT_EXCEEDED\"}", Encoding.UTF8, "application/problem+json")
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var sut = new HttpFavouriteGateway(client);

        var ex = Assert.ThrowsAsync<ApiException>(async () => await sut.AddFavouriteAsync("room-201"));

        Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(ex.ErrorCode, Is.EqualTo("FAVOURITE_LIMIT_EXCEEDED"));
    }

    [Test]
    public async Task RemoveFavouriteAsync_SendsDeleteToEscapedRoomEndpoint()
    {
        HttpRequestMessage? captured = null;
        var handler = new RecordingHandler(req =>
        {
            captured = req;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var sut = new HttpFavouriteGateway(client);

        await sut.RemoveFavouriteAsync("room-9");

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.Method, Is.EqualTo(HttpMethod.Delete));
        Assert.That(captured.RequestUri!.AbsolutePath, Is.EqualTo("/api/me/favourites/room-9"));
    }

    [Test]
    public async Task AddOrRemoveFavouriteAsync_WhenRoomIdBlank_ThrowsArgumentException()
    {
        using var client = new HttpClient(new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent)))
        {
            BaseAddress = new Uri("http://localhost:5000")
        };
        var sut = new HttpFavouriteGateway(client);

        Assert.ThrowsAsync<ArgumentException>(async () => await sut.AddFavouriteAsync(" "));
        Assert.ThrowsAsync<ArgumentException>(async () => await sut.RemoveFavouriteAsync(""));
        await Task.CompletedTask;
    }

    private static HttpResponseMessage JsonResponse<T>(T value) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(value, ApiResponseReader.JsonOptions), Encoding.UTF8, "application/json")
        };

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
