using System.Net;
using System.Text;
using Moq;
using NUnit.Framework;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class LandlordListingManagementServiceTests
{
    private Mock<IApiClient> _mockApiClient = null!;
    private Mock<IMultipartPutApiClient> _mockPutClient = null!;
    private LandlordListingManagementService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _mockApiClient = new Mock<IApiClient>();
        _mockPutClient = new Mock<IMultipartPutApiClient>();
        _service = new LandlordListingManagementService(_mockApiClient.Object, _mockPutClient.Object);
    }

    [Test]
    public async Task GetMyListingsAsync_ReturnsListFromApi()
    {
        var expected = new List<LandlordListingSummaryModel>
        {
            new("id-1", "Room 1", "10 Street", 2_500_000m, 0m, 20, "BoardingRoom", "Pending", "PendingReview", false, false, "thumb.jpg", 3, DateTime.UtcNow, null, null, null)
        };
        _mockApiClient
            .Setup(c => c.GetAsync<List<LandlordListingSummaryModel>>("api/v1/landlord/listings", It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var actual = await _service.GetMyListingsAsync();

        Assert.That(actual, Has.Count.EqualTo(1));
        Assert.That(actual[0].ListingId, Is.EqualTo("id-1"));
        Assert.That(actual[0].StatusDisplayText, Is.EqualTo("Pending Review / Hidden"));
    }

    [Test]
    public async Task GetListingDetailAsync_CallsDetailEndpoint()
    {
        var expected = new LandlordListingDetailModel(
            "id-1", "Room 1", "10 Street", 2_500_000m, 500_000m, 20, "BoardingRoom", "Desc",
            "Pending", "PendingReview", false, false, ["https://img/1.jpg"], DateTime.UtcNow, null, 21.5, 105.8);
        _mockApiClient
            .Setup(c => c.GetAsync<LandlordListingDetailModel>("api/v1/landlord/listings/id-1/detail", It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var actual = await _service.GetListingDetailAsync(" id-1 ");

        Assert.That(actual, Is.Not.Null);
        Assert.That(actual!.Location, Is.EqualTo(new GeoCoordinate(21.5, 105.8)));
    }

    [Test]
    public async Task UpdateListingAsync_InvalidLocation_ReturnsLocationErrorWithoutCallingApi()
    {
        var request = new UpdateListingRequest(
            "id-1", "Valid title 123", "10 Street", 2_000_000m, 0m, 20, "BoardingRoom", null,
            ["https://img/1.jpg", "https://img/2.jpg", "https://img/3.jpg"], [],
            new GeoCoordinate(95, 105));

        var result = await _service.UpdateListingAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.HasLocationError, Is.True);
        });
        _mockPutClient.VerifyNoOtherCalls();
    }

    [Test]
    public async Task UpdateListingAsync_RetainedAndNewPhotos_SendsPutMultipartAndReturnsPersistedResult()
    {
        List<string?>? partNames = null;
        _mockPutClient
            .Setup(c => c.PutMultipartAsync<LandlordListingManagementService.UpdateListingApiResponse>(
                "api/v1/landlord/listings/id-1",
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, MultipartFormDataContent, CancellationToken>((_, content, _) =>
                partNames = content.Select(p => p.Headers.ContentDisposition?.Name?.Trim('"')).ToList())
            .ReturnsAsync(new LandlordListingManagementService.UpdateListingApiResponse
            {
                ListingId = "id-1",
                ImageUrls = ["https://img/1.jpg", "https://img/2.jpg", "https://img/new.jpg"],
                Latitude = 21.585,
                Longitude = 105.807
            });

        var newPhoto = new ListingPhotoItem
        {
            FilePath = "new.jpg",
            FileName = "new.jpg",
            FileSizeBytes = 3,
            ContentType = "image/jpeg",
            ContentBytes = [1, 2, 3]
        };
        var request = new UpdateListingRequest(
            "id-1", "Updated room title", "10 Street", 2_500_000m, 1_000_000m, 22, "BoardingRoom", "Updated desc",
            ["https://img/1.jpg", "https://img/2.jpg"], [newPhoto], new GeoCoordinate(21.585, 105.807));

        var result = await _service.UpdateListingAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.ListingId, Is.EqualTo("id-1"));
            Assert.That(result.UpdatedImageUrls, Has.Count.EqualTo(3));
            Assert.That(result.PersistedLocation, Is.EqualTo(new GeoCoordinate(21.585, 105.807)));
            Assert.That(partNames, Is.Not.Null);
            Assert.That(partNames!.Count(n => n == "imageUrlsToRetain"), Is.EqualTo(2));
            Assert.That(partNames!.Count(n => n == "photos"), Is.EqualTo(1));
            Assert.That(partNames, Does.Not.Contain("replaceGallery"));
        });
    }

    [Test]
    public async Task UpdateListingAsync_ConflictResponse_SetsConflictFlag()
    {
        _mockPutClient
            .Setup(c => c.PutMultipartAsync<LandlordListingManagementService.UpdateListingApiResponse>(
                It.IsAny<string>(),
                It.IsAny<MultipartFormDataContent>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Conflict", null, HttpStatusCode.Conflict));

        var request = new UpdateListingRequest(
            "id-1", "Updated room title", "10 Street", 2_500_000m, 0m, 22, "BoardingRoom", null,
            ["https://img/1.jpg", "https://img/2.jpg", "https://img/3.jpg"], []);

        var result = await _service.UpdateListingAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.HasConflictError, Is.True);
        });
    }

    [Test]
    public async Task UnpublishListingAsync_PostsToUnpublishEndpointAndMapsErrors()
    {
        _mockApiClient
            .Setup(c => c.PostAsync("api/v1/landlord/listings/id-1/unpublish", It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var okResult = await _service.UnpublishListingAsync("id-1");
        Assert.That(okResult.IsSuccess, Is.True);

        _mockApiClient
            .Setup(c => c.PostAsync("api/v1/landlord/listings/id-2/unpublish", It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Not Found", null, HttpStatusCode.NotFound));

        var notFoundResult = await _service.UnpublishListingAsync("id-2");
        Assert.That(notFoundResult.IsSuccess, Is.False);
    }

    [Test]
    public async Task UnpublishListingAsync_WithRealApiClientAndHttp204NoContent_ReturnsSuccess()
    {
        HttpMethod? seenMethod = null;
        string? seenPath = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            seenMethod = req.Method;
            seenPath = req.RequestUri?.PathAndQuery;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var realApiClient = new ApiClient(httpClient);
        var service = new LandlordListingManagementService(realApiClient, realApiClient);

        var result = await service.UnpublishListingAsync("listing-204");
        var generic204 = await realApiClient.PostAsync<object, object>("api/v1/landlord/listings/listing-204/unpublish", new { });

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.ListingId, Is.EqualTo("listing-204"));
            Assert.That(seenMethod, Is.EqualTo(HttpMethod.Post));
            Assert.That(seenPath, Is.EqualTo("/api/v1/landlord/listings/listing-204/unpublish"));
            Assert.That(generic204, Is.Null);
        });
    }

    [Test]
    public async Task ApiClient_PutMultipartAsync_SendsPutAndExtractsValidationFields()
    {
        HttpMethod? seenMethod = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            seenMethod = req.Method;
            var json = """{"errors":{"latitude":["Invalid coordinate"]}}""";
            return new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/problem+json")
            };
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var apiClient = new ApiClient(httpClient);
        using var multipart = new MultipartFormDataContent();
        multipart.Add(new StringContent("Title"), "title");

        var ex = Assert.ThrowsAsync<ApiValidationException>(() =>
            apiClient.PutMultipartAsync<LandlordListingManagementService.UpdateListingApiResponse>("api/v1/landlord/listings/id-1", multipart));

        Assert.Multiple(() =>
        {
            Assert.That(seenMethod, Is.EqualTo(HttpMethod.Put));
            Assert.That(ex!.Fields, Does.Contain("latitude"));
        });
    }

    [Test]
    public async Task GetListingDetailAsync_DeserializesIsCoverImageFromBackendContractJson()
    {
        const string backendJson = """
        {
            "listingId": "room-cover-1",
            "title": "Cover Test Room",
            "address": "12 Z115 Street",
            "monthlyRentVnd": 2500000,
            "depositVnd": 1000000,
            "areaM2": 22,
            "roomType": "BoardingRoom",
            "description": "Nice room",
            "status": "Available",
            "moderationState": "Published",
            "isVerified": false,
            "isPubliclyVisible": true,
            "imageUrls": ["https://cdn.test/1.jpg", "https://cdn.test/2.jpg"],
            "createdAtUtc": "2026-04-01T00:00:00Z",
            "coverImageId": "img-2",
            "images": [
                { "id": "img-1", "url": "https://cdn.test/1.jpg", "thumbnailUrl": "https://cdn.test/t1.jpg", "imageType": "Standard", "is360": false, "isCoverImage": false, "displayOrder": 0 },
                { "id": "img-2", "url": "https://cdn.test/2.jpg", "thumbnailUrl": "https://cdn.test/t2.jpg", "imageType": "Standard", "is360": false, "isCoverImage": true, "displayOrder": 1 }
            ]
        }
        """;

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(backendJson, Encoding.UTF8, "application/json")
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var realApiClient = new ApiClient(httpClient);
        var service = new LandlordListingManagementService(realApiClient, realApiClient);

        var detail = await service.GetListingDetailAsync("room-cover-1");

        Assert.Multiple(() =>
        {
            Assert.That(detail, Is.Not.Null);
            Assert.That(detail!.Images, Has.Count.EqualTo(2));
            Assert.That(detail.Images![0].IsCover, Is.False);
            Assert.That(detail.Images[1].IsCover, Is.True);
        });
    }

    [Test]
    public async Task PublishListingAsync_WhenBackendReturnsValidationProblemDetails_ReturnsValidationErrorFields()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                """{"errors":{"photos":["At least 3 standard photos are required."],"coordinates":["Valid coordinates are required."]}}""",
                Encoding.UTF8,
                "application/problem+json")
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var realApiClient = new ApiClient(httpClient);
        var service = new LandlordListingManagementService(realApiClient, realApiClient);

        var result = await service.PublishListingAsync("room-pub-400");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.HasLocationError, Is.True);
            Assert.That(result.ValidationErrorFields, Is.Not.Null);
            Assert.That(result.ValidationErrorFields, Does.Contain("photos"));
            Assert.That(result.ValidationErrorFields, Does.Contain("coordinates"));
        });
    }

    [Test]
    public async Task GetMyListingsAsync_DeserializesAuthoritativeCanPublishFromBackendSummaryJson()
    {
        const string backendJson = """
        [
          {
            "listingId": "pending-admin-1",
            "title": "Resubmitted Rejected Listing",
            "address": "10 Z115 Street",
            "monthlyRentVnd": 2500000,
            "depositVnd": 1000000,
            "areaM2": 22,
            "roomType": "BoardingRoom",
            "status": "Pending",
            "moderationState": "PendingReview",
            "isVerified": false,
            "isPubliclyVisible": false,
            "canPublish": false,
            "thumbnailUrl": "https://cdn.test/1.jpg",
            "photoCount": 3,
            "createdAtUtc": "2026-04-01T00:00:00Z"
          },
          {
            "listingId": "unpublished-1",
            "title": "Hidden By Owner Listing",
            "address": "12 Z115 Street",
            "monthlyRentVnd": 2500000,
            "depositVnd": 1000000,
            "areaM2": 22,
            "roomType": "BoardingRoom",
            "status": "Pending",
            "moderationState": "Unpublished",
            "isVerified": false,
            "isPubliclyVisible": false,
            "canPublish": true,
            "thumbnailUrl": "https://cdn.test/2.jpg",
            "photoCount": 3,
            "createdAtUtc": "2026-04-01T00:00:00Z"
          }
        ]
        """;

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(backendJson, Encoding.UTF8, "application/json")
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var realApiClient = new ApiClient(httpClient);
        var service = new LandlordListingManagementService(realApiClient, realApiClient);

        var items = await service.GetMyListingsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(items, Has.Count.EqualTo(2));
            Assert.That(items[0].ModerationState, Is.EqualTo("PendingReview"));
            Assert.That(items[0].CanPublish, Is.False);
            Assert.That(items[1].ModerationState, Is.EqualTo("Unpublished"));
            Assert.That(items[1].CanPublish, Is.True);
        });
    }

    [Test]
    public async Task PublishListingAsync_WhenBackendReturns409Conflict_ReturnsAccurateAdminApprovalOrStateConflictMessage()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent(
                """{"title":"Invalid Moderation Transition","detail":"Rejected listings require administrator approval."}""",
                Encoding.UTF8,
                "application/problem+json")
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var realApiClient = new ApiClient(httpClient);
        var service = new LandlordListingManagementService(realApiClient, realApiClient);

        var result = await service.PublishListingAsync("pending-admin-1");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.HasConflictError, Is.True);
            Assert.That(result.ErrorMessage, Does.Contain("administrator approval"));
        });
    }

    [Test]
    public async Task PublishListingAsync_WhenBackendReturns409ForRemovedListing_MapsToConflictFailureWithRefreshGuidance()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent(
                """{"title":"Invalid Moderation Transition","detail":"Removed listings cannot be published by the landlord."}""",
                Encoding.UTF8,
                "application/problem+json")
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var realApiClient = new ApiClient(httpClient);
        var service = new LandlordListingManagementService(realApiClient, realApiClient);

        var result = await service.PublishListingAsync("removed-listing-1");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.HasConflictError, Is.True);
            Assert.That(result.ErrorMessage, Does.Contain("cannot be published"));
            Assert.That(result.ErrorMessage, Does.Contain("Refresh My Listings"));
        });
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
