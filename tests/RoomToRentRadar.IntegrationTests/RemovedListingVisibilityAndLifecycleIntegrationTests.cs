using System.Net;
using System.Net.Http.Json;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.IntegrationTests.Helpers;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public class RemovedListingVisibilityAndLifecycleIntegrationTests
{
    private AuthWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;
    private RemovedListingApiDriver _driver = null!;

    [SetUp]
    public void SetUp()
    {
        Environment.SetEnvironmentVariable("CosmosDb__AccountEndpoint", "in-memory");
        Environment.SetEnvironmentVariable("CosmosDb__DatabaseName", "IntegrationTestDb");

        _factory = new AuthWebApplicationFactory();
        _client = _factory.CreateClient();
        _driver = new RemovedListingApiDriver(_factory, _client);
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [TestCase(
        ListingPublicationMode.DirectPublishedFromDraft,
        TestName = "RemovedListing_DirectPublishedFromDraft_DisappearsFromExploreSearchMapGalleryAndDirectLink")]
    [TestCase(
        ListingPublicationMode.PendingModerationThenAdminApproved,
        TestName = "RemovedListing_PendingModerationThenAdminApproved_DisappearsFromExploreSearchMapGalleryAndDirectLink")]
    [TestCase(
        ListingPublicationMode.DirectPublishedThenAdminVerified,
        TestName = "RemovedListing_DirectPublishedThenAdminVerified_DisappearsFromExploreSearchMapGalleryAndDirectLink")]
    public async Task RemovedListing_DisappearsFromAllPublicSurfaces_AfterAdminRemoval(ListingPublicationMode publicationMode)
    {
        var suffix = publicationMode.ToString().ToLowerInvariant();
        var landlord = await _driver.RegisterAndLoginAsync($"landlord.t145.{suffix}@ictu.edu.vn", "LANDLORD");
        var student = await _driver.RegisterAndLoginAsync($"student.t145.{suffix}@ictu.edu.vn", "STUDENT");
        var (_, adminToken) = await _driver.CreateAdminSessionAsync($"admin.t145.{suffix}@ictu.edu.vn");

        var uniqueKeyword = $"T145Token{suffix}";
        var target = await _driver.CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            $"Phòng trọ {uniqueKeyword} gần cổng ICTU",
            publicationMode);
        var control = await _driver.CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            $"Phòng trọ đối chứng {uniqueKeyword} đang hoạt động",
            ListingPublicationMode.DirectPublishedFromDraft);

        var visibilityTarget = new VisibilityTarget(
            target.ListingId,
            control.ListingId,
            uniqueKeyword,
            RemovedListingApiDriver.EnclosingIctuPolygon(),
            ExpectedLiveCountBeforeRemoval: 2,
            ExpectedLiveCountAfterRemoval: 1);
        var probes = RemovedListingApiDriver.CreateAllPublicVisibilityProbes();

        foreach (var probe in probes)
        {
            await probe.AssertVisibleAsync(_driver, visibilityTarget);
        }

        await _driver.SubmitReportAsync(
            target.ListingId,
            student.AccessToken,
            ReportReason.SuspectedScam,
            "Tin đăng có dấu hiệu lừa đảo cọc");
        await _driver.RemoveListingAsync(
            target.ListingId,
            adminToken,
            "Xác minh tin đăng vi phạm chính sách nền tảng");

        foreach (var probe in probes)
        {
            await probe.AssertHiddenAsync(_driver, visibilityTarget);
        }

        Assert.Multiple(() =>
        {
            Assert.That(_factory.RoomListingRepository.IsRemovedTombstone(target.ListingId), Is.True);
            Assert.That(_factory.RoomListingRepository.GetById(target.ListingId)?.IsDisplayable, Is.False);
        });
    }

    [Test]
    public async Task RemovedListing_PublicDirectLinks_Return404ForAllRoles()
    {
        var landlord = await _driver.RegisterAndLoginAsync("landlord.t145.directlink@ictu.edu.vn", "LANDLORD");
        var student = await _driver.RegisterAndLoginAsync("student.t145.directlink@ictu.edu.vn", "STUDENT");
        var (_, adminToken) = await _driver.CreateAdminSessionAsync("admin.t145.directlink@ictu.edu.vn");

        var removedListing = await _driver.CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            "Phòng bị gỡ kiểm tra direct link",
            ListingPublicationMode.DirectPublishedFromDraft);
        await _driver.RemoveListingAsync(
            removedListing.ListingId,
            adminToken,
            "Tin đăng không đúng thực tế theo xác minh của quản trị viên");

        using var anonV1 = await _driver.GetAsync($"/api/v1/rooms/{removedListing.ListingId}");
        using var anonLegacy = await _driver.GetAsync($"/api/rooms/{removedListing.ListingId}");
        using var studentV1 = await _driver.SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/rooms/{removedListing.ListingId}", student.AccessToken);
        using var studentLegacy = await _driver.SendAuthorizedAsync(HttpMethod.Get, $"/api/rooms/{removedListing.ListingId}", student.AccessToken);
        using var landlordV1 = await _driver.SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/rooms/{removedListing.ListingId}", landlord.AccessToken);
        using var landlordLegacy = await _driver.SendAuthorizedAsync(HttpMethod.Get, $"/api/rooms/{removedListing.ListingId}", landlord.AccessToken);
        using var adminPublicV1 = await _driver.SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/rooms/{removedListing.ListingId}", adminToken);
        using var adminPublicLegacy = await _driver.SendAuthorizedAsync(HttpMethod.Get, $"/api/rooms/{removedListing.ListingId}", adminToken);

        Assert.Multiple(() =>
        {
            Assert.That(anonV1.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(anonLegacy.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(studentV1.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(studentLegacy.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(landlordV1.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(landlordLegacy.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(adminPublicV1.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(adminPublicLegacy.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task RemovedListing_IsExcludedFromSimilarRoomsOnUnavailableListing()
    {
        var landlord = await _driver.RegisterAndLoginAsync("landlord.t145.similar@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await _driver.CreateAdminSessionAsync("admin.t145.similar@ictu.edu.vn");

        var removedListing = await _driver.CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            "Phòng bị gỡ không xuất hiện ở SimilarRooms",
            ListingPublicationMode.DirectPublishedFromDraft);
        var controlListing = await _driver.CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            "Phòng đối chứng cho SimilarRooms",
            ListingPublicationMode.DirectPublishedFromDraft);

        var unavailableRoom = new Room
        {
            Id = "room-t145-unavailable-anchor",
            CampusId = "campus-ictu",
            Title = "Phòng đã cho thuê",
            Description = "Phòng đã có người thuê",
            Price = 1_900_000m,
            Deposit = 500_000m,
            Area = 22.0,
            RoomType = "BoardingRoom",
            Address = "Ngõ 89 Đường Z115",
            LandlordId = landlord.UserId,
            LandlordPhone = "0901234567",
            Status = DetailRoomStatus.Rented,
            ModerationStatus = ModerationStatus.Approved,
            IsVerified = true,
            IsPublished = true,
            Latitude = 21.5865,
            Longitude = 105.8080,
            CreatedAt = DateTime.UtcNow
        };
        _factory.RoomRepository.Upsert(unavailableRoom);

        await _driver.RemoveListingAsync(
            removedListing.ListingId,
            adminToken,
            "Tin đăng không đúng thực tế theo xác minh của quản trị viên");

        var unavailableDetail = await _driver.GetJsonAsync<RoomDetailsDto>($"/api/v1/rooms/{unavailableRoom.Id}");

        Assert.Multiple(() =>
        {
            Assert.That(unavailableDetail.IsAvailable, Is.False);
            Assert.That(unavailableDetail.SimilarRooms.Select(r => r.Id), Does.Not.Contain(removedListing.ListingId));
            Assert.That(unavailableDetail.SimilarRooms.Select(r => r.Id), Does.Contain(controlListing.ListingId));
        });
    }

    [Test]
    public async Task RemovedListing_AdminAuditDetail_RemainsAccessibleOnlyToAdmin()
    {
        var landlord = await _driver.RegisterAndLoginAsync("landlord.t145.audit@ictu.edu.vn", "LANDLORD");
        var student = await _driver.RegisterAndLoginAsync("student.t145.audit@ictu.edu.vn", "STUDENT");
        var (_, adminToken) = await _driver.CreateAdminSessionAsync("admin.t145.audit@ictu.edu.vn");

        var removedListing = await _driver.CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            "Phòng bị gỡ kiểm tra quyền audit",
            ListingPublicationMode.DirectPublishedFromDraft);

        const string removalReason = "Tin đăng không đúng thực tế theo xác minh của quản trị viên";
        await _driver.RemoveListingAsync(removedListing.ListingId, adminToken, removalReason);

        using var adminAuditRes = await _driver.SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/admin/rooms/{removedListing.ListingId}", adminToken);
        using var studentAuditRes = await _driver.SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/admin/rooms/{removedListing.ListingId}", student.AccessToken);
        using var landlordAuditRes = await _driver.SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/admin/rooms/{removedListing.ListingId}", landlord.AccessToken);
        var adminAuditDetail = (await adminAuditRes.Content.ReadFromJsonAsync<AdminRoomDetailDto>())!;

        Assert.Multiple(() =>
        {
            Assert.That(adminAuditRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(adminAuditDetail.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(adminAuditDetail.RemovalReason, Is.EqualTo(removalReason));
            Assert.That(studentAuditRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(landlordAuditRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task RemovedListing_LandlordSummary_ReportsRemovedHiddenAndCanPublishFalse()
    {
        var landlord = await _driver.RegisterAndLoginAsync("landlord.t145.summary@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await _driver.CreateAdminSessionAsync("admin.t145.summary@ictu.edu.vn");

        var listing = await _driver.CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            "Phòng trọ kiểm tra summary sau khi bị gỡ",
            ListingPublicationMode.DirectPublishedFromDraft);
        await _driver.RemoveListingAsync(listing.ListingId, adminToken, "Vi phạm quy định đăng tin nghiêm trọng");

        using var myListingsRes = await _driver.SendAuthorizedAsync(HttpMethod.Get, "/api/v1/landlord/listings", landlord.AccessToken);
        Assert.That(myListingsRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var myListings = (await myListingsRes.Content.ReadFromJsonAsync<List<LandlordListingSummaryResponse>>())!;
        var summary = myListings.Single(s => s.ListingId == listing.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(summary.ModerationState, Is.EqualTo("Removed"));
            Assert.That(summary.IsPubliclyVisible, Is.False);
            Assert.That(summary.IsVerified, Is.False);
            Assert.That(summary.CanPublish, Is.False);
        });
    }

    [Test]
    public async Task RemovedListing_LandlordMutations_AllReturn409ConflictAndPreserveRemovedState()
    {
        const string uniqueKeyword = "T145NoRepublish";
        const string removalReason = "Vi phạm quy định đăng tin nghiêm trọng";

        var landlord = await _driver.RegisterAndLoginAsync("landlord.t145.republish@ictu.edu.vn", "LANDLORD");
        var (adminId, adminToken) = await _driver.CreateAdminSessionAsync("admin.t145.republish@ictu.edu.vn");

        var listing = await _driver.CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            $"Phòng trọ {uniqueKeyword} bị cấm đăng lại",
            ListingPublicationMode.DirectPublishedFromDraft);

        var coverImageId = listing.Images?.FirstOrDefault(i => !i.Is360)?.Id
            ?? listing.CoverImageId
            ?? RoomPhoto.CreateDeterministicLegacyId(listing.ImageUrls[0]);

        await _driver.RemoveListingAsync(listing.ListingId, adminToken, removalReason);

        foreach (var mutation in RemovedListingApiDriver.CreateBlockedLandlordMutations())
        {
            using var response = await mutation.ExecuteAsync(_driver, landlord.AccessToken, listing, coverImageId);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), mutation.Name);
        }

        var visibilityTarget = new VisibilityTarget(
            listing.ListingId,
            ControlListingId: null,
            uniqueKeyword,
            RemovedListingApiDriver.EnclosingIctuPolygon(),
            ExpectedLiveCountBeforeRemoval: 1,
            ExpectedLiveCountAfterRemoval: 0);
        foreach (var probe in RemovedListingApiDriver.CreateAllPublicVisibilityProbes())
        {
            await probe.AssertHiddenAsync(_driver, visibilityTarget);
        }

        var storedRoom = await _factory.RoomRepository.GetByIdAsync(listing.ListingId);
        var projected = _factory.RoomListingRepository.GetById(listing.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(storedRoom, Is.Not.Null);
            Assert.That(storedRoom!.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(storedRoom.IsPublished, Is.False);
            Assert.That(storedRoom.IsVerified, Is.False);
            Assert.That(storedRoom.IsDisplayable, Is.False);
            Assert.That(storedRoom.RemovalReason, Is.EqualTo(removalReason));
            Assert.That(storedRoom.RemovedByAdminId, Is.EqualTo(adminId));
            Assert.That(storedRoom.RemovedAtUtc, Is.Not.Null);
            Assert.That(projected?.IsDisplayable, Is.False);
            Assert.That(_factory.RoomListingRepository.IsRemovedTombstone(listing.ListingId), Is.True);
        });
    }
}
