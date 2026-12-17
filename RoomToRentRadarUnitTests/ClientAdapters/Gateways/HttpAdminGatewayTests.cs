using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Audit;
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

    // ----------------------------------------------------------------- helpers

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

    // ---------------------------------------------------------------- US19 / T19.2 landlord verification & user management

    [Test]
    public async Task ListPendingLandlordsAsync_BuildsPagingQueryAndDeserializesVersion()
    {
        var payload = new PagedResult<PendingLandlordDto>(
            [new PendingLandlordDto("ll-1", "Nguyen Van A", "ll@example.com", "0912345678", FixedNow, Version: 3)],
            1, 2, 10);
        var (gateway, stub, client) = Create(_ => Json(payload));
        using var _ = client;

        var result = await gateway.ListPendingLandlordsAsync(pageNumber: 2, pageSize: 10);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/admin/landlords?pageNumber=2&pageSize=10"));
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.Items.Single().Id, Is.EqualTo("ll-1"));
            Assert.That(result.Items.Single().Version, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task ApproveLandlordAdminAsync_PostsStrongIfMatchAndEscapesUserId()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleAdminUserDetail(id: "ll/1", version: 4, isVerified: true, verificationStatus: LandlordVerificationStatus.Approved)));
        using var _ = client;

        var result = await gateway.ApproveLandlordAdminAsync("ll/1", expectedVersion: 3);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Uri.AbsolutePath, Is.EqualTo("/api/admin/landlords/ll%2F1/approve"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"3\""));
            Assert.That(result.IsVerified, Is.True);
            Assert.That(result.Version, Is.EqualTo(4));
        });
    }

    [Test]
    public async Task RejectLandlordAsync_PostsStrongIfMatchAndCamelCaseReason()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleAdminUserDetail(version: 2, isVerified: false, verificationStatus: LandlordVerificationStatus.Rejected, rejectionReason: "Phone unreachable")));
        using var _ = client;

        var result = await gateway.RejectLandlordAsync("ll-1", new ReasonRequest("Phone unreachable"), expectedVersion: 1);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/landlords/ll-1/reject"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"1\""));
            Assert.That(Encoding.UTF8.GetString(recorded.Body!), Does.Contain("\"reason\":\"Phone unreachable\""));
            Assert.That(result.LandlordVerificationStatus, Is.EqualTo(LandlordVerificationStatus.Rejected));
            Assert.That(result.LandlordRejectionReason, Is.EqualTo("Phone unreachable"));
        });
    }

    [Test]
    public async Task ListAdminUsersAsync_EncodesSearchRoleStatusAndPaging()
    {
        var payload = new PagedResult<AdminUserSummaryDto>(
            [new AdminUserSummaryDto("u-1", "student@ictu.edu.vn", "Nguyen A", UserRole.Student, "0901112222", true, null, false, false, FixedNow, 1)],
            1, 1, 20);
        var (gateway, stub, client) = Create(_ => Json(payload));
        using var _ = client;

        var result = await gateway.ListAdminUsersAsync(search: "Nguyen A", role: "Student", status: "Active", pageNumber: 1, pageSize: 20);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery,
                Is.EqualTo("/api/admin/users?search=Nguyen%20A&role=Student&status=Active&pageNumber=1&pageSize=20"));
            Assert.That(result.Items.Single().Id, Is.EqualTo("u-1"));
        });
    }

    [Test]
    public async Task GetAdminUserAsync_EscapesUserIdAndReturnsDetail()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleAdminUserDetail(id: "user/1", version: 5)));
        using var _ = client;

        var result = await gateway.GetAdminUserAsync("user/1");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.AbsolutePath, Is.EqualTo("/api/admin/users/user%2F1"));
            Assert.That(result.Version, Is.EqualTo(5));
        });
    }

    [Test]
    public async Task LockUserAsync_PostsStrongIfMatchAndReason()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleAdminUserDetail(version: 6, isLocked: true, isLockedByAdmin: true, adminLockReason: "Policy violation")));
        using var _ = client;

        var result = await gateway.LockUserAsync("u-1", new ReasonRequest("Policy violation"), expectedVersion: 5);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/users/u-1/lock"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"5\""));
            Assert.That(Encoding.UTF8.GetString(recorded.Body!), Does.Contain("\"reason\":\"Policy violation\""));
            Assert.That(result.IsLocked, Is.True);
            Assert.That(result.IsLockedByAdmin, Is.True);
            Assert.That(result.AdminLockReason, Is.EqualTo("Policy violation"));
        });
    }

    [Test]
    public async Task UnlockUserAsync_PostsStrongIfMatchAndMapsPreconditionFailed()
    {
        var (gateway, stub, client) = Create(_ => Problem(HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH"));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.UnlockUserAsync("u-1", expectedVersion: 2),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.PreconditionFailed)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo("ETAG_MISMATCH"));

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/users/u-1/unlock"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"2\""));
        });
    }

    [Test]
    public async Task UserMutations_InvalidVersionOrBlankUserId_ThrowArgumentException()
    {
        var (gateway, stub, client) = Create(_ => Json(SampleAdminUserDetail()));
        using var _ = client;

        await Assert.ThatAsync(
            async () => await gateway.ApproveLandlordAdminAsync("u-1", expectedVersion: 0),
            Throws.TypeOf<ArgumentOutOfRangeException>());
        await Assert.ThatAsync(
            async () => await gateway.LockUserAsync("u-1", new ReasonRequest("Spam"), expectedVersion: -1),
            Throws.TypeOf<ArgumentOutOfRangeException>());
        await Assert.ThatAsync(
            async () => await gateway.GetAdminUserAsync("   "),
            Throws.TypeOf<ArgumentException>());
        await Assert.ThatAsync(
            async () => await gateway.ListPendingLandlordsAsync(pageNumber: 0),
            Throws.TypeOf<ArgumentOutOfRangeException>());
        await Assert.ThatAsync(
            async () => await gateway.ListAdminUsersAsync(pageSize: 0),
            Throws.TypeOf<ArgumentOutOfRangeException>());

        Assert.That(stub.Requests, Is.Empty, "Invalid inputs must fail before hitting the network.");
    }

    // ---------------------------------------------------------------- US21 dashboard, campuses & audit logs (T21.2)

    [Test]
    public async Task GetAdminDashboardSummaryAsync_Success_DeserializesCounters()
    {
        var summary = new AdminDashboardSummaryDto(
            UsersByRole: new AdminUsersByRoleCountDto(120, 15, 2, 137),
            PendingLandlordsCount: 4,
            Listings: new AdminListingsSummaryCountDto(85, 3, 2),
            OpenReportsCount: 6,
            GeneratedAtUtc: FixedNow);

        var (gateway, stub, client) = Create(_ => Json(summary));
        using var _ = client;

        var result = await gateway.GetAdminDashboardSummaryAsync();

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/admin/dashboard/summary"));
            Assert.That(result.UsersByRole.TotalUsers, Is.EqualTo(137));
            Assert.That(result.PendingLandlordsCount, Is.EqualTo(4));
            Assert.That(result.Listings.LowRatedFlaggedCount, Is.EqualTo(2));
            Assert.That(result.OpenReportsCount, Is.EqualTo(6));
        });
    }

    [Test]
    public async Task ListAdminCampusesAsync_And_GetAdminCampusAsync_HitExpectedEndpoints()
    {
        var campus = new AdminCampusDto("ictu", "ICTU", "ICTU", "Z115", 21.5851, 105.8066, true, true, 1, FixedNow, 3);
        var (gateway, stub, client) = Create(req =>
            req.RequestUri!.AbsolutePath == "/api/admin/campuses"
                ? Json(new[] { campus })
                : Json(campus));
        using var _ = client;

        var list = await gateway.ListAdminCampusesAsync();
        var single = await gateway.GetAdminCampusAsync("ictu");

        Assert.Multiple(() =>
        {
            Assert.That(stub.Requests[0].Uri.PathAndQuery, Is.EqualTo("/api/admin/campuses"));
            Assert.That(stub.Requests[1].Uri.PathAndQuery, Is.EqualTo("/api/admin/campuses/ictu"));
            Assert.That(list.Single().ShortName, Is.EqualTo("ICTU"));
            Assert.That(single.Version, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task UpdateAdminCampusAsync_SendsPutWithIfMatchAndCamelCaseBody()
    {
        var updated = new AdminCampusDto("ictu", "ICTU Updated", "ICTU", "Quyet Thang", 21.5855, 105.8070, true, true, 1, FixedNow, 4);
        var (gateway, stub, client) = Create(_ => Json(updated));
        using var _ = client;

        var request = new UpdateAdminCampusRequest("ICTU Updated", "ICTU", "Quyet Thang", 21.5855, 105.8070, true);
        var result = await gateway.UpdateAdminCampusAsync("ictu", request, expectedVersion: 3);

        var recorded = stub.Requests.Single();
        var bodyJson = Encoding.UTF8.GetString(recorded.Body!);
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Put));
            Assert.That(recorded.Uri.PathAndQuery, Is.EqualTo("/api/admin/campuses/ictu"));
            Assert.That(recorded.Headers["If-Match"], Is.EquivalentTo(new[] { "\"3\"" }));
            Assert.That(bodyJson, Does.Contain("\"name\":\"ICTU Updated\""));
            Assert.That(bodyJson, Does.Contain("\"isCoordinatesVerified\":true"));
            Assert.That(result.Version, Is.EqualTo(4));
        });
    }

    [Test]
    public async Task UpdateAdminCampusAsync_PreconditionFailed_ThrowsApiException()
    {
        var (gateway, _, client) = Create(_ => Problem(HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH"));
        using var _ = client;

        var request = new UpdateAdminCampusRequest("ICTU", "ICTU", "Z115", 21.5851, 105.8066, true);
        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.UpdateAdminCampusAsync("ictu", request, expectedVersion: 1));

        Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));
    }

    [Test]
    public async Task GetAuditLogsAsync_WithFilters_BuildsExpectedQueryString()
    {
        var log = new AuditLogDto(
            "log-1", "admin-1", "admin@ictu.edu.vn", "Admin", "CAMPUS_UPDATED",
            "Campus", "ictu", "{\"shortName\":\"ICTU\"}", "127.0.0.1", "Test", 200, 12, true, null, FixedNow);
        var page = new PagedResult<AuditLogDto>([log], 1, 2, 20);
        var (gateway, stub, client) = Create(_ => Json(page));
        using var _ = client;

        var fromUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var toUtc = new DateTime(2026, 12, 15, 23, 59, 59, DateTimeKind.Utc);
        var query = new AuditLogQueryRequest(
            UserId: null,
            Action: "CAMPUS_UPDATED",
            EntityType: null,
            FromUtc: fromUtc,
            ToUtc: toUtc,
            PageNumber: 2,
            PageSize: 20,
            Actor: "admin@ictu.edu.vn");

        var result = await gateway.GetAuditLogsAsync(query);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Uri.PathAndQuery, Does.StartWith("/api/admin/audit-logs?"));
            Assert.That(recorded.Uri.PathAndQuery, Does.Contain("actor=admin%40ictu.edu.vn"));
            Assert.That(recorded.Uri.PathAndQuery, Does.Contain("action=CAMPUS_UPDATED"));
            Assert.That(recorded.Uri.PathAndQuery, Does.Contain("pageNumber=2"));
            Assert.That(recorded.Uri.PathAndQuery, Does.Contain("pageSize=20"));
            Assert.That(result.Items.Single().Id, Is.EqualTo("log-1"));
        });
    }

    [Test]
    public async Task Us21Methods_InvalidInputs_FailBeforeNetwork()
    {
        var (gateway, stub, client) = Create(_ => Json(new { }));
        using var _ = client;

        var validUpdate = new UpdateAdminCampusRequest("ICTU", "ICTU", null, 21.5, 105.8, true);

        Assert.ThrowsAsync<ArgumentException>(async () => await gateway.GetAdminCampusAsync(" "));
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await gateway.UpdateAdminCampusAsync("ictu", validUpdate, expectedVersion: 0));
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await gateway.GetAuditLogsAsync(new AuditLogQueryRequest(PageNumber: 0)));

        Assert.That(stub.Requests, Is.Empty);
    }

    private static AdminUserDetailDto SampleAdminUserDetail(
        string id = "u-1",
        int version = 1,
        bool isVerified = false,
        LandlordVerificationStatus? verificationStatus = LandlordVerificationStatus.Pending,
        string? rejectionReason = null,
        bool isLocked = false,
        bool isLockedByAdmin = false,
        string? adminLockReason = null) => new(
        Id: id,
        Email: "user@example.com",
        FullName: "Nguyen Van A",
        Role: UserRole.Landlord,
        AuthProvider: AuthProvider.Local,
        PhoneNumber: "0912345678",
        StudentCode: null,
        IsVerified: isVerified,
        LandlordVerificationStatus: verificationStatus,
        LandlordRejectionReason: rejectionReason,
        IsLocked: isLocked,
        IsLockedByAdmin: isLockedByAdmin,
        AdminLockReason: adminLockReason,
        AdminLockedAtUtc: isLockedByAdmin ? FixedNow : null,
        LockoutEndUtc: null,
        FailedLoginCount: 0,
        PreferredLanguage: "vi",
        CreatedAtUtc: FixedNow,
        UpdatedAtUtc: FixedNow,
        Version: version);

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
