using System.Net;
using Moq;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class FavouritesServiceTests
{
    [Test]
    public async Task GetMyFavouritesAsync_UsesExistingApiRouteAndMapsRoom()
    {
        var apiClient = new Mock<IApiClient>();
        apiClient.Setup(client => client.GetAsync<FavouritesService.FavouriteListResponse>("api/v1/favourites", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FavouritesService.FavouriteListResponse
            {
                Items = [new FavouritesService.FavouriteResponse
                {
                    RoomId = "room-1", Title = "Room 1", Price = 1_500_000, Area = 20, Address = "Campus road", IsAvailable = true
                }]
            });
        var service = new FavouritesService(apiClient.Object, Mock.Of<IDeleteApiClient>());

        var rooms = await service.GetMyFavouritesAsync();

        Assert.That(rooms.Single().IsFavorite, Is.True);
        Assert.That(rooms.Single().Id, Is.EqualTo("room-1"));
        apiClient.Verify(client => client.GetAsync<FavouritesService.FavouriteListResponse>("api/v1/favourites", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task AddFavouriteAsync_PostsRoomIdToExistingApiRoute()
    {
        var apiClient = new Mock<IApiClient>();
        apiClient.Setup(client => client.PostAsync<FavouritesService.AddFavouriteRequest, FavouritesService.FavouriteResponse>(
                "api/v1/favourites", It.Is<FavouritesService.AddFavouriteRequest>(request => request.RoomId == "room-1"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FavouritesService.FavouriteResponse { RoomId = "room-1" });

        await new FavouritesService(apiClient.Object, Mock.Of<IDeleteApiClient>()).AddFavouriteAsync("room-1");

        apiClient.Verify(client => client.PostAsync<FavouritesService.AddFavouriteRequest, FavouritesService.FavouriteResponse>(
            "api/v1/favourites", It.Is<FavouritesService.AddFavouriteRequest>(request => request.RoomId == "room-1"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task RemoveFavouriteAsync_DeletesEscapedRoomIdFromExistingApiRoute()
    {
        HttpMethod? method = null;
        string? path = null;
        using var httpClient = new HttpClient(new RespondingHandler(request =>
        {
            method = request.Method;
            path = request.RequestUri?.PathAndQuery;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        })) { BaseAddress = new Uri("https://example.test/") };
        var apiClient = new ApiClient(httpClient);

        await new FavouritesService(apiClient, apiClient).RemoveFavouriteAsync("room / 1");

        Assert.That(method, Is.EqualTo(HttpMethod.Delete));
        Assert.That(path, Is.EqualTo("/api/v1/favourites/room%20%2F%201"));
    }

    [Test]
    public void RemoveFavouriteAsync_WhenDeleteFails_PropagatesFailure()
    {
        var deleteClient = new Mock<IDeleteApiClient>();
        deleteClient.Setup(client => client.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Delete failed"));
        var service = new FavouritesService(Mock.Of<IApiClient>(), deleteClient.Object);

        Assert.That(async () => await service.RemoveFavouriteAsync("room-1"),
            Throws.TypeOf<HttpRequestException>());
    }

    private sealed class RespondingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
