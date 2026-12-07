using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>
/// T08.4 / US08 - <c>HttpAdminGateway</c> moderation contract tests (UC-41): queue query building,
/// path escaping, strong <c>If-Match</c>, camelCase JSON bodies, cover/photo URL rewriting and error mapping.
/// </summary>
[TestFixture]
public class HttpAdminGatewayTests
{
    private static readonly DateTime FixedNow = new(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);
    private static readonly Uri ApiBase = new("http://10.0.2.2:5000");

    private static (HttpAdminGateway Gateway, StubHttpMessageHandler Stub, HttpClient Client) Create(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var stub = new StubHttpMessageHandler(responder);
        var client = new HttpClient(stub) { BaseAddress = ApiBase };
        return (new HttpAdminGateway(client), stub, client);
    }

    [Test]
    public async Task ListModerationRoomsAsync_Pending_BuildsLowercaseQueueQueryAndRewritesCover()
    {
        var payload = new PagedResult<ModerationRoomSummaryDto>(
            [Summary("room-1", coverThumbUrl: "http://localhost:5000/media/rooms/cover-thumb.jpg")],
            1, 1, 20);
        var (gateway, stub, client) = Create(_ => Json(payload));
        using var _ = client;

        var result = await gateway.ListModerationRoomsAsync(ModerationQueue.Pending);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery,
                Is.EqualTo("/api/admin/rooms?queue=pending&pageNumber=1&pageSize=20"));
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.Items.Single().Id, Is.EqualTo("room-1"));
            Assert.That(result.Items.Single().Status, Is.EqualTo(ListingStatus.PendingReview));
            Assert.That(result.Items.Single().LandlordName, Is.EqualTo("Landlord One"));
            Assert.That(result.Items.Single().CoverThumbUrl,
                Is.EqualTo("http://10.0.2.2:5000/media/rooms/cover-thumb.jpg"));
        });
    }

    [Test]
    public async Task ListModerationRoomsAsync_Rereview_UsesInvariantPagingNumbers()
    {
        var (gateway, stub, client) = Create(_ =>
            Json(new PagedResult<ModerationRoomSummaryDto>([], 0, 2, 15)));
        using var _ = client;

        await gateway.ListModerationRoomsAsync(ModerationQueue.Rereview, pageNumber: 2, pageSize: 15);

        Assert.That(stub.Requests.Single().Uri.PathAndQuery,
            Is.EqualTo("/api/admin/rooms?queue=rereview&pageNumber=2&pageSize=15"));
    }

    [Test]
    public async Task GetModerationRoomAsync_EscapesRoomIdAndRewritesPhotoUrls()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleModerationRoom()));
        using var _ = client;

        var result = await gateway.GetModerationRoomAsync("room/with space");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.AbsolutePath, Is.EqualTo("/api/admin/rooms/room%2Fwith%20space"));
            Assert.That(result.Id, Is.EqualTo("room-1"));
            Assert.That(result.Landlord.FullName, Is.EqualTo("Landlord One"));
            Assert.That(result.Landlord.IsVerified, Is.True);
            Assert.That(result.Photos.Single().ThumbUrl,
                Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-1-thumb.jpg"));
            Assert.That(result.Photos.Single().MediumUrl,
                Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-1-medium.jpg"));
            Assert.That(result.Photos.Single().OriginalUrl,
                Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-1-original.jpg"));
        });
    }

    [Test]
    public async Task ApproveListingAsync_PostsStrongIfMatchAndCamelCaseSafetyFeatures()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail(version: 2)));
        using var _ = client;

        var result = await gateway.ApproveListingAsync(
            "room-1",
            new ApproveListingRequest([SafetyFeature.Cctv, SafetyFeature.FireSafety]),
            expectedVersion: 7);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/rooms/room-1/approve"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"7\""));
            Assert.That(result.Version, Is.EqualTo(2));
            Assert.That(result.Photos.Single().ThumbUrl,
                Is.EqualTo("http://10.0.2.2:5000/media/rooms/photo-1-thumb.jpg"));
        });

        using var body = JsonDocument.Parse(recorded.BodyAsString!);
        Assert.That(
            body.RootElement.GetProperty("confirmedSafetyFeatures").EnumerateArray()
                .Select(item => item.GetString()),
            Is.EqualTo(new[] { "Cctv", "FireSafety" }));
    }

    [Test]
    public async Task RejectListingAsync_PostsReasonAndIfMatch()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail(version: 2)));
        using var _ = client;

        await gateway.RejectListingAsync(
            "room-1",
            new ReasonRequest("Photos do not match the listing."),
            expectedVersion: 7);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/rooms/room-1/reject"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"7\""));
        });

        using var body = JsonDocument.Parse(recorded.BodyAsString!);
        Assert.That(body.RootElement.GetProperty("reason").GetString(),
            Is.EqualTo("Photos do not match the listing."));
    }

    [Test]
    public async Task SuspendListingAsync_PostsReasonAndIfMatch()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail(version: 2)));
        using var _ = client;

        await gateway.SuspendListingAsync(
            "room-1",
            new ReasonRequest("Reported by several students."),
            expectedVersion: 7);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/rooms/room-1/suspend"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"7\""));
        });

        using var body = JsonDocument.Parse(recorded.BodyAsString!);
        Assert.That(body.RootElement.GetProperty("reason").GetString(),
            Is.EqualTo("Reported by several students."));
    }

    [Test]
    public async Task AcknowledgeListingChangesAsync_PostsWithoutBodyAndStrongIfMatch()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail(version: 2)));
        using var _ = client;

        var result = await gateway.AcknowledgeListingChangesAsync("room-1", expectedVersion: 7);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/rooms/room-1/acknowledge-changes"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"7\""));
            Assert.That(recorded.Body, Is.Null, "acknowledgeListingChanges has no request body.");
            Assert.That(result.Version, Is.EqualTo(2));
        });
    }

    [TestCase(0)]
    [TestCase(-3)]
    public async Task Mutation_NonPositiveExpectedVersion_ThrowsArgumentOutOfRange(int expectedVersion)
    {
        var (gateway, stub, client) = Create(_ => Json(SampleDetail()));
        using var _ = client;

        await Assert.ThatAsync(async () =>
            await gateway.ApproveListingAsync(
                "room-1",
                new ApproveListingRequest([]),
                expectedVersion),
            Throws.TypeOf<ArgumentOutOfRangeException>());

        Assert.That(stub.Requests, Is.Empty, "Invalid expectedVersion must not reach the network.");
    }

    [Test]
    public async Task Mutation_ProblemResponse_ThrowsApiExceptionWithErrorCode()
    {
        var (gateway, _, client) = Create(_ => Problem(HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH"));
        using var __ = client;

        await Assert.ThatAsync(
            async () => await gateway.RejectListingAsync("room-1", new ReasonRequest("Reason long enough."), 1),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.PreconditionFailed)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo("ETAG_MISMATCH"));
    }

    // ----------------------------------------------------------------- UC-40 landlord approval

    [Test]
    public async Task ListPendingLandlordsAsync_DefaultPaging_BuildsGetRequestAndMapsPage()
    {
        var payload = new PagedResult<PendingLandlordDto>([SamplePendingLandlord()], 1, 1, 20);
        var (gateway, stub, client) = Create(_ => Json(payload));
        using var _ = client;

        var result = await gateway.ListPendingLandlordsAsync();

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery,
                Is.EqualTo("/api/admin/landlords?pageNumber=1&pageSize=20"));
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.Items.Single().Id, Is.EqualTo("landlord-1"));
            Assert.That(result.Items.Single().FullName, Is.EqualTo("Landlord One"));
            Assert.That(result.Items.Single().Email, Is.EqualTo("landlord@example.com"));
            Assert.That(result.Items.Single().CreatedAtUtc, Is.EqualTo(FixedNow));
        });
    }

    [Test]
    public async Task ListPendingLandlordsAsync_CustomPaging_UsesInvariantNumbers()
    {
        var (gateway, stub, client) = Create(_ => Json(new PagedResult<PendingLandlordDto>([], 0, 2, 15)));
        using var _ = client;

        await gateway.ListPendingLandlordsAsync(pageNumber: 2, pageSize: 15);

        Assert.That(stub.Requests.Single().Uri.PathAndQuery,
            Is.EqualTo("/api/admin/landlords?pageNumber=2&pageSize=15"));
    }

    [Test]
    public async Task ApproveLandlordAsync_TrimsId_SendsBodylessPatch()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleProfile()));
        using var _ = client;

        var result = await gateway.ApproveLandlordAsync(" u-1 ");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Patch));
            Assert.That(recorded.Path, Is.EqualTo("/api/auth/admin/landlords/u-1/approve"));
            Assert.That(recorded.Body, Is.Null, "approveLandlord has no request body.");
            Assert.That(result.Id, Is.EqualTo("user-1"));
            Assert.That(result.IsVerified, Is.True);
        });
    }

    [Test]
    public async Task ApproveLandlordAsync_EscapesIdWithSlash()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleProfile()));
        using var _ = client;

        await gateway.ApproveLandlordAsync("u-1/2");

        Assert.That(stub.Requests.Single().Uri.AbsolutePath,
            Is.EqualTo("/api/auth/admin/landlords/u-1%2F2/approve"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task ApproveLandlordAsync_BlankUserId_ThrowsWithoutNetworkRequest(string? userId)
    {
        var (gateway, stub, client) = Create(_ => Json(SampleProfile()));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.ApproveLandlordAsync(userId!),
            Throws.InstanceOf<ArgumentException>());

        Assert.That(stub.Requests, Is.Empty, "A blank userId must not reach the network.");
    }

    [Test]
    public async Task ApproveLandlordAsync_ProblemResponse_ThrowsApiExceptionWithErrorCode()
    {
        var (gateway, stub, client) = Create(_ => Problem(HttpStatusCode.NotFound, "NOT_FOUND"));
        using var __ = client;

        await Assert.ThatAsync(
            async () => await gateway.ApproveLandlordAsync("u-1"),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.NotFound)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo("NOT_FOUND"));

        Assert.That(stub.CountForPath("/api/auth/admin/landlords/u-1/approve"), Is.EqualTo(1));
    }

    // ----------------------------------------------------------------- helpers

    private static PendingLandlordDto SamplePendingLandlord() => new(
        "landlord-1", "Landlord One", "landlord@example.com", "0912345678", FixedNow);

    private static UserProfileDto SampleProfile() => new(
        "user-1", "landlord@example.com", "Landlord One", "Landlord", "Local", "0912345678", null,
        IsVerified: true, CreatedAtUtc: FixedNow);

    private static ModerationRoomSummaryDto Summary(string id, string? coverThumbUrl) => new(
        id,
        "Phong tro sinh vien 01",
        ListingStatus.PendingReview,
        NeedsReReview: false,
        coverThumbUrl,
        LandlordId: "landlord-1",
        LandlordName: "Landlord One",
        OpenReportCount: 0,
        CreatedAtUtc: FixedNow,
        LastUpdatedAtUtc: FixedNow);

    private static ModerationRoomDto SampleModerationRoom() => new(
        "room-1",
        ListingStatus.PendingReview,
        StatusReason: null,
        NeedsReReview: false,
        IsVerified: false,
        IsSafetyVerified: false,
        Version: 1,
        Listing: SampleListing(),
        Photos: [Photo("photo-1", 0)],
        HouseRules: null,
        PublishedAtUtc: null,
        LastUpdatedAtUtc: FixedNow,
        CreatedAtUtc: FixedNow,
        Landlord: new ModerationLandlordDto("landlord-1", "Landlord One", "landlord@example.com", "0912345678", true));

    private static MyListingDetailDto SampleDetail(long version = 1) => new(
        "room-1",
        ListingStatus.PendingReview,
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
        Description: null,
        RoomType: RoomType.BoardingRoom,
        MonthlyRentVnd: 1_800_000,
        DepositVnd: 1_800_000,
        AreaM2: 20.0,
        MaxOccupants: 2,
        Furnishing: Furnishing.Basic,
        AvailableFrom: null,
        Address: new AddressDto("So 1", "Ward", "District"),
        Location: new GeoPointDto(21.5851, 105.8066),
        Utilities: null,
        Amenities: [Amenity.Wifi],
        SafetyFeatures: [SafetyFeature.Cctv],
        PhotoIds: ["photo-1"],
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
}
