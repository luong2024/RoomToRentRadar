using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Adapters.Outbound.Persistence.InMemory;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Moderation;
using RoomToRentRadar.Bootstrap.DependencyInjection;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public class RoomModerationIntegrationTests
{
    private static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    private AuthWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        Environment.SetEnvironmentVariable("CosmosDb__AccountEndpoint", "in-memory");
        Environment.SetEnvironmentVariable("CosmosDb__DatabaseName", "IntegrationTestDb");

        _factory = new AuthWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task ModerationEndpoints_Authorization_Returns401ForAnonymous403ForStudentAndLandlordAnd200ForAdmin()
    {
        var student = await RegisterAndLoginAsync("student.mod@ictu.edu.vn", "STUDENT");
        var landlord = await RegisterAndLoginAsync("landlord.mod@ictu.edu.vn", "LANDLORD");
        var (adminId, adminToken) = await CreateAdminSessionAsync("admin.rbac@ictu.edu.vn");

        _factory.RoomRepository.Upsert(CreatePendingRoom("room-rbac-approve", "campus-ictu", landlord.UserId));
        _factory.RoomRepository.Upsert(CreatePendingRoom("room-rbac-reject", "campus-ictu", landlord.UserId));

        // 1. Anonymous -> 401 Unauthorized
        var anonPending = await _client.GetAsync("/api/v1/admin/rooms/pending");
        var anonApprove = await _client.PostAsync("/api/v1/admin/rooms/room-rbac-approve/approve", null);
        var anonReject = await _client.PostAsJsonAsync(
            "/api/v1/admin/rooms/room-rbac-reject/reject",
            new RejectRoomModerationRequest("Thông tin chưa hợp lệ"));

        // 2. Student -> 403 Forbidden
        var studentPending = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/admin/rooms/pending", student.AccessToken);
        var studentApprove = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/admin/rooms/room-rbac-approve/approve", student.AccessToken);
        var studentReject = await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/v1/admin/rooms/room-rbac-reject/reject",
            student.AccessToken,
            new RejectRoomModerationRequest("Thông tin chưa hợp lệ"));

        // 3. Landlord -> 403 Forbidden
        var landlordPending = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/admin/rooms/pending", landlord.AccessToken);
        var landlordApprove = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/admin/rooms/room-rbac-approve/approve", landlord.AccessToken);
        var landlordReject = await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/v1/admin/rooms/room-rbac-reject/reject",
            landlord.AccessToken,
            new RejectRoomModerationRequest("Thông tin chưa hợp lệ"));

        // 4. Admin -> 200 OK
        var adminPending = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/admin/rooms/pending", adminToken);
        var adminApprove = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/admin/rooms/room-rbac-approve/approve", adminToken);
        var adminReject = await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/v1/admin/rooms/room-rbac-reject/reject",
            adminToken,
            new RejectRoomModerationRequest("Địa chỉ phòng trọ không chính xác"));

        Assert.Multiple(() =>
        {
            Assert.That(anonPending.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(anonApprove.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(anonReject.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            Assert.That(studentPending.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(studentApprove.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(studentReject.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            Assert.That(landlordPending.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(landlordApprove.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(landlordReject.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            Assert.That(adminPending.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(adminApprove.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(adminReject.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(adminId, Is.Not.EqualTo(Guid.Empty));
        });
    }

    [Test]
    public async Task GetPendingRooms_FiltersByCampusSortsAscDescPaginatesAndExcludesApprovedOrRejected()
    {
        var landlord = await RegisterAndLoginAsync("landlord.queue@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await CreateAdminSessionAsync("admin.queue@ictu.edu.vn");

        var oldestPending = CreatePendingRoom("room-p-old", "campus-ictu", landlord.UserId);
        oldestPending.CreatedAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

        var middlePending = CreatePendingRoom("room-p-mid", "campus-ictu", landlord.UserId);
        middlePending.CreatedAt = new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);

        var newestPending = CreatePendingRoom("room-p-new", "campus-ictu", landlord.UserId);
        newestPending.CreatedAt = new DateTime(2026, 12, 3, 8, 0, 0, DateTimeKind.Utc);

        var otherCampusPending = CreatePendingRoom("room-other-campus", "campus-tnut", landlord.UserId);
        var approvedRoom = CreatePendingRoom("room-already-approved", "campus-ictu", landlord.UserId);
        approvedRoom.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);

        var rejectedRoom = CreatePendingRoom("room-already-rejected", "campus-ictu", landlord.UserId);
        rejectedRoom.Reject(Guid.NewGuid(), "Ảnh phòng không đạt yêu cầu", DateTimeOffset.UtcNow);

        _factory.RoomRepository.Upsert(newestPending);
        _factory.RoomRepository.Upsert(oldestPending);
        _factory.RoomRepository.Upsert(middlePending);
        _factory.RoomRepository.Upsert(otherCampusPending);
        _factory.RoomRepository.Upsert(approvedRoom);
        _factory.RoomRepository.Upsert(rejectedRoom);

        var fifoPage1Res = await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/v1/admin/rooms/pending?campusId=campus-ictu&page=1&pageSize=2&sortOrder=asc",
            adminToken);
        var fifoPage1 = (await fifoPage1Res.Content.ReadFromJsonAsync<PagedResult<PendingRoomModerationDto>>())!;

        var descPageRes = await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/v1/admin/rooms/pending?campusId=campus-ictu&page=1&pageSize=10&sortOrder=desc",
            adminToken);
        var descPage = (await descPageRes.Content.ReadFromJsonAsync<PagedResult<PendingRoomModerationDto>>())!;

        var invalidPageSizeRes = await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/v1/admin/rooms/pending?pageSize=101",
            adminToken);

        Assert.Multiple(() =>
        {
            Assert.That(fifoPage1Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(fifoPage1.TotalCount, Is.EqualTo(3));
            Assert.That(fifoPage1.Items.Select(x => x.Id), Is.EqualTo(new[] { "room-p-old", "room-p-mid" }));
            Assert.That(fifoPage1.Items[0].LandlordEmail, Is.EqualTo("landlord.queue@ictu.edu.vn"));

            Assert.That(descPageRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(descPage.Items.Select(x => x.Id), Is.EqualTo(new[] { "room-p-new", "room-p-mid", "room-p-old" }));

            Assert.That(invalidPageSizeRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
    }

    [Test]
    public async Task ApproveRoom_InvalidatesCampusCacheImmediatelyAndPublishesRoomToPublicListingApi()
    {
        var landlord = await RegisterAndLoginAsync("landlord.approve@ictu.edu.vn", "LANDLORD");
        var (adminId, adminToken) = await CreateAdminSessionAsync("admin.approve@ictu.edu.vn");

        var existingPublic = CreatePendingRoom("room-public-existing", "campus-ictu", landlord.UserId);
        existingPublic.Approve(adminId, DateTimeOffset.UtcNow.AddHours(-1));
        _factory.RoomRepository.Upsert(existingPublic);

        var pendingRoom = CreatePendingRoom("room-pending-to-approve", "campus-ictu", landlord.UserId);
        _factory.RoomRepository.Upsert(pendingRoom);

        // 1. Prime public campus search cache before approval
        var beforeApprovePublicRes = await _client.GetAsync("/api/v1/rooms?campusId=campus-ictu");
        Assert.That(beforeApprovePublicRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var beforeApprovePublic = (await beforeApprovePublicRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;
        Assert.That(beforeApprovePublic.Items.Select(x => x.Id), Is.EqualTo(new[] { "room-public-existing" }));

        // 2. Admin approves the pending room
        var approveRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/v1/admin/rooms/room-pending-to-approve/approve",
            adminToken);
        Assert.That(approveRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var decision = (await approveRes.Content.ReadFromJsonAsync<RoomModerationDecisionDto>())!;

        // 3. Public endpoint immediately reflects the approved room without waiting for cache TTL
        var afterApprovePublicRes = await _client.GetAsync("/api/v1/rooms?campusId=campus-ictu");
        Assert.That(afterApprovePublicRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var afterApprovePublic = (await afterApprovePublicRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;

        // 4. Approved room is removed from pending moderation queue
        var pendingQueueRes = await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/v1/admin/rooms/pending?campusId=campus-ictu",
            adminToken);
        var pendingQueue = (await pendingQueueRes.Content.ReadFromJsonAsync<PagedResult<PendingRoomModerationDto>>())!;

        var persistedRoom = await _factory.RoomRepository.GetByIdAsync("room-pending-to-approve");

        Assert.Multiple(() =>
        {
            Assert.That(decision.ModerationStatus, Is.EqualTo(ModerationStatus.Approved));
            Assert.That(decision.IsVerified, Is.True);
            Assert.That(decision.Status, Is.EqualTo("Available"));
            Assert.That(decision.ModeratedBy, Is.EqualTo(adminId));
            Assert.That(decision.RejectionReason, Is.Null);

            Assert.That(persistedRoom, Is.Not.Null);
            Assert.That(persistedRoom!.ModerationStatus, Is.EqualTo(ModerationStatus.Approved));
            Assert.That(persistedRoom.IsDisplayable, Is.True);

            Assert.That(afterApprovePublic.Items.Select(x => x.Id), Does.Contain("room-pending-to-approve"));
            Assert.That(pendingQueue.Items.Any(x => x.Id == "room-pending-to-approve"), Is.False);
        });
    }

    [Test]
    public async Task ApproveRoom_Returns404WhenMissingAnd409WhenAlreadyApprovedOrRejected()
    {
        var (_, adminToken) = await CreateAdminSessionAsync("admin.approve.errors@ictu.edu.vn");

        var missingRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/admin/rooms/non-existent-room/approve", adminToken);

        var approved = CreatePendingRoom("room-conflict-approved", "campus-ictu", Guid.NewGuid());
        approved.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);
        _factory.RoomRepository.Upsert(approved);

        var rejected = CreatePendingRoom("room-conflict-rejected", "campus-ictu", Guid.NewGuid());
        rejected.Reject(Guid.NewGuid(), "Giá thuê không hợp lệ", DateTimeOffset.UtcNow);
        _factory.RoomRepository.Upsert(rejected);

        var reApproveRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/admin/rooms/room-conflict-approved/approve", adminToken);
        var approveRejectedRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/admin/rooms/room-conflict-rejected/approve", adminToken);

        Assert.Multiple(() =>
        {
            Assert.That(missingRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(reApproveRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(approveRejectedRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        });
    }

    [Test]
    public async Task RejectRoom_PersistsReasonKeepsRoomHiddenReturns400OnInvalidReason404OnMissingAndAllowsLandlordResubmission()
    {
        var landlord = await RegisterAndLoginAsync("landlord.reject@ictu.edu.vn", "LANDLORD");
        var (adminId, adminToken) = await CreateAdminSessionAsync("admin.reject@ictu.edu.vn");

        // Landlord creates a real listing via POST /api/v1/landlord/listings
        using var createForm = CreateMultipartListingForm("Phòng trọ mới đăng cần kiểm duyệt");
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings") { Content = createForm };
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var createRes = await _client.SendAsync(createReq);
        Assert.That(createRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var createdListing = (await createRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        // 1. Missing/empty/too-short/too-long reason -> 400 Bad Request
        var emptyReasonRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{createdListing.ListingId}/reject",
            adminToken,
            new RejectRoomModerationRequest("   "));
        var shortReasonRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{createdListing.ListingId}/reject",
            adminToken,
            new RejectRoomModerationRequest("ngắn"));
        var longReasonRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{createdListing.ListingId}/reject",
            adminToken,
            new RejectRoomModerationRequest(new string('r', 501)));

        // 2. Non-existent room -> 404 Not Found
        var notFoundRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/v1/admin/rooms/room-does-not-exist/reject",
            adminToken,
            new RejectRoomModerationRequest("Tin đăng không tồn tại"));

        // 3. Valid rejection -> 200 OK, stores RejectionReason, excludes from public & pending queues
        var rejectRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{createdListing.ListingId}/reject",
            adminToken,
            new RejectRoomModerationRequest("  Ảnh chụp mờ và địa chỉ chưa có số nhà  "));
        Assert.That(rejectRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var rejectDecision = (await rejectRes.Content.ReadFromJsonAsync<RoomModerationDecisionDto>())!;

        var rejectedEntity = await _factory.RoomRepository.GetByIdAsync(createdListing.ListingId);
        var publicRes = await _client.GetAsync("/api/v1/rooms");
        var publicPage = (await publicRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;
        var pendingAfterRejectRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/admin/rooms/pending", adminToken);
        var pendingAfterReject = (await pendingAfterRejectRes.Content.ReadFromJsonAsync<PagedResult<PendingRoomModerationDto>>())!;

        // 4. Rejecting an already rejected room -> 409 Conflict
        var duplicateRejectRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{createdListing.ListingId}/reject",
            adminToken,
            new RejectRoomModerationRequest("Từ chối lặp lại"));

        // 5. Landlord updates rejected listing -> returns to Pending queue and can be approved without touching repository
        using var updateForm = CreateMultipartListingForm("Phòng trọ đã bổ sung ảnh rõ nét và địa chỉ", includeNewPhotos: false);
        using var updateReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/landlord/listings/{createdListing.ListingId}") { Content = updateForm };
        updateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var updateRes = await _client.SendAsync(updateReq);
        Assert.That(updateRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var approveResubmittedRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{createdListing.ListingId}/approve",
            adminToken);

        Assert.Multiple(() =>
        {
            Assert.That(emptyReasonRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(shortReasonRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(longReasonRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(notFoundRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            Assert.That(rejectDecision.ModerationStatus, Is.EqualTo(ModerationStatus.Rejected));
            Assert.That(rejectDecision.IsVerified, Is.False);
            Assert.That(rejectDecision.ModeratedBy, Is.EqualTo(adminId));
            Assert.That(rejectDecision.RejectionReason, Is.EqualTo("Ảnh chụp mờ và địa chỉ chưa có số nhà"));

            Assert.That(rejectedEntity, Is.Not.Null);
            Assert.That(rejectedEntity!.RejectionReason, Is.EqualTo("Ảnh chụp mờ và địa chỉ chưa có số nhà"));
            Assert.That(publicPage.Items.Any(x => x.Id == createdListing.ListingId), Is.False);
            Assert.That(pendingAfterReject.Items.Any(x => x.Id == createdListing.ListingId), Is.False);
            Assert.That(duplicateRejectRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(approveResubmittedRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [Test]
    public async Task GetMyListings_RejectedEditedToPendingReviewRequiresAdminApproval_SetsCanPublishFalseWhileUnpublishedSetsTrue()
    {
        var landlord = await RegisterAndLoginAsync("landlord.canpublish@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await CreateAdminSessionAsync("admin.canpublish@ictu.edu.vn");

        // 1. Create and publish listing A -> Admin rejects -> Landlord edits -> PendingReview with RequiresAdminApproval = true
        using var createFormA = CreateMultipartListingForm("Rejected Then Edited Listing");
        using var createReqA = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings") { Content = createFormA };
        createReqA.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var createResA = await _client.SendAsync(createReqA);
        Assert.That(createResA.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var listingA = (await createResA.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        var rejectRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{listingA.ListingId}/reject",
            adminToken,
            new RejectRoomModerationRequest("Photos are blurry and need replacement"));
        Assert.That(rejectRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var editFormA = CreateMultipartListingForm("Rejected Then Edited Listing V2", includeNewPhotos: false);
        using var editReqA = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/landlord/listings/{listingA.ListingId}") { Content = editFormA };
        editReqA.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var editResA = await _client.SendAsync(editReqA);
        Assert.That(editResA.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 2. Create listing B and unpublish normally -> Unpublished (RequiresAdminApproval = false)
        using var createFormB = CreateMultipartListingForm("Ordinary Unpublished Listing");
        using var createReqB = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings") { Content = createFormB };
        createReqB.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var createResB = await _client.SendAsync(createReqB);
        Assert.That(createResB.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var listingB = (await createResB.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        using var unpublishReqB = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{listingB.ListingId}/unpublish");
        unpublishReqB.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var unpublishResB = await _client.SendAsync(unpublishReqB);
        Assert.That(unpublishResB.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        // 3. Query GET /api/v1/landlord/listings and verify authoritative CanPublish flag
        using var listReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/landlord/listings");
        listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var listRes = await _client.SendAsync(listReq);
        Assert.That(listRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var summaries = (await listRes.Content.ReadFromJsonAsync<List<LandlordListingSummaryResponse>>())!;

        var summaryA = summaries.Single(s => s.ListingId == listingA.ListingId);
        var summaryB = summaries.Single(s => s.ListingId == listingB.ListingId);

        // Also confirm Backend blocks direct publish on listing A with 409 Conflict
        using var publishReqA = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{listingA.ListingId}/publish")
        {
            Content = JsonContent.Create(new { })
        };
        publishReqA.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var publishResA = await _client.SendAsync(publishReqA);

        Assert.Multiple(() =>
        {
            Assert.That(summaryA.ModerationState, Is.EqualTo("PendingReview"));
            Assert.That(summaryA.IsPubliclyVisible, Is.False);
            Assert.That(summaryA.CanPublish, Is.False, "Edited rejected listing awaiting admin approval must set CanPublish = false.");
            Assert.That(publishResA.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            Assert.That(summaryB.ModerationState, Is.EqualTo("Unpublished"));
            Assert.That(summaryB.IsPubliclyVisible, Is.False);
            Assert.That(summaryB.CanPublish, Is.True, "Ordinary unpublished listing must allow direct republish.");
        });
    }

    [Test]
    public async Task ApproveRoom_PreservesRoomTypeAndAmenitiesInPublicListingAndSearchFilters()
    {
        var landlord = await RegisterAndLoginAsync("landlord.amenities@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await CreateAdminSessionAsync("admin.amenities@ictu.edu.vn");

        var pendingRoom = CreatePendingRoom("room-with-amenities", "campus-ictu", landlord.UserId);
        pendingRoom.RoomType = "MiniApartment";
        pendingRoom.Amenities = ["Wifi", "AirConditioner", "WashingMachine"];
        _factory.RoomRepository.Upsert(pendingRoom);

        var approveRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/v1/admin/rooms/room-with-amenities/approve",
            adminToken);
        Assert.That(approveRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 1. Public RoomListing projection preserves RoomType & Amenities for spatial search
        var projectedListing = _factory.RoomListingRepository.GetById("room-with-amenities");

        // 2. Public filtered search by roomType & amenities returns the approved listing
        var searchRes = await _client.GetAsync(
            "/api/v1/rooms?campusId=campus-ictu&roomType=MiniApartment&amenities=Wifi&amenities=AirConditioner");
        Assert.That(searchRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var searchPage = (await searchRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;

        Assert.Multiple(() =>
        {
            Assert.That(projectedListing, Is.Not.Null);
            Assert.That(projectedListing!.RoomType, Is.EqualTo("MiniApartment"));
            Assert.That(projectedListing.Amenities, Is.EqualTo(new[] { "Wifi", "AirConditioner", "WashingMachine" }));
            Assert.That(projectedListing.IsDisplayable, Is.True);

            Assert.That(searchPage.Items.Select(x => x.Id), Does.Contain("room-with-amenities"));
            var matched = searchPage.Items.Single(x => x.Id == "room-with-amenities");
            Assert.That(matched.RoomType, Is.EqualTo("MiniApartment"));
            Assert.That(matched.Amenities, Does.Contain("Wifi"));
            Assert.That(matched.Amenities, Does.Contain("AirConditioner"));
        });
    }

    [Test]
    public async Task ApproveRoom_InterleavedWithLandlordUpdate_NeverOverwritesPendingRoomToPublic()
    {
        var landlordId = Guid.NewGuid();
        var moderatorId = Guid.NewGuid();
        var roomRepo = new InMemoryRoomRepository();
        var listingSink = new InMemoryRoomListingRepository();
        var room = CreatePendingRoom("room-interleaved", "campus-ictu", landlordId);
        await roomRepo.CreateAsync(room);

        var moderationRepo = new InMemoryRoomModerationRepository(roomRepo);
        var synchronizer = new InMemoryRoomModerationProjectionSynchronizer(roomRepo, listingSink);
        var cacheInvalidator = new RoomToRentRadar.Application.UseCases.RoomListings.RoomListingCacheInvalidator(
            new RoomToRentRadar.Adapters.Outbound.Caching.MemoryCacheService(
                new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions())));

        // 1. Admin saves approval (room transitions to Approved with PendingSyncId = syncIdA)
        var loadedForAdmin = (await moderationRepo.GetByIdForModerationAsync("room-interleaved"))!;
        loadedForAdmin.Approve(moderatorId, DateTimeOffset.UtcNow);
        await moderationRepo.SaveModerationAsync(loadedForAdmin);
        var staleApproveSyncId = loadedForAdmin.PendingSyncId;

        // 2. Interleaved: BEFORE Approve writes the public projection, landlord edits room back to Pending
        var loadedForLandlord = (await roomRepo.GetByIdAsync("room-interleaved"))!;
        loadedForLandlord.Title = "Chủ trọ vừa chỉnh sửa lại tin";
        loadedForLandlord.ResetModerationForResubmission(DateTimeOffset.UtcNow.AddSeconds(1));
        await roomRepo.UpdateAsync(loadedForLandlord);

        // 3. Stale Approve continues to PublishApprovedAsync with staleApproveSyncId -> MUST abort
        var affectedCampuses = await synchronizer.PublishApprovedAsync(loadedForAdmin, staleApproveSyncId);
        var finalRoom = (await roomRepo.GetByIdAsync("room-interleaved"))!;
        var projected = listingSink.GetById("room-interleaved");

        Assert.Multiple(() =>
        {
            Assert.That(affectedCampuses, Is.Empty);
            Assert.That(projected, Is.Null, "Stale approval snapshot must not be written to public projection.");
            Assert.That(finalRoom.Status, Is.EqualTo(DetailRoomStatus.Pending));
            Assert.That(finalRoom.IsVerified, Is.False);
            Assert.That(finalRoom.ModerationStatus, Is.EqualTo(ModerationStatus.Pending));
            Assert.That(finalRoom.Title, Is.EqualTo("Chủ trọ vừa chỉnh sửa lại tin"));
        });
    }

    [Test]
    public async Task InMemory_DelayedHideRejected_AfterResubmitAndApprove_PreservesNewlyApprovedProjection()
    {
        var landlordId = Guid.NewGuid();
        var moderatorId = Guid.NewGuid();
        var roomRepo = new InMemoryRoomRepository();
        var listingSink = new InMemoryRoomListingRepository();
        var moderationRepo = new InMemoryRoomModerationRepository(roomRepo);
        var synchronizer = new InMemoryRoomModerationProjectionSynchronizer(roomRepo, listingSink);

        var room = CreatePendingRoom("room-inmem-delayed-reject", "campus-ictu", landlordId);
        await roomRepo.CreateAsync(room);

        // 1. Admin rejects room (captures staleRejectSyncId)
        var toReject = (await moderationRepo.GetByIdForModerationAsync(room.Id))!;
        toReject.Reject(moderatorId, "Ảnh chưa đủ sáng", DateTimeOffset.UtcNow);
        await moderationRepo.SaveModerationAsync(toReject);
        var staleRejectSyncId = toReject.PendingSyncId;

        // 2. Landlord edits & resubmits -> Admin approves -> publishes public projection
        var toResubmit = (await roomRepo.GetByIdAsync(room.Id))!;
        toResubmit.ResetModerationForResubmission(DateTimeOffset.UtcNow.AddMinutes(1));
        await roomRepo.UpdateAsync(toResubmit);

        var toApprove = (await moderationRepo.GetByIdForModerationAsync(room.Id))!;
        toApprove.Approve(moderatorId, DateTimeOffset.UtcNow.AddMinutes(2));
        await moderationRepo.SaveModerationAsync(toApprove);
        await synchronizer.PublishApprovedAsync(toApprove, toApprove.PendingSyncId);
        await synchronizer.CompleteSyncAsync(toApprove.Id, toApprove.PendingSyncId, isPublication: true);

        // 3. Delayed HideRejectedAsync from the old rejection arrives -> MUST be a no-op
        var hiddenCampuses = await synchronizer.HideRejectedAsync(toReject, staleRejectSyncId);
        var publicListing = listingSink.GetById(room.Id);

        Assert.Multiple(() =>
        {
            Assert.That(hiddenCampuses, Is.Empty);
            Assert.That(publicListing, Is.Not.Null);
            Assert.That(publicListing!.IsDisplayable, Is.True);
            Assert.That(listingSink.GetProjectionVersion(room.Id), Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task UnpublishListing_ExcludesRoomFromPendingModerationQueueAndBlocksAdminApproveWith409()
    {
        var landlord = await RegisterAndLoginAsync("landlord.unpub@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await CreateAdminSessionAsync("admin.unpub@ictu.edu.vn");

        var room = CreatePendingRoom("room-to-unpublish", "campus-ictu", landlord.UserId);
        _factory.RoomRepository.Upsert(room);

        // 1. Admin approves room -> published
        var approveRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/admin/rooms/room-to-unpublish/approve", adminToken);
        Assert.That(approveRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 2. Landlord unpublishes room -> 204 NoContent, ModerationStatus = Unpublished
        var unpublishRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/v1/landlord/listings/room-to-unpublish/unpublish",
            landlord.AccessToken);
        Assert.That(unpublishRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        // 3. Unpublished room MUST NOT appear in pending moderation queue and MUST NOT be approvable by Admin
        var pendingRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/admin/rooms/pending?campusId=campus-ictu", adminToken);
        var pendingPage = (await pendingRes.Content.ReadFromJsonAsync<PagedResult<PendingRoomModerationDto>>())!;
        var reApproveRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/admin/rooms/room-to-unpublish/approve", adminToken);
        var storedAfterUnpublish = (await _factory.RoomRepository.GetByIdAsync("room-to-unpublish"))!;

        Assert.Multiple(() =>
        {
            Assert.That(pendingPage.Items.Any(x => x.Id == "room-to-unpublish"), Is.False);
            Assert.That(reApproveRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(storedAfterUnpublish.ModerationStatus, Is.EqualTo(ModerationStatus.Unpublished));
            Assert.That(storedAfterUnpublish.IsVerified, Is.False);
            Assert.That(storedAfterUnpublish.IsDisplayable, Is.False);
        });
    }

    [Test]
    public async Task ApproveRoom_WhenMissingCoordinatesOrCampusId_Returns400AndKeepsRoomPending()
    {
        var landlord = await RegisterAndLoginAsync("landlord.nocoords@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await CreateAdminSessionAsync("admin.nocoords@ictu.edu.vn");

        var missingCoordsRoom = CreatePendingRoom("room-missing-coords", "campus-ictu", landlord.UserId);
        missingCoordsRoom.Latitude = null;
        missingCoordsRoom.Longitude = null;
        _factory.RoomRepository.Upsert(missingCoordsRoom);

        var approveRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            "/api/v1/admin/rooms/room-missing-coords/approve",
            adminToken);

        var persisted = (await _factory.RoomRepository.GetByIdAsync("room-missing-coords"))!;
        var pendingRes = await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/v1/admin/rooms/pending?campusId=campus-ictu",
            adminToken);
        var pendingPage = (await pendingRes.Content.ReadFromJsonAsync<PagedResult<PendingRoomModerationDto>>())!;

        Assert.Multiple(() =>
        {
            Assert.That(approveRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(persisted.ModerationStatus, Is.EqualTo(ModerationStatus.Pending));
            Assert.That(persisted.IsVerified, Is.False);
            Assert.That(persisted.IsDisplayable, Is.False);
            Assert.That(pendingPage.Items.Any(x => x.Id == "room-missing-coords"), Is.True);
        });
    }

    [TestCase("campus-ictu")]
    [TestCase(null)]
    public async Task CreateListingApi_ThenPendingQueue_ThenApprove_PublishesToPublicSearchWithoutTouchingRepository(string? explicitCampusId)
    {
        var landlord = await RegisterAndLoginAsync($"landlord.e2e.{explicitCampusId ?? "default"}@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await CreateAdminSessionAsync($"admin.e2e.{explicitCampusId ?? "default"}@ictu.edu.vn");

        // 1. Landlord creates a listing via HTTP API (NO direct repository manipulation)
        using var createForm = CreateMultipartListingForm("Phòng trọ tạo qua API cần duyệt", includeNewPhotos: true, campusId: explicitCampusId);
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings") { Content = createForm };
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var createRes = await _client.SendAsync(createReq);
        Assert.That(createRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = (await createRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        // 2. Listing appears in pending moderation queue for campus-ictu
        var pendingRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/admin/rooms/pending?campusId=campus-ictu", adminToken);
        Assert.That(pendingRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var pendingPage = (await pendingRes.Content.ReadFromJsonAsync<PagedResult<PendingRoomModerationDto>>())!;

        // 3. Admin approves listing via HTTP API -> 200 OK
        var approveRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/admin/rooms/{created.ListingId}/approve", adminToken);
        Assert.That(approveRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var decision = (await approveRes.Content.ReadFromJsonAsync<RoomModerationDecisionDto>())!;

        // 4. Listing immediately appears in public campus search AND has public RoomListing projection
        var publicRes = await _client.GetAsync("/api/v1/rooms?campusId=campus-ictu");
        Assert.That(publicRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var publicPage = (await publicRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;
        var projectedListing = _factory.RoomListingRepository.GetById(created.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(pendingPage.Items.Select(x => x.Id), Does.Contain(created.ListingId));
            Assert.That(decision.CampusId, Is.EqualTo("campus-ictu"));
            Assert.That(decision.ModerationStatus, Is.EqualTo(ModerationStatus.Approved));
            Assert.That(decision.IsVerified, Is.True);
            Assert.That(publicPage.Items.Select(x => x.Id), Does.Contain(created.ListingId));
            Assert.That(projectedListing, Is.Not.Null);
            Assert.That(projectedListing!.IsDisplayable, Is.True);
        });
    }

    [Test]
    public void ModerationDiRegistration_ResolvesInMemoryWithoutCosmosAndCosmosInCosmosMode()
    {
        // 1. InMemory mode: must resolve cleanly WITHOUT AuthWebApplicationFactory overrides and WITHOUT CosmosClient
        var inMemoryConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CosmosDb:AccountEndpoint"] = "in-memory",
                ["CosmosDb:DatabaseName"] = "InMemoryTestDb",
                ["Jwt:Issuer"] = AuthWebApplicationFactory.TestIssuer,
                ["Jwt:Audience"] = AuthWebApplicationFactory.TestAudience,
                ["Jwt:Secret"] = AuthWebApplicationFactory.TestJwtSecret
            })
            .Build();

        var inMemoryServices = new ServiceCollection();
        inMemoryServices.AddLogging();
        inMemoryServices
            .AddApplicationUseCases()
            .AddOutboundAdapters(inMemoryConfig)
            .AddRoomDetailServices(inMemoryConfig)
            .AddRoomModerationServices(inMemoryConfig);

        using (var inMemoryProvider = inMemoryServices.BuildServiceProvider())
        using (var scope = inMemoryProvider.CreateScope())
        {
            var modRepo = scope.ServiceProvider.GetRequiredService<IRoomModerationRepository>();
            var sync = scope.ServiceProvider.GetRequiredService<IRoomModerationProjectionSynchronizer>();
            var approveUseCase = scope.ServiceProvider.GetRequiredService<IApproveRoomListingUseCase>();
            var rejectUseCase = scope.ServiceProvider.GetRequiredService<IRejectRoomListingUseCase>();
            var removeUseCase = scope.ServiceProvider.GetRequiredService<IRemoveReportedListingUseCase>();

            Assert.Multiple(() =>
            {
                Assert.That(modRepo, Is.TypeOf<InMemoryRoomModerationRepository>());
                Assert.That(sync, Is.TypeOf<InMemoryRoomModerationProjectionSynchronizer>());
                Assert.That(approveUseCase, Is.TypeOf<ApproveRoomListingUseCase>());
                Assert.That(rejectUseCase, Is.TypeOf<RejectRoomListingUseCase>());
                Assert.That(removeUseCase, Is.TypeOf<RemoveReportedListingUseCase>());
            });
        }

        // 2. Cosmos mode: must resolve CosmosRoomModerationRepository + CosmosRoomModerationProjectionSynchronizer
        var cosmosConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CosmosDb:AccountEndpoint"] = "https://localhost:8081/",
                ["CosmosDb:AuthKey"] = "C2y6yDjf5/R+ob0N8A7Cgv30VRDJIWEHLM+4QDU5DE2nQ9nDuVTqobD4b8mGGyPMbIZnqyMsEcaGQy67XIw/Jw==",
                ["CosmosDb:DatabaseName"] = "RoomToRentRadarDb",
                ["CosmosDb:IsEmulator"] = "true",
                ["Jwt:Issuer"] = AuthWebApplicationFactory.TestIssuer,
                ["Jwt:Audience"] = AuthWebApplicationFactory.TestAudience,
                ["Jwt:Secret"] = AuthWebApplicationFactory.TestJwtSecret
            })
            .Build();

        var cosmosServices = new ServiceCollection();
        cosmosServices.AddLogging();
        cosmosServices
            .AddApplicationUseCases()
            .AddOutboundAdapters(cosmosConfig)
            .AddRoomDetailServices(cosmosConfig)
            .AddRoomModerationServices(cosmosConfig);

        using (var cosmosProvider = cosmosServices.BuildServiceProvider())
        using (var scope = cosmosProvider.CreateScope())
        {
            var modRepo = scope.ServiceProvider.GetRequiredService<IRoomModerationRepository>();
            var sync = scope.ServiceProvider.GetRequiredService<IRoomModerationProjectionSynchronizer>();
            var approveUseCase = scope.ServiceProvider.GetRequiredService<IApproveRoomListingUseCase>();
            var rejectUseCase = scope.ServiceProvider.GetRequiredService<IRejectRoomListingUseCase>();
            var removeUseCase = scope.ServiceProvider.GetRequiredService<IRemoveReportedListingUseCase>();

            Assert.Multiple(() =>
            {
                Assert.That(modRepo, Is.TypeOf<CosmosRoomModerationRepository>());
                Assert.That(sync, Is.TypeOf<CosmosRoomModerationProjectionSynchronizer>());
                Assert.That(approveUseCase, Is.TypeOf<ApproveRoomListingUseCase>());
                Assert.That(rejectUseCase, Is.TypeOf<RejectRoomListingUseCase>());
                Assert.That(removeUseCase, Is.TypeOf<RemoveReportedListingUseCase>());
            });
        }
    }

    [Test]
    public async Task RemoveReportedListing_Authorization_Returns401ForAnonymous403ForStudentAndLandlordAnd200ForAdmin()
    {
        var student = await RegisterAndLoginAsync("student.remove.rbac@ictu.edu.vn", "STUDENT");
        var landlord = await RegisterAndLoginAsync("landlord.remove.rbac@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await CreateAdminSessionAsync("admin.remove.rbac@ictu.edu.vn");

        var room = CreatePendingRoom("room-remove-rbac", "campus-ictu", landlord.UserId);
        room.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);
        _factory.RoomRepository.Upsert(room);

        var payload = new RemoveReportedListingRequest("Tin đăng có dấu hiệu lừa đảo");

        var anonRes = await _client.PostAsJsonAsync($"/api/v1/admin/rooms/{room.Id}/remove", payload);
        var studentRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/admin/rooms/{room.Id}/remove", student.AccessToken, payload);
        var landlordRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/admin/rooms/{room.Id}/remove", landlord.AccessToken, payload);
        var adminRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/admin/rooms/{room.Id}/remove", adminToken, payload);

        Assert.Multiple(() =>
        {
            Assert.That(anonRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(studentRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(landlordRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(adminRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [Test]
    public async Task RemoveReportedListing_EndToEnd_HidesFromPublicSearchAndDetailsClosesAllPendingReportsInvalidatesCacheAndBlocksLandlordEdit()
    {
        var student1 = await RegisterAndLoginAsync("student1.remove.e2e@ictu.edu.vn", "STUDENT");
        var student2 = await RegisterAndLoginAsync("student2.remove.e2e@ictu.edu.vn", "STUDENT");
        var landlord = await RegisterAndLoginAsync("landlord.remove.e2e@ictu.edu.vn", "LANDLORD");
        var (adminId, adminToken) = await CreateAdminSessionAsync("admin.remove.e2e@ictu.edu.vn");

        // 1. Landlord creates a listing and Admin approves it so it is live in public search & details
        using var createForm = CreateMultipartListingForm("Phòng trọ đang hiển thị bị báo cáo");
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings") { Content = createForm };
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var createRes = await _client.SendAsync(createReq);
        Assert.That(createRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = (await createRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        var approveRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/admin/rooms/{created.ListingId}/approve", adminToken);
        Assert.That(approveRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 2. Two students submit reports; one stays Pending, one transitions to InReview
        var rep1Res = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{created.ListingId}/reports",
            student1.AccessToken,
            new SubmitListingReportRequest(ReportReason.SuspectedScam, "Yêu cầu chuyển cọc trước khi xem phòng"));
        Assert.That(rep1Res.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var rep2Res = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{created.ListingId}/reports",
            student2.AccessToken,
            new SubmitListingReportRequest(ReportReason.InaccurateInfo, "Địa chỉ không có thật"));
        Assert.That(rep2Res.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var rep2Dto = (await rep2Res.Content.ReadFromJsonAsync<ListingReportSubmittedDto>())!;

        var reviewInProgressRes = await SendAuthorizedAsync(
            HttpMethod.Patch,
            $"/api/v1/moderation/reports/{rep2Dto.ReportId}",
            adminToken,
            new ReviewListingReportRequest(created.ListingId, ReportStatus.InReview, "Đang xác minh"));
        Assert.That(reviewInProgressRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 3. Prime public campus search cache AND confirm GET /api/v1/rooms/{id} returns 200 OK before removal
        var publicBeforeRes = await _client.GetAsync("/api/v1/rooms?campusId=campus-ictu");
        Assert.That(publicBeforeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var publicBefore = (await publicBeforeRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;
        Assert.That(publicBefore.Items.Select(x => x.Id), Does.Contain(created.ListingId));

        var detailV1Before = await _client.GetAsync($"/api/v1/rooms/{created.ListingId}");
        Assert.That(detailV1Before.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 4. Admin removes the reported listing
        const string reason = "Xác nhận tin đăng giả mạo và yêu cầu cọc trái phép";
        var removeRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{created.ListingId}/remove",
            adminToken,
            new RemoveReportedListingRequest($"  {reason}  "));
        Assert.That(removeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var removeDto = (await removeRes.Content.ReadFromJsonAsync<RemoveReportedListingResultDto>())!;

        // 5. Immediately hidden from GET /api/v1/rooms (cache invalidated) AND GET /api/v1/rooms/{id} + GET /api/rooms/{id}
        var publicAfterRes = await _client.GetAsync("/api/v1/rooms?campusId=campus-ictu");
        var publicAfter = (await publicAfterRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;
        var detailV1After = await _client.GetAsync($"/api/v1/rooms/{created.ListingId}");
        var detailLegacyAfter = await _client.GetAsync($"/api/rooms/{created.ListingId}");
        var projectedAfter = _factory.RoomListingRepository.GetById(created.ListingId);
        var persistedRoom = await _factory.RoomRepository.GetByIdAsync(created.ListingId);

        // 6. All open reports for this room are now Resolved with admin audit & removalReason
        var pendingReportsRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/moderation/reports?status=Pending", adminToken);
        var pendingReports = (await pendingReportsRes.Content.ReadFromJsonAsync<PagedResult<ModerationReportItemDto>>())!;
        var inReviewReportsRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/moderation/reports?status=InReview", adminToken);
        var inReviewReports = (await inReviewReportsRes.Content.ReadFromJsonAsync<PagedResult<ModerationReportItemDto>>())!;
        var resolvedReportsRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/moderation/reports?status=Resolved", adminToken);
        var resolvedReports = (await resolvedReportsRes.Content.ReadFromJsonAsync<PagedResult<ModerationReportItemDto>>())!;
        var resolvedForRoom = resolvedReports.Items.Where(r => r.RoomId == created.ListingId).ToList();

        // 7. Landlord is BLOCKED from editing/resubmitting removed listing -> 409 Conflict
        using var updateForm = CreateMultipartListingForm("Chủ trọ cố tình sửa tin đã bị gỡ", includeNewPhotos: false);
        using var updateReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/landlord/listings/{created.ListingId}") { Content = updateForm };
        updateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var landlordEditRes = await _client.SendAsync(updateReq);

        // 8. Re-calling remove on an already Removed listing -> 409 Conflict
        var duplicateRemoveRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{created.ListingId}/remove",
            adminToken,
            new RemoveReportedListingRequest("Gỡ lần hai"));

        Assert.Multiple(() =>
        {
            Assert.That(removeDto.RoomId, Is.EqualTo(created.ListingId));
            Assert.That(removeDto.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(removeDto.IsVerified, Is.False);
            Assert.That(removeDto.IsPublished, Is.False);
            Assert.That(removeDto.RemovalReason, Is.EqualTo(reason));
            Assert.That(removeDto.RemovedByAdminId, Is.EqualTo(adminId));
            Assert.That(removeDto.ResolvedReportsCount, Is.EqualTo(2));

            Assert.That(persistedRoom, Is.Not.Null);
            Assert.That(persistedRoom!.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(persistedRoom.RemovalReason, Is.EqualTo(reason));
            Assert.That(persistedRoom.RemovedByAdminId, Is.EqualTo(adminId));
            Assert.That(persistedRoom.RemovedAtUtc, Is.Not.Null);

            Assert.That(publicAfter.Items.Any(x => x.Id == created.ListingId), Is.False);
            Assert.That(detailV1After.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(detailLegacyAfter.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(projectedAfter!.IsDisplayable, Is.False);

            Assert.That(pendingReports.Items.Any(r => r.RoomId == created.ListingId), Is.False);
            Assert.That(inReviewReports.Items.Any(r => r.RoomId == created.ListingId), Is.False);
            Assert.That(resolvedForRoom, Has.Count.EqualTo(2));
            Assert.That(resolvedForRoom, Has.All.Matches<ModerationReportItemDto>(r =>
                r.Status == ReportStatus.Resolved &&
                r.ReviewedByUserId == adminId &&
                r.ReviewedAtUtc.HasValue &&
                r.ResolutionNote != null &&
                r.ResolutionNote.Contains(reason, StringComparison.Ordinal)));

            Assert.That(landlordEditRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(duplicateRemoveRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        });
    }

    [Test]
    public async Task RemoveReportedListing_ValidationAndErrorCodes_Returns400OnInvalidReasonAnd404OnMissingRoom()
    {
        var (_, adminToken) = await CreateAdminSessionAsync("admin.remove.validation@ictu.edu.vn");
        var room = CreatePendingRoom("room-remove-val", "campus-ictu", Guid.NewGuid());
        room.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);
        _factory.RoomRepository.Upsert(room);

        var emptyRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/admin/rooms/{room.Id}/remove", adminToken, new RemoveReportedListingRequest("   "));
        var shortRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/admin/rooms/{room.Id}/remove", adminToken, new RemoveReportedListingRequest("1234"));
        var longRes = await SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/admin/rooms/{room.Id}/remove", adminToken, new RemoveReportedListingRequest(new string('a', 501)));
        var missingRes = await SendAuthorizedAsync(HttpMethod.Post, "/api/v1/admin/rooms/non-existent-room-rm/remove", adminToken, new RemoveReportedListingRequest("Tin đăng không tồn tại"));

        Assert.Multiple(() =>
        {
            Assert.That(emptyRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(shortRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(longRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(missingRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task RemoveReportedListing_WhenInFlightPublishResumesAndCrashesBeforeCompensation_RemainsHiddenFromExploreAndDetails()
    {
        var landlord = await RegisterAndLoginAsync("landlord.p1.crash@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await CreateAdminSessionAsync("admin.p1.crash@ictu.edu.vn");

        var room = CreatePendingRoom("room-p1-crash-recovery", "campus-ictu", landlord.UserId);
        _factory.RoomRepository.Upsert(room);

        // Persist Approved moderation state with a pending publication syncId, WITHOUT writing projection yet.
        using var scope = _factory.Services.CreateScope();
        var moderationRepository = scope.ServiceProvider.GetRequiredService<IRoomModerationRepository>();
        var projectionSynchronizer = scope.ServiceProvider.GetRequiredService<IRoomModerationProjectionSynchronizer>();

        var approvedRoom = (await moderationRepository.GetByIdForModerationAsync(room.Id))!;
        approvedRoom.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);
        await moderationRepository.SaveModerationAsync(approvedRoom);
        var publishSyncId = approvedRoom.PendingSyncId;
        Assert.That(_factory.RoomListingRepository.GetById(room.Id), Is.Null);

        var publishReachedUpsert = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStalePublish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        _factory.RoomListingRepository.BeforeUpsertHook = async (_, _) =>
        {
            publishReachedUpsert.TrySetResult();
            await releaseStalePublish.Task;
        };
        _factory.RoomListingRepository.AfterUpsertHook = (_, _) =>
            throw new IOException("Simulated publish worker crash before compensation.");

        try
        {
            // 1. Start in-flight publication intent (allocates sequence = 1) and pause right before writing projection.
            var stalePublishTask = projectionSynchronizer.PublishApprovedAsync(approvedRoom, publishSyncId);
            await publishReachedUpsert.Task;

            // 2. Admin removes the listing via HTTP API -> creates hidden removed tombstone at sequence = 2.
            var removeRes = await SendAuthorizedAsync(
                HttpMethod.Post,
                $"/api/v1/admin/rooms/{room.Id}/remove",
                adminToken,
                new RemoveReportedListingRequest("Tin đăng vi phạm bị admin gỡ khi publish đang treo"));
            Assert.That(removeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            Assert.Multiple(() =>
            {
                Assert.That(_factory.RoomListingRepository.IsRemovedTombstone(room.Id), Is.True);
                Assert.That(_factory.RoomListingRepository.GetProjectionVersion(room.Id), Is.EqualTo(2));
                Assert.That(_factory.RoomListingRepository.GetById(room.Id)?.IsDisplayable, Is.False);
            });

            // 3. Stale publish resumes, attempts UpsertAsync(seq = 1), and crashes before compensation runs.
            releaseStalePublish.TrySetResult();
            Assert.ThrowsAsync<IOException>(async () => await stalePublishTask);
        }
        finally
        {
            _factory.RoomListingRepository.BeforeUpsertHook = null;
            _factory.RoomListingRepository.AfterUpsertHook = null;
        }

        // 4. Verify the removed listing remains completely hidden from Explore/Search and Detail endpoints.
        var exploreRes = await _client.GetAsync("/api/v1/rooms?campusId=campus-ictu");
        Assert.That(exploreRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var explorePage = (await exploreRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;
        var detailV1Res = await _client.GetAsync($"/api/v1/rooms/{room.Id}");
        var detailLegacyRes = await _client.GetAsync($"/api/rooms/{room.Id}");

        Assert.Multiple(() =>
        {
            Assert.That(explorePage.Items.Any(item => item.Id == room.Id), Is.False);
            Assert.That(detailV1Res.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(detailLegacyRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(_factory.RoomListingRepository.IsRemovedTombstone(room.Id), Is.True);
            Assert.That(_factory.RoomListingRepository.GetProjectionVersion(room.Id), Is.EqualTo(2));
            Assert.That(_factory.RoomListingRepository.GetById(room.Id)?.IsDisplayable, Is.False);
        });
    }

    [Test]
    public async Task SubmitReport_And_RemoveReportedListing_ConcurrentHttpRequests_NeverLeavePendingReport()
    {
        var student = await RegisterAndLoginAsync("student.race.report@ictu.edu.vn", "STUDENT");
        var landlord = await RegisterAndLoginAsync("landlord.race.report@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await CreateAdminSessionAsync("admin.race.report@ictu.edu.vn");

        // Phase 1: Deterministic TOCTOU barrier — pause report write until admin removal completes.
        var barrierRoom = CreatePendingRoom("room-report-toctou-barrier", "campus-ictu", landlord.UserId);
        barrierRoom.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);
        _factory.RoomRepository.Upsert(barrierRoom);

        var reportContainer = (InMemoryCosmosContainer<ListingReportDocument>)_factory.CosmosDb.ListingReports;
        var submitReachedBatchWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSubmitBatchWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hookedOnce = false;

        reportContainer.OnBeforeBatchAsync = async ops =>
        {
            if (!hookedOnce && ops.Any(op => op.Type == CosmosBatchOperationType.Create))
            {
                hookedOnce = true;
                submitReachedBatchWrite.TrySetResult();
                await releaseSubmitBatchWrite.Task;
            }
        };

        HttpResponseMessage barrierSubmitRes;
        HttpResponseMessage barrierRemoveRes;
        try
        {
            var submitTask = SendAuthorizedAsync(
                HttpMethod.Post,
                $"/api/v1/rooms/{barrierRoom.Id}/reports",
                student.AccessToken,
                new SubmitListingReportRequest(ReportReason.SuspectedScam, "Báo cáo gặp TOCTOU"));

            await submitReachedBatchWrite.Task;

            barrierRemoveRes = await SendAuthorizedAsync(
                HttpMethod.Post,
                $"/api/v1/admin/rooms/{barrierRoom.Id}/remove",
                adminToken,
                new RemoveReportedListingRequest("Gỡ tin đồng thời với báo cáo"));

            releaseSubmitBatchWrite.TrySetResult();
            barrierSubmitRes = await submitTask;
        }
        finally
        {
            reportContainer.OnBeforeBatchAsync = null;
        }

        Assert.Multiple(() =>
        {
            Assert.That(barrierRemoveRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(barrierSubmitRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        });

        var barrierDto = (await barrierSubmitRes.Content.ReadFromJsonAsync<ListingReportSubmittedDto>())!;
        Assert.That(barrierDto.Status, Is.EqualTo(ReportStatus.Resolved));

        // Phase 2: Multi-round concurrent HTTP race between report submission and admin removal.
        // Use a distinct student account per round so per-user report submission rate limits do not interfere.
        for (var round = 0; round < 6; round++)
        {
            var roundStudent = await RegisterAndLoginAsync($"student.race.report.{round}@ictu.edu.vn", "STUDENT");
            var raceRoom = CreatePendingRoom($"room-report-race-{round}", "campus-ictu", landlord.UserId);
            raceRoom.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);
            _factory.RoomRepository.Upsert(raceRoom);

            var submitTask = SendAuthorizedAsync(
                HttpMethod.Post,
                $"/api/v1/rooms/{raceRoom.Id}/reports",
                roundStudent.AccessToken,
                new SubmitListingReportRequest(ReportReason.InaccurateInfo, $"Concurrent round {round}"));

            var removeTask = SendAuthorizedAsync(
                HttpMethod.Post,
                $"/api/v1/admin/rooms/{raceRoom.Id}/remove",
                adminToken,
                new RemoveReportedListingRequest($"Admin remove concurrent round {round}"));

            var responses = await Task.WhenAll(submitTask, removeTask);
            Assert.Multiple(() =>
            {
                Assert.That(responses[1].StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(responses[0].StatusCode, Is.AnyOf(HttpStatusCode.Created, HttpStatusCode.NotFound));
            });
        }

        // Verify ZERO open (Pending / InReview) reports remain across all removed rooms.
        var pendingQueueRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/moderation/reports?status=Pending&pageSize=100", adminToken);
        var inReviewQueueRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/moderation/reports?status=InReview&pageSize=100", adminToken);
        var pendingQueue = (await pendingQueueRes.Content.ReadFromJsonAsync<PagedResult<ModerationReportItemDto>>())!;
        var inReviewQueue = (await inReviewQueueRes.Content.ReadFromJsonAsync<PagedResult<ModerationReportItemDto>>())!;

        Assert.Multiple(() =>
        {
            Assert.That(pendingQueue.Items.Where(r => r.RoomId.StartsWith("room-report-", StringComparison.Ordinal)), Is.Empty);
            Assert.That(inReviewQueue.Items.Where(r => r.RoomId.StartsWith("room-report-", StringComparison.Ordinal)), Is.Empty);
        });
    }

    [Test]
    public void DefaultAppSettings_DevSeedIsDisabledAndContainsNoHardcodedAdminCredentials()
    {
        var bootstrapDir = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..", "src", "RoomToRentRadar.Bootstrap"));

        var config = new ConfigurationBuilder()
            .SetBasePath(bootstrapDir)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile("appsettings.Development.json", optional: false)
            .Build();

        Assert.Multiple(() =>
        {
            Assert.That(bool.TryParse(config["DevSeed:Enabled"], out var enabled) && enabled, Is.False);
            Assert.That(config["DevSeed:AdminEmail"], Is.Null.Or.Empty);
            Assert.That(config["DevSeed:AdminPassword"], Is.Null.Or.Empty);
        });
    }

    [Test]
    public async Task RemoveReportedListing_BlocksLandlordGalleryUploadDeleteAndReorderWith409AndPreservesPhotos()
    {
        var landlord = await RegisterAndLoginAsync("landlord.gallery.rm@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await CreateAdminSessionAsync("admin.gallery.rm@ictu.edu.vn");

        var room = CreatePendingRoom("room-gallery-removed-409", "campus-ictu", landlord.UserId);
        room.Approve(Guid.NewGuid(), DateTimeOffset.UtcNow);
        _factory.RoomRepository.Upsert(room);

        // Upload 2 photos while room is active so gallery has real photos to preserve.
        static MultipartFormDataContent CreatePhotoUpload(string fileName)
        {
            var form = new MultipartFormDataContent();
            var content = new ByteArrayContent(OnePixelPng);
            content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(content, "file", fileName);
            return form;
        }

        using var uploadForm1 = CreatePhotoUpload("p1.png");
        using var uploadReq1 = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/rooms/{room.Id}/gallery/photos") { Content = uploadForm1 };
        uploadReq1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var uploadRes1 = await _client.SendAsync(uploadReq1);
        Assert.That(uploadRes1.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var photo1 = (await uploadRes1.Content.ReadFromJsonAsync<RoomPhotoDto>())!;

        using var uploadForm2 = CreatePhotoUpload("p2.png");
        using var uploadReq2 = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/rooms/{room.Id}/gallery/photos") { Content = uploadForm2 };
        uploadReq2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var uploadRes2 = await _client.SendAsync(uploadReq2);
        Assert.That(uploadRes2.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var photo2 = (await uploadRes2.Content.ReadFromJsonAsync<RoomPhotoDto>())!;

        using var scope = _factory.Services.CreateScope();
        var photoRepo = scope.ServiceProvider.GetRequiredService<IRoomPhotoRepository>();
        var photosBefore = await photoRepo.GetByRoomIdAsync(room.Id);
        var expectedPhotoIds = photosBefore.Select(p => p.Id).ToArray();

        // Admin removes the listing.
        var removeRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{room.Id}/remove",
            adminToken,
            new RemoveReportedListingRequest("Tin đăng vi phạm cần khóa chỉnh sửa ảnh"));
        Assert.That(removeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Landlord attempts Upload, Delete, and Reorder on the Removed listing -> all 3 must return 409 Conflict.
        using var blockedUploadForm = CreatePhotoUpload("p3.png");
        using var blockedUploadReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/rooms/{room.Id}/gallery/photos") { Content = blockedUploadForm };
        blockedUploadReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var blockedUploadRes = await _client.SendAsync(blockedUploadReq);

        var blockedDeleteRes = await SendAuthorizedAsync(
            HttpMethod.Delete,
            $"/api/v1/rooms/{room.Id}/gallery/photos/{photo1.Id}",
            landlord.AccessToken);

        var blockedReorderRes = await SendAuthorizedAsync(
            HttpMethod.Patch,
            $"/api/v1/rooms/{room.Id}/gallery/reorder",
            landlord.AccessToken,
            new ReorderRoomPhotosRequest(expectedPhotoIds.Reverse().ToArray(), photo2.Id));

        var photosAfter = await photoRepo.GetByRoomIdAsync(room.Id);

        Assert.Multiple(() =>
        {
            Assert.That(blockedUploadRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(blockedDeleteRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(blockedReorderRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(photosAfter.Select(p => p.Id), Is.EqualTo(expectedPhotoIds));
            Assert.That(photosAfter.Select(p => p.Id), Does.Contain(photo1.Id));
            Assert.That(photosAfter.Select(p => p.Id), Does.Contain(photo2.Id));
        });
    }

    private static Room CreatePendingRoom(string id, string campusId, Guid landlordId) =>
        new()
        {
            Id = id,
            CampusId = campusId,
            Title = $"Phòng trọ {id}",
            Description = "Phòng trọ sạch đẹp gần trường",
            Price = 1_800_000m,
            Deposit = 500_000m,
            Area = 22.0,
            RoomType = "BoardingRoom",
            Address = "Ngõ 89 Đường Z115, Quyết Thắng",
            ThumbnailUrl = "https://listing-images.test/thumb.png",
            ImageUrls = ["https://listing-images.test/1.png", "https://listing-images.test/2.png", "https://listing-images.test/3.png"],
            Latitude = 21.5865,
            Longitude = 105.8080,
            LandlordId = landlordId,
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = ModerationStatus.Pending,
            CreatedAt = DateTime.UtcNow
        };

    private static MultipartFormDataContent CreateMultipartListingForm(
        string title,
        bool includeNewPhotos = true,
        string? campusId = "campus-ictu")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(title), "title" },
            { new StringContent("1800000"), "monthlyRentVnd" },
            { new StringContent("500000"), "depositVnd" },
            { new StringContent("22"), "areaM2" },
            { new StringContent("BoardingRoom"), "roomType" },
            { new StringContent("Phòng khép kín đầy đủ tiện nghi"), "description" },
            { new StringContent("21.5865"), "latitude" },
            { new StringContent("105.8080"), "longitude" },
            { new StringContent("2"), "availableRoomCount" },
            { new StringContent("2"), "maxOccupants" },
            { new StringContent("19"), "provinceCode" },
            { new StringContent("01840"), "wardCode" },
            { new StringContent("Số 15 Ngõ 89 Đường Z115"), "streetAddress" },
            { new StringContent("""{"contactName":"Owner Moderation","contactPhone":"0901234567","landlordType":"Owner"}"""), "contactInformation" },
            { new StringContent("""{"washingMachineType":"Shared","bathroomType":"Private","kitchenType":"Private","parkingType":"Shared"}"""), "facilities" },
            { new StringContent("""{"accessHoursType":"Unrestricted","livesWithLandlord":false,"allowsPets":false,"allowsCooking":true,"visitorPolicy":"Allowed","tenantGenderPreference":"Any","minimumLeaseMonths":3,"paymentCycleMonths":1,"hasRentalContract":true}"""), "rentalRules" }
        };

        if (!string.IsNullOrWhiteSpace(campusId))
        {
            form.Add(new StringContent(campusId), "campusId");
        }

        if (includeNewPhotos)
        {
            for (var i = 1; i <= 3; i++)
            {
                var photoContent = new ByteArrayContent(OnePixelPng);
                photoContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                form.Add(photoContent, "photos", $"room-{i}.png");
            }
        }

        return form;
    }

    [Test]
    public async Task RemoveReportedListing_WhenTwoAdminsRaceOnSameReport_DismissedReportBlocksStaleRemoval()
    {
        var landlord = await RegisterAndLoginAsync("landlord.race.report@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync("student.race.report@ictu.edu.vn", "STUDENT");
        var (_, adminAToken) = await CreateAdminSessionAsync("adminA.race@ictu.edu.vn");
        var (_, adminBToken) = await CreateAdminSessionAsync("adminB.race@ictu.edu.vn");

        var room = new Room
        {
            Id = "room-race-report-01",
            CampusId = "campus-ictu",
            Title = "Phòng trọ đang hoạt động",
            Description = "Phòng đầy đủ nội thất gần cổng ICTU",
            Price = 2000000m,
            Area = 24,
            Address = "Ngõ 89 Z115",
            LandlordId = landlord.UserId,
            LandlordPhone = "0901234567",
            Status = DetailRoomStatus.Available,
            ModerationStatus = ModerationStatus.Approved,
            IsVerified = true,
            IsPublished = true
        };
        _factory.RoomRepository.Upsert(room);

        // Student submits a report
        var submitResp = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/reports",
            student.AccessToken,
            new SubmitListingReportRequest(ReportReason.InaccurateInfo, "Nghi ngờ sai giá"));
        Assert.That(submitResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        // Admin A and Admin B both fetch the pending queue and read the same report snapshot (ETag)
        var queueResp = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/moderation/reports?status=Pending", adminAToken);
        Assert.That(queueResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var queue = await queueResp.Content.ReadFromJsonAsync<PagedResult<ModerationReportItemDto>>();
        var staleReport = queue!.Items.Single(r => r.RoomId == room.Id);

        // Admin B reviews and dismisses the report as valid listing
        var dismissResp = await SendAuthorizedAsync(
            HttpMethod.Patch,
            $"/api/v1/moderation/reports/{Uri.EscapeDataString(staleReport.ReportId)}",
            adminBToken,
            new ReviewListingReportRequest(room.Id, ReportStatus.Dismissed, "Đã kiểm tra thực tế, tin hợp lệ", staleReport.ETag));
        Assert.That(dismissResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Admin A tries to remove the listing using stale reportId + stale ETag -> 409 Conflict
        var staleRemoveWithETag = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{room.Id}/remove",
            adminAToken,
            new RemoveReportedListingRequest("Gỡ tin từ báo cáo cũ", staleReport.ReportId, staleReport.ETag));
        Assert.That(staleRemoveWithETag.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        // Even without ETag, removing with an already-Dismissed reportId -> 409 Conflict
        var staleRemoveWithoutETag = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{room.Id}/remove",
            adminAToken,
            new RemoveReportedListingRequest("Gỡ tin từ báo cáo đã bác bỏ", staleReport.ReportId));
        Assert.That(staleRemoveWithoutETag.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        // Listing must remain published and publicly accessible
        var publicDetailResp = await _client.GetAsync($"/api/v1/rooms/{room.Id}");
        Assert.That(publicDetailResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task RemoveReportedListing_TrueConcurrentRaceWithDismiss_OnlyOneSucceedsAndDismissNeverRemovesListing()
    {
        var landlord = await RegisterAndLoginAsync("landlord.truerace@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync("student.truerace@ictu.edu.vn", "STUDENT");
        var (_, adminAToken) = await CreateAdminSessionAsync("adminA.truerace@ictu.edu.vn");
        var (_, adminBToken) = await CreateAdminSessionAsync("adminB.truerace@ictu.edu.vn");

        for (var iteration = 0; iteration < 5; iteration++)
        {
            var roomId = $"room-true-race-{iteration}";
            var room = new Room
            {
                Id = roomId,
                CampusId = "campus-ictu",
                Title = $"Phòng kiểm thử đồng thời #{iteration}",
                Description = "Phòng đầy đủ nội thất",
                Price = 2000000m,
                Area = 22,
                Address = "Ngõ 89 Z115",
                LandlordId = landlord.UserId,
                LandlordPhone = "0901234567",
                Status = DetailRoomStatus.Available,
                ModerationStatus = ModerationStatus.Approved,
                IsVerified = true,
                IsPublished = true
            };
            _factory.RoomRepository.Upsert(room);

            var report = ListingReport.Create(
                roomId,
                room.Title,
                landlord.UserId,
                student.UserId,
                ReportReason.SuspectedScam,
                $"Báo cáo đua đồng thời #{iteration}",
                DateTimeOffset.UtcNow);
            using (var scope = _factory.Services.CreateScope())
            {
                var reportRepo = scope.ServiceProvider.GetRequiredService<IListingReportRepository>();
                await reportRepo.AddAsync(report);
            }

            var queueResp = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/moderation/reports?status=Pending&page=1&pageSize=50", adminAToken);
            Assert.That(queueResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var queue = await queueResp.Content.ReadFromJsonAsync<PagedResult<ModerationReportItemDto>>();
            var targetReport = queue!.Items.Single(r => r.ReportId == report.Id);

            // Launch Admin A (Remove) and Admin B (Dismiss) truly concurrently using a barrier gate
            var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var adminARemoveTask = Task.Run(async () =>
            {
                await startGate.Task;
                return await SendAuthorizedAsync(
                    HttpMethod.Post,
                    $"/api/v1/admin/rooms/{roomId}/remove",
                    adminAToken,
                    new RemoveReportedListingRequest("Gỡ tin đăng đồng thời", targetReport.ReportId, targetReport.ETag));
            });

            var adminBDismissTask = Task.Run(async () =>
            {
                await startGate.Task;
                return await SendAuthorizedAsync(
                    HttpMethod.Patch,
                    $"/api/v1/moderation/reports/{Uri.EscapeDataString(targetReport.ReportId)}",
                    adminBToken,
                    new ReviewListingReportRequest(roomId, ReportStatus.Dismissed, "Bác bỏ báo cáo đồng thời", targetReport.ETag));
            });

            startGate.SetResult();
            await Task.WhenAll(adminARemoveTask, adminBDismissTask);

            var removeStatus = adminARemoveTask.Result.StatusCode;
            var dismissStatus = adminBDismissTask.Result.StatusCode;

            // Mutually exclusive: exactly one wins with 200 OK and the other loses with 409 Conflict
            Assert.That(
                (removeStatus == HttpStatusCode.OK && dismissStatus == HttpStatusCode.Conflict) ||
                (removeStatus == HttpStatusCode.Conflict && dismissStatus == HttpStatusCode.OK),
                Is.True,
                $"Iteration {iteration}: Expected mutually exclusive 200/409, got Remove={removeStatus}, Dismiss={dismissStatus}.");

            var publicResp = await _client.GetAsync($"/api/v1/rooms/{roomId}");
            if (dismissStatus == HttpStatusCode.OK)
            {
                // If Dismiss won, the listing MUST NOT be removed
                Assert.That(publicResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }
            else
            {
                // If Remove won, the listing MUST be hidden publicly
                Assert.That(publicResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            }
        }
    }

    [Test]
    public async Task GetAdminRoomDetail_ReturnsHiddenAndRemovedListingsForAdmin_WhileBlockingNonAdmin()
    {
        var landlord = await RegisterAndLoginAsync("landlord.admindetail@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync("student.admindetail@ictu.edu.vn", "STUDENT");
        var (adminId, adminToken) = await CreateAdminSessionAsync("admin.admindetail@ictu.edu.vn");

        var removedRoom = new Room
        {
            Id = "room-admin-detail-removed",
            CampusId = "campus-ictu",
            Title = "Phòng đã bị Admin gỡ",
            Description = "Mô tả phòng đã bị gỡ",
            Price = 1800000m,
            Area = 20,
            Address = "Đường Z115",
            LandlordId = landlord.UserId,
            LandlordPhone = "0912345678",
            Status = DetailRoomStatus.Available,
            ModerationStatus = ModerationStatus.Removed,
            IsVerified = false,
            IsPublished = false,
            RemovalReason = "Vi phạm chính sách lừa đảo",
            RemovedByAdminId = adminId,
            RemovedAtUtc = DateTimeOffset.UtcNow
        };
        _factory.RoomRepository.Upsert(removedRoom);

        // Public detail API must still return 404 (do not loosen public access)
        var publicResp = await _client.GetAsync($"/api/v1/rooms/{removedRoom.Id}");
        Assert.That(publicResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        // Non-admin (student) calling Admin detail API -> 403 Forbidden
        var studentResp = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/admin/rooms/{removedRoom.Id}", student.AccessToken);
        Assert.That(studentResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        // Admin calling Admin detail API -> 200 OK with full details & removal reason
        var adminResp = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/admin/rooms/{removedRoom.Id}", adminToken);
        Assert.That(adminResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var detail = await adminResp.Content.ReadFromJsonAsync<AdminRoomDetailDto>();
        Assert.Multiple(() =>
        {
            Assert.That(detail, Is.Not.Null);
            Assert.That(detail!.Id, Is.EqualTo(removedRoom.Id));
            Assert.That(detail.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(detail.RemovalReason, Is.EqualTo("Vi phạm chính sách lừa đảo"));
            Assert.That(detail.Title, Is.EqualTo("Phòng đã bị Admin gỡ"));
        });
    }

    private async Task<AuthSessionResponse> RegisterAndLoginAsync(string email, string role)
    {
        var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "StrongPassword123!", role));
        Assert.That(reg.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        return (await login.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
    }

    private async Task<(Guid AdminId, string AccessToken)> CreateAdminSessionAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();

        var adminUser = User.ProvisionAdminUser(
            EmailAddress.Create(email),
            "hashed-password",
            DateTimeOffset.UtcNow);

        await userRepository.AddAsync(adminUser);
        await unitOfWork.SaveChangesAsync();

        var token = tokenService.GenerateAccessToken(adminUser, DateTimeOffset.UtcNow).Token;
        return (adminUser.Id, token);
    }

    private Task<HttpResponseMessage> SendAuthorizedAsync(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(request);
    }
}
