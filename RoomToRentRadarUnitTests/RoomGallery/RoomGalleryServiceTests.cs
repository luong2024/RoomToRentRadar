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
                return CreateGalleryResponse("room-001", "etag-v1",
                    CreatePhotoDto("p1", "room-001", is360: false, isCover: true, order: 0),
                    CreatePhotoDto("p2", "room-001", is360: true, isCover: false, order: 1));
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

    [Test]
    public async Task GetGalleryAsync_WhenCacheInvalidatedDuringInFlight304_RefetchesUnconditionallyWithoutThrowing()
    {
        var secondRequestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecondRequest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var handler = new AsyncStubHttpMessageHandler(async (request, callCount, _) =>
        {
            if (callCount == 1)
            {
                return CreateGalleryResponse("room-001", "etag-v1",
                    CreatePhotoDto("p1", "room-001", is360: false, isCover: true, order: 0));
            }

            if (callCount == 2)
            {
                Assert.That(request.Headers.IfNoneMatch.ToString(), Is.EqualTo("\"etag-v1\""));
                secondRequestStarted.TrySetResult();
                await releaseSecondRequest.Task;
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            }

            // Unconditional re-fetch must NOT send If-None-Match after invalidation.
            Assert.That(request.Headers.IfNoneMatch, Is.Empty);
            return CreateGalleryResponse("room-001", "etag-v2",
                CreatePhotoDto("p2", "room-001", is360: true, isCover: true, order: 0));
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:49966/") };
        var service = new RoomGalleryService(httpClient);

        await service.GetGalleryAsync("room-001");

        var inFlightTask = service.GetGalleryAsync("room-001");
        await secondRequestStarted.Task;

        service.InvalidateCache("room-001");
        releaseSecondRequest.TrySetResult();

        var refreshed = await inFlightTask;

        Assert.Multiple(() =>
        {
            Assert.That(handler.CallCount, Is.EqualTo(3));
            Assert.That(refreshed.TotalCount, Is.EqualTo(1));
            Assert.That(refreshed.Photos[0].Id, Is.EqualTo("p2"));
        });
    }

    [Test]
    public async Task GetGalleryAsync_WhenConcurrentResponsesArriveOutOfOrder_DoesNotOverwriteNewerCacheEntry()
    {
        var firstRequestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstRequest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? thirdRequestIfNoneMatch = null;

        var handler = new AsyncStubHttpMessageHandler(async (request, callCount, _) =>
        {
            if (callCount == 1)
            {
                firstRequestStarted.TrySetResult();
                await releaseFirstRequest.Task;
                return CreateGalleryResponse("room-001", "etag-old",
                    CreatePhotoDto("p-old", "room-001", is360: false, isCover: true, order: 0));
            }

            if (callCount == 2)
            {
                return CreateGalleryResponse("room-001", "etag-new",
                    CreatePhotoDto("p-new", "room-001", is360: true, isCover: true, order: 0));
            }

            thirdRequestIfNoneMatch = request.Headers.IfNoneMatch.ToString();
            return new HttpResponseMessage(HttpStatusCode.NotModified);
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:49966/") };
        var service = new RoomGalleryService(httpClient);

        var firstTask = service.GetGalleryAsync("room-001", forceRefresh: true);
        await firstRequestStarted.Task;

        // Second request starts after first and completes first with etag-new.
        var secondResult = await service.GetGalleryAsync("room-001", forceRefresh: true);
        Assert.That(secondResult.Photos[0].Id, Is.EqualTo("p-new"));

        // Now let the older first request finish; it must NOT overwrite etag-new in cache.
        releaseFirstRequest.TrySetResult();
        await firstTask;

        var thirdResult = await service.GetGalleryAsync("room-001");

        Assert.Multiple(() =>
        {
            Assert.That(thirdRequestIfNoneMatch, Is.EqualTo("\"etag-new\""));
            Assert.That(thirdResult.Photos[0].Id, Is.EqualTo("p-new"));
        });
    }

    [Test]
    public async Task GetGalleryAsync_WhenOlder200CompletesAfterNewer404_DoesNotRepopulateDeletedCache()
    {
        var firstRequestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstRequest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? thirdRequestIfNoneMatch = null;

        var handler = new AsyncStubHttpMessageHandler(async (request, callCount, _) =>
        {
            if (callCount == 1)
            {
                firstRequestStarted.TrySetResult();
                await releaseFirstRequest.Task;
                return CreateGalleryResponse("room-001", "etag-stale",
                    CreatePhotoDto("p-stale", "room-001", is360: false, isCover: true, order: 0));
            }

            if (callCount == 2)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            thirdRequestIfNoneMatch = request.Headers.IfNoneMatch.ToString();
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:49966/") };
        var service = new RoomGalleryService(httpClient);

        var firstTask = service.GetGalleryAsync("room-001", forceRefresh: true);
        await firstRequestStarted.Task;

        // Newer request B receives 404 and clears cache.
        var secondResult = await service.GetGalleryAsync("room-001", forceRefresh: true);
        Assert.That(secondResult.HasPhotos, Is.False);

        // Older request A finishes later with 200; it must NOT repopulate cache.
        releaseFirstRequest.TrySetResult();
        await firstTask;

        await service.GetGalleryAsync("room-001");

        Assert.That(thirdRequestIfNoneMatch, Is.Empty);
    }

    [Test]
    public void GetGalleryAsync_WhenServerReturnsRepeated304_CapsRetryAtOneAndThrowsHttpRequestException()
    {
        var handler = new StubHttpMessageHandler((_, _) => new HttpResponseMessage(HttpStatusCode.NotModified));
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:49966/") };
        var service = new RoomGalleryService(httpClient);

        var ex = Assert.ThrowsAsync<HttpRequestException>(() => service.GetGalleryAsync("room-001"));

        Assert.Multiple(() =>
        {
            Assert.That(ex?.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
            Assert.That(handler.CallCount, Is.EqualTo(2));
        });
    }

    private static RoomPhotoApiDto CreatePhotoDto(string id, string roomId, bool is360, bool isCover, int order) =>
        new()
        {
            Id = id,
            RoomId = roomId,
            Url = $"https://cdn.test/{id}.jpg",
            ThumbnailUrl = $"https://cdn.test/{id}_thumb.jpg",
            Is360 = is360,
            IsCover = isCover,
            DisplayOrder = order
        };

    private static HttpResponseMessage CreateGalleryResponse(string roomId, string etag, params RoomPhotoApiDto[] photos)
    {
        var dto = new RoomGalleryApiDto
        {
            RoomId = roomId,
            TotalCount = photos.Length,
            HasPhotos = photos.Length > 0,
            Has360Photos = photos.Any(p => p.Is360),
            Photos = photos.ToList()
        };

        var ok = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(dto), Encoding.UTF8, "application/json")
        };
        ok.Headers.ETag = new EntityTagHeaderValue($"\"{etag}\"");
        return ok;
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

    private sealed class AsyncStubHttpMessageHandler(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        private int _callCount;
        public int CallCount => Volatile.Read(ref _callCount);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var count = Interlocked.Increment(ref _callCount);
            return responder(request, count, cancellationToken);
        }
    }
}
