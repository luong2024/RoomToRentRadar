using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>
/// T08.7 / US08 — <c>HttpMyListingGateway</c> contract &amp; DI pipeline tests (UC-30..UC-33,
/// BR-AUTH-03, BR-LST-01..07, BR-MED-01..05, ADR-003, ADR-008, ADR-012).
/// </summary>
[TestFixture]
public class HttpMyListingGatewayTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc);
    private static readonly Uri ApiBase = new("http://10.0.2.2:5000");

    private static (HttpMyListingGateway Gateway, StubHttpMessageHandler Stub, HttpClient Client) Create(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var stub = new StubHttpMessageHandler(responder);
        var client = new HttpClient(stub) { BaseAddress = ApiBase };
        return (new HttpMyListingGateway(client), stub, client);
    }

    // ----------------------------------------------------------------- uploadPhoto & deletePhoto

    [Test]
    public async Task UploadPhotoAsync_StandardJpeg_PostsMultipartAndRewritesUrls()
    {
        var payload = new PhotoUploadDto(
            "photo-1",
            PhotoKind.Standard,
            "http://localhost:5000/media/rooms/photo-1/thumb.jpg",
            "http://localhost:5000/media/rooms/photo-1/medium.jpg",
            1280,
            720,
            12_345);
        var (gateway, stub, client) = Create(_ => Json(payload, HttpStatusCode.Created));
        using var _ = client;
        var bytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 };
        using var stream = new MemoryStream(bytes);

        var result = await gateway.UploadPhotoAsync(stream, "room-cover.jpg", "image/jpeg", PhotoKind.Standard);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/landlord/photos"));
            Assert.That(recorded.ContentType, Does.StartWith("multipart/form-data;"));
            Assert.That(recorded.BodyAsString, Does.Contain("name=file"));
            Assert.That(recorded.BodyAsString, Does.Contain("filename=room-cover.jpg"));
            Assert.That(recorded.BodyAsString, Does.Contain("Content-Type: image/jpeg"));
            Assert.That(recorded.BodyAsString, Does.Contain("name=kind"));
            Assert.That(recorded.BodyAsString, Does.Contain("Standard"));
            Assert.That(ContainsBytes(recorded.Body!, bytes), Is.True, "Uploaded multipart body must contain exact file bytes.");
            Assert.That(result.Id, Is.EqualTo("photo-1"));
            Assert.That(result.Kind, Is.EqualTo(PhotoKind.Standard));
            Assert.That(result.ThumbUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-1/thumb.jpg"));
            Assert.That(result.MediumUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-1/medium.jpg"));
        });
    }

    [Test]
    public async Task UploadPhotoAsync_PanoramaWithDirectoryPath_StripsPathAndSendsPanoramaKind()
    {
        var payload = new PhotoUploadDto(
            "pano-1",
            PhotoKind.Panorama,
            "http://localhost:5000/media/rooms/pano-1/thumb.jpg",
            "http://localhost:5000/media/rooms/pano-1/medium.jpg",
            2000,
            1000,
            45_000);
        var (gateway, stub, client) = Create(_ => Json(payload, HttpStatusCode.Created));
        using var _ = client;
        using var stream = new MemoryStream([0x89, 0x50, 0x4E, 0x47]);

        await gateway.UploadPhotoAsync(stream, "/storage/emulated/0/DCIM/pano 360.png", "image/png", PhotoKind.Panorama);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.BodyAsString, Does.Not.Contain("storage/emulated"));
            Assert.That(recorded.BodyAsString, Does.Contain("pano 360.png"));
            Assert.That(recorded.BodyAsString, Does.Contain("Content-Type: image/png"));
            Assert.That(recorded.BodyAsString, Does.Contain("Panorama"));
        });
    }

    [Test]
    public async Task UploadPhotoAsync_LeavesCallerStreamOpen()
    {
        var payload = new PhotoUploadDto(
            "photo-1",
            PhotoKind.Standard,
            "http://localhost:5000/media/rooms/photo-1/thumb.jpg",
            "http://localhost:5000/media/rooms/photo-1/medium.jpg",
            800,
            600,
            4096);
        var (gateway, _, client) = Create(_ => Json(payload, HttpStatusCode.Created));
        using var _ = client;
        using var stream = new MemoryStream([1, 2, 3, 4]);

        await gateway.UploadPhotoAsync(stream, "photo.jpg", "image/jpeg", PhotoKind.Standard);

        Assert.That(stream.CanRead, Is.True, "UploadPhotoAsync must not dispose the caller-owned stream.");
    }

    [Test]
    public async Task UploadPhotoAsync_NullStream_ThrowsArgumentNullWithoutNetworkCall()
    {
        var (gateway, stub, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.Created));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.UploadPhotoAsync(null!, "photo.jpg", "image/jpeg", PhotoKind.Standard),
            Throws.TypeOf<ArgumentNullException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("/")]
    [TestCase("folder/")]
    public async Task UploadPhotoAsync_InvalidFileName_ThrowsArgumentExceptionWithoutNetworkCall(string? fileName)
    {
        var (gateway, stub, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.Created));
        using var _ = client;
        using var stream = new MemoryStream([1, 2, 3]);

        await Assert.ThatAsync(
            async () => await gateway.UploadPhotoAsync(stream, fileName!, "image/jpeg", PhotoKind.Standard),
            Throws.InstanceOf<ArgumentException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("not-a-valid-mime")]
    [TestCase("image/jpeg; invalid==")]
    public async Task UploadPhotoAsync_InvalidContentType_ThrowsArgumentExceptionWithoutNetworkCall(string? contentType)
    {
        var (gateway, stub, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.Created));
        using var _ = client;
        using var stream = new MemoryStream([1, 2, 3]);

        await Assert.ThatAsync(
            async () => await gateway.UploadPhotoAsync(stream, "photo.jpg", contentType!, PhotoKind.Standard),
            Throws.InstanceOf<ArgumentException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    [Test]
    public async Task UploadPhotoAsync_UndefinedPhotoKind_ThrowsArgumentOutOfRangeWithoutNetworkCall()
    {
        var (gateway, stub, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.Created));
        using var _ = client;
        using var stream = new MemoryStream([1, 2, 3]);

        await Assert.ThatAsync(
            async () => await gateway.UploadPhotoAsync(stream, "photo.jpg", "image/jpeg", (PhotoKind)999),
            Throws.TypeOf<ArgumentOutOfRangeException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    [Test]
    public async Task DeletePhotoAsync_EscapesPhotoIdAndSendsDelete()
    {
        var (gateway, stub, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        using var _ = client;

        await gateway.DeletePhotoAsync("photo/with space");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Delete));
            Assert.That(recorded.Uri.AbsolutePath, Is.EqualTo("/api/landlord/photos/photo%2Fwith%20space"));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task DeletePhotoAsync_InvalidPhotoId_ThrowsArgumentExceptionWithoutNetworkCall(string? photoId)
    {
        var (gateway, stub, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.DeletePhotoAsync(photoId!),
            Throws.InstanceOf<ArgumentException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    // ----------------------------------------------------------------- listMyListings & getMyListing

    [Test]
    public async Task ListMyListingsAsync_DefaultParams_OmitsStatusRewritesCoversAndReadsCountsByStatus()
    {
        var payload = new PagedMyListings(
            [
                Summary("room-1", "http://localhost:5000/media/rooms/cover-1.jpg"),
                Summary("room-2", null)
            ],
            TotalCount: 2,
            PageNumber: 1,
            PageSize: 20,
            CountsByStatus: new Dictionary<ListingStatus, int>
            {
                [ListingStatus.PendingReview] = 1,
                [ListingStatus.Available] = 1,
                [ListingStatus.Rented] = 0,
                [ListingStatus.Unpublished] = 0,
                [ListingStatus.Rejected] = 0,
                [ListingStatus.Suspended] = 0
            });
        var (gateway, stub, client) = Create(_ => Json(payload));
        using var _ = client;

        var result = await gateway.ListMyListingsAsync();

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/landlord/rooms?pageNumber=1&pageSize=20"));
            Assert.That(result.TotalCount, Is.EqualTo(2));
            Assert.That(result.Items[0].CoverThumbUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/cover-1.jpg"));
            Assert.That(result.Items[1].CoverThumbUrl, Is.Null);
            Assert.That(result.CountsByStatus[ListingStatus.PendingReview], Is.EqualTo(1));
            Assert.That(result.CountsByStatus[ListingStatus.Available], Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ListMyListingsAsync_WithStatusAndPaging_BuildsQueryParameters()
    {
        var payload = new PagedMyListings([], 0, 2, 10, new Dictionary<ListingStatus, int>());
        var (gateway, stub, client) = Create(_ => Json(payload));
        using var _ = client;

        await gateway.ListMyListingsAsync(ListingStatus.PendingReview, pageNumber: 2, pageSize: 10);

        Assert.That(stub.Requests.Single().Uri.PathAndQuery,
            Is.EqualTo("/api/landlord/rooms?status=PendingReview&pageNumber=2&pageSize=10"));
    }

    [Test]
    public async Task ListMyListingsAsync_UndefinedStatus_ThrowsArgumentOutOfRangeWithoutNetworkCall()
    {
        var (gateway, stub, client) = Create(_ => Json(new PagedMyListings([], 0, 1, 20, new Dictionary<ListingStatus, int>())));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.ListMyListingsAsync((ListingStatus)999),
            Throws.TypeOf<ArgumentOutOfRangeException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    [Test]
    public async Task GetMyListingAsync_EscapesRoomIdAndRewritesAllPhotoUrls()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail(version: 3)));
        using var _ = client;

        var result = await gateway.GetMyListingAsync("room/with space");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.AbsolutePath, Is.EqualTo("/api/landlord/rooms/room%2Fwith%20space"));
            Assert.That(result.Id, Is.EqualTo("room-1"));
            Assert.That(result.Version, Is.EqualTo(3));
            Assert.That(result.Photos.Single().ThumbUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-1-thumb.jpg"));
            Assert.That(result.Photos.Single().MediumUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-1-medium.jpg"));
            Assert.That(result.Photos.Single().OriginalUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-1-original.jpg"));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task GetMyListingAsync_InvalidRoomId_ThrowsArgumentExceptionWithoutNetworkCall(string? roomId)
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail()));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.GetMyListingAsync(roomId!),
            Throws.InstanceOf<ArgumentException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    // ----------------------------------------------------------------- createListing & updateListing

    [Test]
    public async Task CreateListingAsync_PostsCamelCaseJsonAndRewritesPhotos()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail(version: 1), HttpStatusCode.Created));
        using var _ = client;

        var result = await gateway.CreateListingAsync(SampleListing());

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/landlord/rooms"));
            Assert.That(result.Status, Is.EqualTo(ListingStatus.PendingReview));
            Assert.That(result.Version, Is.EqualTo(1));
            Assert.That(result.Photos.Single().ThumbUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-1-thumb.jpg"));
        });

        using var body = JsonDocument.Parse(recorded.BodyAsString!);
        Assert.Multiple(() =>
        {
            Assert.That(body.RootElement.GetProperty("title").GetString(), Is.EqualTo("Phong tro sinh vien 01"));
            Assert.That(body.RootElement.GetProperty("roomType").GetString(), Is.EqualTo("BoardingRoom"));
            Assert.That(body.RootElement.GetProperty("furnishing").GetString(), Is.EqualTo("Basic"));
            Assert.That(body.RootElement.GetProperty("monthlyRentVnd").GetInt64(), Is.EqualTo(1_800_000));
            Assert.That(
                body.RootElement.GetProperty("photoIds").EnumerateArray().Select(item => item.GetString()),
                Is.EqualTo(new[] { "photo-1", "photo-2", "photo-3" }));
        });
    }

    [Test]
    public async Task CreateListingAsync_NullRequest_ThrowsArgumentNullWithoutNetworkCall()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail(), HttpStatusCode.Created));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.CreateListingAsync(null!),
            Throws.TypeOf<ArgumentNullException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    [Test]
    public async Task UpdateListingAsync_PutsStrongIfMatchAndCamelCaseJsonAndRewritesPhotos()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail(version: 8)));
        using var _ = client;

        var result = await gateway.UpdateListingAsync("room/1", SampleListing(), expectedVersion: 7);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Put));
            Assert.That(recorded.Uri.AbsolutePath, Is.EqualTo("/api/landlord/rooms/room%2F1"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"7\""));
            Assert.That(result.Version, Is.EqualTo(8));
            Assert.That(result.Photos.Single().OriginalUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-1-original.jpg"));
        });

        using var body = JsonDocument.Parse(recorded.BodyAsString!);
        Assert.That(body.RootElement.GetProperty("title").GetString(), Is.EqualTo("Phong tro sinh vien 01"));
    }

    [Test]
    public async Task UpdateListingAsync_NullRequest_ThrowsArgumentNullWithoutNetworkCall()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail()));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.UpdateListingAsync("room-1", null!, expectedVersion: 1),
            Throws.TypeOf<ArgumentNullException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    [TestCase(0)]
    [TestCase(-4)]
    public async Task UpdateListingAsync_NonPositiveExpectedVersion_ThrowsArgumentOutOfRangeWithoutNetworkCall(long expectedVersion)
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail()));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.UpdateListingAsync("room-1", SampleListing(), expectedVersion),
            Throws.TypeOf<ArgumentOutOfRangeException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    // ----------------------------------------------------------------- 5 lifecycle transitions

    [TestCase("mark-rented", ListingStatus.Rented)]
    [TestCase("mark-available", ListingStatus.Available)]
    [TestCase("unpublish", ListingStatus.Unpublished)]
    [TestCase("republish", ListingStatus.Available)]
    [TestCase("resubmit", ListingStatus.PendingReview)]
    public async Task Transition_PostsWithoutBodyAndStrongIfMatchAndRewritesPhotos(string action, ListingStatus expectedStatus)
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail(version: 6, status: expectedStatus)));
        using var _ = client;

        var result = await InvokeTransitionAsync(gateway, action, "room/with space", expectedVersion: 5);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Uri.AbsolutePath, Is.EqualTo($"/api/landlord/rooms/room%2Fwith%20space/{action}"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"5\""));
            Assert.That(recorded.Body, Is.Null, $"Transition '{action}' must not send a request body.");
            Assert.That(result.Status, Is.EqualTo(expectedStatus));
            Assert.That(result.Version, Is.EqualTo(6));
            Assert.That(result.Photos.Single().ThumbUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-1-thumb.jpg"));
        });
    }

    [TestCase("mark-rented")]
    [TestCase("mark-available")]
    [TestCase("unpublish")]
    [TestCase("republish")]
    [TestCase("resubmit")]
    public async Task Transition_InvalidRoomIdOrVersion_ThrowsWithoutNetworkCall(string action)
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail()));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await InvokeTransitionAsync(gateway, action, "   ", expectedVersion: 1),
            Throws.InstanceOf<ArgumentException>());
        await Assert.ThatAsync(
            async () => await InvokeTransitionAsync(gateway, action, "room-1", expectedVersion: 0),
            Throws.TypeOf<ArgumentOutOfRangeException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    // ----------------------------------------------------------------- error mapping & retained stubs

    [TestCase(HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed)]
    [TestCase(HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized)]
    [TestCase(HttpStatusCode.Forbidden, ProblemCodes.LandlordNotApproved)]
    [TestCase(HttpStatusCode.NotFound, ProblemCodes.RoomNotFound)]
    [TestCase(HttpStatusCode.Conflict, ProblemCodes.InvalidStateTransition)]
    [TestCase(HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch)]
    [TestCase(HttpStatusCode.RequestEntityTooLarge, ProblemCodes.FileTooLarge)]
    [TestCase(HttpStatusCode.UnsupportedMediaType, ProblemCodes.UnsupportedMediaType)]
    [TestCase(HttpStatusCode.PreconditionRequired, ProblemCodes.IfMatchRequired)]
    [TestCase(HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited)]
    public async Task ProblemResponse_ThrowsApiExceptionWithStatusAndErrorCode(HttpStatusCode status, string errorCode)
    {
        var (gateway, _, client) = Create(_ => Problem(status, errorCode));
        using var __ = client;

        await Assert.ThatAsync(
            async () => await gateway.UnpublishListingAsync("room-1", expectedVersion: 1),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(status)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(errorCode));
    }

    [Test]
    public async Task CreateListingAsync_ValidationProblem_PopulatesValidationErrors()
    {
        const string body = """
            {
              "title": "Validation Failed",
              "status": 400,
              "errorCode": "VALIDATION_FAILED",
              "errors": {
                "title": ["Title must be between 10 and 100 characters."],
                "photoIds": ["At least 3 standard photos are required."]
              }
            }
            """;
        var (gateway, _, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/problem+json")
        });
        using var __ = client;

        var ex = Assert.ThrowsAsync<ApiException>(async () => await gateway.CreateListingAsync(SampleListing()));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(ex.ValidationErrors, Is.Not.Null);
            Assert.That(ex.ValidationErrors!["title"], Is.EqualTo(new[] { "Title must be between 10 and 100 characters." }));
            Assert.That(ex.ValidationErrors["photoIds"], Is.EqualTo(new[] { "At least 3 standard photos are required." }));
        });
    }

    [Test]
    public async Task UpdateHouseRulesAsync_SendsPutRequestAndDeserializesNewVersion()
    {
        var expected = new HouseRulesDto(
            "22:00", "06:00", "23:30",
            GuestPolicy.DaytimeOnly, "Daytime only",
            CookingPolicy.SharedKitchenOnly,
            ParkingAvailable: true, "Ground floor",
            PetsAllowed: false, SmokingAllowed: false,
            OtherRules: "Keep quiet",
            VersionNumber: 2,
            UpdatedAtUtc: FixedNow);

        var (gateway, stub, client) = Create(_ => Json(expected));
        using var _ = client;

        var request = new UpdateHouseRulesRequest(
            "22:00", "06:00", "23:30",
            GuestPolicy.DaytimeOnly, "Daytime only",
            CookingPolicy.SharedKitchenOnly,
            ParkingAvailable: true, "Ground floor",
            PetsAllowed: false, SmokingAllowed: false,
            OtherRules: "Keep quiet");

        var actual = await gateway.UpdateHouseRulesAsync("room-1", request);

        Assert.Multiple(() =>
        {
            Assert.That(actual, Is.EqualTo(expected));
            Assert.That(stub.Requests, Has.Count.EqualTo(1));
            Assert.That(stub.Requests[0].Method, Is.EqualTo(HttpMethod.Put));
            Assert.That(stub.Requests[0].Uri.PathAndQuery, Is.EqualTo("/api/landlord/rooms/room-1/house-rules"));
            Assert.That(stub.Requests[0].BodyAsString, Does.Contain("\"guestPolicy\":\"DaytimeOnly\""));
            Assert.That(stub.Requests[0].BodyAsString, Does.Contain("\"cookingPolicy\":\"SharedKitchenOnly\""));
        });
    }

    [Test]
    public async Task ListHouseRulesVersionsAsync_SendsGetRequestAndReturnsVersionsNewestFirst()
    {
        IReadOnlyList<HouseRulesDto> expected =
        [
            new HouseRulesDto(
                null, null, null,
                GuestPolicy.NotAllowed, null,
                CookingPolicy.NotAllowed,
                ParkingAvailable: false, null,
                PetsAllowed: false, SmokingAllowed: false, "v2",
                VersionNumber: 2, UpdatedAtUtc: FixedNow),
            new HouseRulesDto(
                null, null, null,
                GuestPolicy.Allowed, null,
                CookingPolicy.Allowed,
                ParkingAvailable: true, null,
                PetsAllowed: false, SmokingAllowed: false, "v1",
                VersionNumber: 1, UpdatedAtUtc: FixedNow.AddDays(-1))
        ];

        var (gateway, stub, client) = Create(_ => Json(expected));
        using var _ = client;

        var actual = await gateway.ListHouseRulesVersionsAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(actual, Has.Count.EqualTo(2));
            Assert.That(actual[0].VersionNumber, Is.EqualTo(2));
            Assert.That(actual[1].VersionNumber, Is.EqualTo(1));
            Assert.That(stub.Requests, Has.Count.EqualTo(1));
            Assert.That(stub.Requests[0].Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(stub.Requests[0].Uri.PathAndQuery, Is.EqualTo("/api/landlord/rooms/room-1/house-rules/versions"));
        });
    }

    [Test]
    public async Task UpdateHouseRulesAsync_Server404_ThrowsApiException()
    {
        var (gateway, _, client) = Create(_ => Problem(HttpStatusCode.NotFound, "ROOM_NOT_FOUND"));
        using var _ = client;

        var request = new UpdateHouseRulesRequest(
            null, null, null,
            GuestPolicy.Allowed, null,
            CookingPolicy.Allowed,
            ParkingAvailable: true, null,
            PetsAllowed: false, SmokingAllowed: false, null);

        await Assert.ThatAsync(
            async () => await gateway.UpdateHouseRulesAsync("missing-room", request),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.NotFound)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo("ROOM_NOT_FOUND"));
    }

    [Test]
    public async Task ListHouseRulesVersionsAsync_Server404_ThrowsApiException()
    {
        var (gateway, _, client) = Create(_ => Problem(HttpStatusCode.NotFound, "ROOM_NOT_FOUND"));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.ListHouseRulesVersionsAsync("missing-room"),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.NotFound)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo("ROOM_NOT_FOUND"));
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task HouseRulesOperations_BlankRoomId_ThrowsArgumentExceptionWithoutNetworkCall(string blankRoomId)
    {
        var (gateway, stub, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var _ = client;

        var request = new UpdateHouseRulesRequest(
            null, null, null,
            GuestPolicy.Allowed, null,
            CookingPolicy.Allowed,
            ParkingAvailable: true, null,
            PetsAllowed: false, SmokingAllowed: false, null);

        await Assert.ThatAsync(
            async () => await gateway.UpdateHouseRulesAsync(blankRoomId, request),
            Throws.InstanceOf<ArgumentException>());

        await Assert.ThatAsync(
            async () => await gateway.ListHouseRulesVersionsAsync(blankRoomId),
            Throws.InstanceOf<ArgumentException>());

        Assert.That(stub.Requests, Is.Empty);
    }

    // ----------------------------------------------------------------- DI pipeline (token, 401 refresh, network)

    [Test]
    public async Task Pipeline_AttachesBearerTokenFromSessionStore()
    {
        var stub = new StubHttpMessageHandler(_ => Json(SampleDetail()));
        var store = new InMemorySessionStore();
        await store.SaveSessionAsync(Tokens("landlord-access-1", "landlord-refresh-1"));
        using var provider = BuildProvider(stub, store);
        var gateway = provider.GetRequiredService<IMyListingGateway>();

        await gateway.GetMyListingAsync("room-1");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Path, Is.EqualTo("/api/landlord/rooms/room-1"));
            Assert.That(recorded.Authorization, Is.EqualTo("Bearer landlord-access-1"));
        });
    }

    [Test]
    public async Task Pipeline_UnauthorizedOnUpdateListing_RefreshesAndReplaysWithIfMatchAndBody()
    {
        var updateAttempts = 0;
        var stub = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/auth/refresh")
            {
                return Json(Tokens("fresh-access", "fresh-refresh"));
            }

            if (request.RequestUri.AbsolutePath == "/api/landlord/rooms/room-1")
            {
                updateAttempts++;
                return updateAttempts == 1
                    ? Problem(HttpStatusCode.Unauthorized, ProblemCodes.InvalidToken)
                    : Json(SampleDetail(version: 4));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var store = new InMemorySessionStore();
        await store.SaveSessionAsync(Tokens("expired-access", "valid-refresh"));
        using var provider = BuildProvider(stub, store);
        var gateway = provider.GetRequiredService<IMyListingGateway>();

        var updated = await gateway.UpdateListingAsync("room-1", SampleListing(), expectedVersion: 3);

        var putCalls = stub.RequestsForPath("/api/landlord/rooms/room-1");
        Assert.Multiple(() =>
        {
            Assert.That(updated.Version, Is.EqualTo(4));
            Assert.That(putCalls, Has.Count.EqualTo(2));
            Assert.That(putCalls[0].Authorization, Is.EqualTo("Bearer expired-access"));
            Assert.That(putCalls[1].Authorization, Is.EqualTo("Bearer fresh-access"));
            Assert.That(putCalls[1].Headers["If-Match"].Single(), Is.EqualTo("\"3\""));
            Assert.That(putCalls[1].BodyAsString, Is.EqualTo(putCalls[0].BodyAsString));
            Assert.That(stub.CountForPath("/api/auth/refresh"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Pipeline_UnauthorizedOnUploadPhoto_RefreshesAndReplaysMultipartIntact()
    {
        var uploadAttempts = 0;
        var stub = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/auth/refresh")
            {
                return Json(Tokens("fresh-access", "fresh-refresh"));
            }

            if (request.RequestUri.AbsolutePath == "/api/landlord/photos")
            {
                uploadAttempts++;
                return uploadAttempts == 1
                    ? Problem(HttpStatusCode.Unauthorized, ProblemCodes.InvalidToken)
                    : Json(new PhotoUploadDto(
                        "photo-99",
                        PhotoKind.Standard,
                        "http://localhost:5000/media/rooms/photo-99/thumb.jpg",
                        "http://localhost:5000/media/rooms/photo-99/medium.jpg",
                        800,
                        600,
                        1024), HttpStatusCode.Created);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var store = new InMemorySessionStore();
        await store.SaveSessionAsync(Tokens("expired-access", "valid-refresh"));
        using var provider = BuildProvider(stub, store);
        var gateway = provider.GetRequiredService<IMyListingGateway>();
        using var stream = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 0xAA, 0xBB]);

        var uploaded = await gateway.UploadPhotoAsync(stream, "retry.jpg", "image/jpeg", PhotoKind.Standard);

        var uploadCalls = stub.RequestsForPath("/api/landlord/photos");
        Assert.Multiple(() =>
        {
            Assert.That(uploaded.Id, Is.EqualTo("photo-99"));
            Assert.That(uploaded.ThumbUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-99/thumb.jpg"));
            Assert.That(uploadCalls, Has.Count.EqualTo(2));
            Assert.That(uploadCalls[0].Authorization, Is.EqualTo("Bearer expired-access"));
            Assert.That(uploadCalls[1].Authorization, Is.EqualTo("Bearer fresh-access"));
            Assert.That(uploadCalls[1].ContentType, Is.EqualTo(uploadCalls[0].ContentType));
            Assert.That(uploadCalls[1].Body, Is.EqualTo(uploadCalls[0].Body));
            Assert.That(stream.CanRead, Is.True);
        });
    }

    [Test]
    public async Task Pipeline_NetworkDown_ThrowsApiExceptionWithNetworkErrorCode()
    {
        var stub = new StubHttpMessageHandler(_ => throw new HttpRequestException("connection refused"));
        var store = new InMemorySessionStore();
        await store.SaveSessionAsync(Tokens("a1", "r1"));
        using var provider = BuildProvider(stub, store);
        var gateway = provider.GetRequiredService<IMyListingGateway>();

        await Assert.ThatAsync(
            async () => await gateway.ListMyListingsAsync(),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.IsNetworkError)).True
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ApiErrorCodes.NetworkError));
    }

    // ----------------------------------------------------------------- helpers

    private static Task<MyListingDetailDto> InvokeTransitionAsync(
        HttpMyListingGateway gateway,
        string action,
        string roomId,
        long expectedVersion) => action switch
    {
        "mark-rented" => gateway.MarkListingRentedAsync(roomId, expectedVersion),
        "mark-available" => gateway.MarkListingAvailableAsync(roomId, expectedVersion),
        "unpublish" => gateway.UnpublishListingAsync(roomId, expectedVersion),
        "republish" => gateway.RepublishListingAsync(roomId, expectedVersion),
        "resubmit" => gateway.ResubmitListingAsync(roomId, expectedVersion),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
    };

    private static ServiceProvider BuildProvider(StubHttpMessageHandler stub, InMemorySessionStore store)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(store);
        services.ConfigureHttpClientDefaults(builder => builder.ConfigurePrimaryHttpMessageHandler(() => stub));
        services.AddClientAdapters(new ApiOptions { BaseUrl = ApiBase });
        return services.BuildServiceProvider();
    }

    private static AuthTokensDto Tokens(string access, string refresh) => new(
        access,
        refresh,
        DateTime.UtcNow.AddMinutes(30),
        DateTime.UtcNow.AddDays(7),
        new UserProfileDto("landlord-1", "landlord@example.com", "Landlord One", "Landlord", "Local", "0912345678", null, true, FixedNow));

    private static MyListingSummaryDto Summary(string id, string? coverThumbUrl) => new(
        id,
        "Phong tro sinh vien 01",
        ListingStatus.PendingReview,
        StatusReason: null,
        NeedsReReview: false,
        IsVerified: false,
        coverThumbUrl,
        MonthlyRentVnd: 1_800_000,
        LastUpdatedAtUtc: FixedNow,
        CreatedAtUtc: FixedNow);

    private static MyListingDetailDto SampleDetail(long version = 1, ListingStatus status = ListingStatus.PendingReview) => new(
        "room-1",
        status,
        StatusReason: null,
        NeedsReReview: false,
        IsVerified: false,
        IsSafetyVerified: false,
        Version: version,
        Listing: SampleListing(),
        Photos: [Photo("photo-1", 0)],
        HouseRules: null,
        PublishedAtUtc: null,
        LastUpdatedAtUtc: FixedNow,
        CreatedAtUtc: FixedNow);

    private static UpsertListingRequest SampleListing() => new(
        Title: "Phong tro sinh vien 01",
        Description: "Phong sach dep gan ICTU.",
        RoomType: RoomType.BoardingRoom,
        MonthlyRentVnd: 1_800_000,
        DepositVnd: 1_800_000,
        AreaM2: 20.0,
        MaxOccupants: 2,
        Furnishing: Furnishing.Basic,
        AvailableFrom: new DateOnly(2026, 12, 10),
        Address: new AddressDto("So 1 Z115", "Quyet Thang", "TP. Thai Nguyen"),
        Location: new GeoPointDto(21.5851, 105.8066),
        Utilities: new UtilitiesDto(3500, 100_000, WaterPriceUnit.PerPerson, 50_000, 0, null),
        Amenities: [Amenity.Wifi],
        SafetyFeatures: [SafetyFeature.Cctv],
        PhotoIds: ["photo-1", "photo-2", "photo-3"],
        HouseRules: null);

    private static PhotoDto Photo(string id, int sortOrder) => new(
        id,
        PhotoKind.Standard,
        $"http://localhost:5000/media/rooms/{id}-thumb.jpg",
        $"http://localhost:5000/media/rooms/{id}-medium.jpg",
        $"http://localhost:5000/media/rooms/{id}-original.jpg",
        Width: 1280,
        Height: 720,
        SortOrder: sortOrder);

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body, ApiResponseReader.JsonOptions),
                Encoding.UTF8,
                "application/json")
        };

    private static HttpResponseMessage Problem(HttpStatusCode status, string errorCode) =>
        new(status)
        {
            Content = new StringContent(
                $$"""{"title":"Error","status":{{(int)status}},"errorCode":"{{errorCode}}"}""",
                Encoding.UTF8,
                "application/problem+json")
        };

    private static bool ContainsBytes(byte[] haystack, byte[] needle) =>
        haystack.AsSpan().IndexOf(needle) >= 0;
}
