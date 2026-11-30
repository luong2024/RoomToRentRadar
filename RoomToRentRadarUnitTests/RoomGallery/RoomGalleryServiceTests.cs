using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Models.RoomGallery;
using RoomToRentRadar.Services.RoomGallery;

namespace RoomToRentRadarUnitTests.RoomGallery;

[TestFixture]
public class RoomGalleryServiceTests
{
    [Test]
    public async Task GetGalleryAsync_AC3_CachesResponseByETagAndReturnsCachedDataOn304NotModified()
    {
        var handler = new StubHttpMessageHandler((request, callCount) =>
        {
            if (callCount == 1)
            {
                var dto = new RoomGalleryApiDto
                {
                    RoomId = "room-001",
                    TotalCount = 2,
                    HasPhotos = true,
                    Has360Photos = true,
                    Photos =
                    [
                        new RoomPhotoApiDto
                        {
                            Id = "p1",
                            RoomId = "room-001",
                            Url = "https://cdn.test/p1.jpg",
                            ThumbnailUrl = "https://cdn.test/p1_thumb.jpg",
                            Is360 = false,
                            IsCover = true,
                            DisplayOrder = 0
                        },
                        new RoomPhotoApiDto
                        {
                            Id = "p2",
                            RoomId = "room-001",
                            Url = "https://cdn.test/p2_360.jpg",
                            ThumbnailUrl = "https://cdn.test/p2_360_thumb.jpg",
                            Is360 = true,
                            IsCover = false,
                            DisplayOrder = 1
                        }
                    ]
                };

                var ok = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(dto), Encoding.UTF8, "application/json")
                };
                ok.Headers.ETag = new EntityTagHeaderValue("\"etag-v1\"");
                return ok;
            }

            Assert.That(request.Headers.IfNoneMatch.ToString(), Is.EqualTo("\"etag-v1\""));
            return new HttpResponseMessage(HttpStatusCode.NotModified);
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:49966/") };
        var service = new RoomGalleryService(httpClient);

        var first = await service.GetGalleryAsync("room-001");
        var second = await service.GetGalleryAsync("room-001");

        Assert.Multiple(() =>
        {
            Assert.That(first.TotalCount, Is.EqualTo(2));
            Assert.That(first.Has360Photos, Is.True);
            Assert.That(second.TotalCount, Is.EqualTo(2));
            Assert.That(second.Photos[1].Is360, Is.True);
            Assert.That(handler.CallCount, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task GetGalleryAsync_WhenNotFound_ReturnsEmptyGallery()
    {
        var handler = new StubHttpMessageHandler((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:49966/") };
        var service = new RoomGalleryService(httpClient);

        var result = await service.GetGalleryAsync("missing-room");

        Assert.Multiple(() =>
        {
            Assert.That(result.HasPhotos, Is.False);
            Assert.That(result.TotalCount, Is.EqualTo(0));
            Assert.That(result.Photos, Is.Empty);
        });
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, int, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(responder(request, CallCount));
        }
    }
}
