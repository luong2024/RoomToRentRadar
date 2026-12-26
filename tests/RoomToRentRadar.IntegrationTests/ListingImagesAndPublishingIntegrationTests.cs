using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using SkiaSharp;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public sealed class ListingImagesAndPublishingIntegrationTests
{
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
    public async Task EndToEndDirectPublishingWorkflow_UploadRetryPublish_AppearsImmediatelyOnExploreSearchMapAndSupportsFavourites()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        var student = await RegisterAndLoginAsync("STUDENT");

        // 1. Create unpublished listing with Idempotency-Key and T08.6 extended fields
        const string createIdempotencyKey = "create-listing-key-001";
        using var createForm1 = CreateDraftForm(
            title: "Direct Publish Studio ICTU",
            latitude: "21.5855",
            longitude: "105.8075",
            withExtendedT086Fields: true);
        using var createReq1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings") { Content = createForm1 };
        createReq1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        createReq1.Headers.Add("Idempotency-Key", createIdempotencyKey);

        using var createRes1 = await _client.SendAsync(createReq1);
        Assert.That(createRes1.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = (await createRes1.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        // Retry create with same Idempotency-Key -> returns same listing ID without duplicating
        using var createForm2 = CreateDraftForm("Direct Publish Studio ICTU", "21.5855", "105.8075", withExtendedT086Fields: true);
        using var createReq2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings") { Content = createForm2 };
        createReq2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        createReq2.Headers.Add("Idempotency-Key", createIdempotencyKey);
        using var createRes2 = await _client.SendAsync(createReq2);
        var retriedCreate = (await createRes2.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(created.IsPublished, Is.False);
            Assert.That(created.IsVerified, Is.False);
            Assert.That(created.IsPubliclyVisible, Is.False);
            Assert.That(retriedCreate.ListingId, Is.EqualTo(created.ListingId));
        });

        // Verify unpublished listing is hidden from Explore, Search, Map, Public Gallery, and Public Room Detail (404)
        var beforeExplore = await _client.GetFromJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?campusId=campus-ictu");
        var beforeSearch = await _client.GetFromJsonAsync<SearchRoomsResult>("/api/rooms");
        var beforeMap = await SearchMapAsync(EnclosingIctuPolygon());
        var beforePublicGallery = await _client.GetFromJsonAsync<RoomGalleryResponse>($"/api/v1/rooms/{created.ListingId}/gallery");
        using var beforePublicDetail = await _client.GetAsync($"/api/rooms/{created.ListingId}");
        Assert.Multiple(() =>
        {
            Assert.That(beforeExplore!.Items.Select(i => i.Id), Does.Not.Contain(created.ListingId));
            Assert.That(beforeSearch!.Items.Select(i => i.Id), Does.Not.Contain(created.ListingId));
            Assert.That(beforeMap.Items.Select(i => i.Id), Does.Not.Contain(created.ListingId));
            Assert.That(beforePublicGallery!.TotalCount, Is.Zero);
            Assert.That(beforePublicDetail.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });

        // 2. Upload 2 Standard + 1 Panorama360 via Gallery API (with failed upload + retry + Idempotency-Key)
        var stdJpeg = CreateTestJpeg(1600, 1200);
        var panoJpeg = CreateTestJpeg(2000, 1000);

        // Simulate failed upload (corrupt/non-image file) -> rejected cleanly, listing remains unpublished
        using var badUpload = CreateGalleryUploadRequest(created.ListingId, landlord.AccessToken, [0x00, 0x01, 0x02], "corrupt.jpg", "image/jpeg");
        using var badUploadRes = await _client.SendAsync(badUpload);
        Assert.That(badUploadRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // Retry valid photo #1 with Idempotency-Key (send twice to verify no duplicate)
        var std1 = await UploadGalleryPhotoAsync(created.ListingId, landlord.AccessToken, stdJpeg, "std1.jpg", is360: false, idempotencyKey: "up-1");
        var std1Retry = await UploadGalleryPhotoAsync(created.ListingId, landlord.AccessToken, stdJpeg, "std1.jpg", is360: false, idempotencyKey: "up-1");
        Assert.That(std1Retry.Id, Is.EqualTo(std1.Id));

        var std2 = await UploadGalleryPhotoAsync(created.ListingId, landlord.AccessToken, stdJpeg, "std2.jpg", is360: false, idempotencyKey: "up-2");
        var pano1 = await UploadGalleryPhotoAsync(created.ListingId, landlord.AccessToken, panoJpeg, "pano1.jpg", is360: true, idempotencyKey: "up-pano-1");
        Assert.That(pano1.IsCover, Is.False);

        // 3. Attempting Publish with only 2 Standard + 1 Panorama360 MUST FAIL (360° doesn't count toward 3 Standard)
        using var prematurePublishReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{created.ListingId}/publish");
        prematurePublishReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var prematurePublishRes = await _client.SendAsync(prematurePublishReq);
        Assert.That(prematurePublishRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // 4. Upload 3rd Standard photo, verify 360° cover rejected on PATCH /cover, select std2 as cover
        var std3 = await UploadGalleryPhotoAsync(created.ListingId, landlord.AccessToken, stdJpeg, "std3.jpg", is360: false, idempotencyKey: "up-3");

        using var badCoverReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/landlord/listings/{created.ListingId}/cover")
        {
            Content = JsonContent.Create(new SelectListingCoverRequest(pano1.Id))
        };
        badCoverReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var badCoverRes = await _client.SendAsync(badCoverReq);
        Assert.That(badCoverRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // 5. Publish directly with coverImageId = std2.Id (NO Admin approval!)
        using var publishReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{created.ListingId}/publish")
        {
            Content = JsonContent.Create(new PublishListingRequest(std2.Id))
        };
        publishReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var publishRes = await _client.SendAsync(publishReq);
        Assert.That(publishRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var published = (await publishRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(published.IsPublished, Is.True);
            Assert.That(published.IsVerified, Is.False);
            Assert.That(published.IsPubliclyVisible, Is.True);
            Assert.That(published.Status, Is.EqualTo("Available"));
            Assert.That(published.CoverImageId, Is.EqualTo(std2.Id));
            Assert.That(published.CoverImageUrl, Is.EqualTo(std2.Url));
            Assert.That(published.ImageUrls, Has.Count.EqualTo(3)); // Standard only!
            Assert.That(published.ImageUrls, Does.Not.Contain(pano1.Url));
            Assert.That(published.Images, Has.Count.EqualTo(4)); // 3 Standard + 1 Panorama360!
            Assert.That(published.Images!.Single(i => i.Id == pano1.Id).ImageType, Is.EqualTo("Panorama360"));
            Assert.That(published.Images!.Single(i => i.Id == std2.Id).IsCoverImage, Is.True);
        });

        // 6. Verify IMMEDIATE visibility on Explore, Search, AND Map (real spatial polygon check!)
        var explore = await _client.GetFromJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?campusId=campus-ictu");
        var search = await _client.GetFromJsonAsync<SearchRoomsResult>("/api/rooms");
        var insideMap = await SearchMapAsync(EnclosingIctuPolygon());
        var outsideMap = await SearchMapAsync(FarOutsidePolygon());
        var publicDetail = await _client.GetFromJsonAsync<RoomDetailsDto>($"/api/rooms/{created.ListingId}");

        Assert.Multiple(() =>
        {
            var exploreItem = explore!.Items.Single(i => i.Id == created.ListingId);
            Assert.That(exploreItem.IsVerified, Is.False);
            Assert.That(exploreItem.ThumbnailUrl, Is.EqualTo(std2.ThumbnailUrl));

            var searchItem = search!.Items.Single(i => i.Id == created.ListingId);
            Assert.That(searchItem.ThumbnailUrl, Is.EqualTo(std2.ThumbnailUrl));

            var mapItem = insideMap.Items.Single(i => i.Id == created.ListingId);
            Assert.That(mapItem.IsVerified, Is.False);
            Assert.That(mapItem.ThumbnailUrl, Is.EqualTo(std2.ThumbnailUrl));
            Assert.That(mapItem.Latitude, Is.EqualTo(21.5855));
            Assert.That(mapItem.Longitude, Is.EqualTo(105.8075));

            Assert.That(outsideMap.Items.Select(i => i.Id), Does.Not.Contain(created.ListingId));

            // Public detail preserves T08.6 fields & masks contact phone/Zalo for unverified/anonymous caller
            Assert.That(publicDetail!.CoverImageId, Is.EqualTo(std2.Id));
            Assert.That(publicDetail.CoverImageUrl, Is.EqualTo(std2.Url));
            Assert.That(publicDetail.Images, Has.Count.EqualTo(4));
            Assert.That(publicDetail.ImageUrls, Has.Count.EqualTo(3));
            Assert.That(publicDetail.AvailableRoomCount, Is.EqualTo(2));
            Assert.That(publicDetail.LandlordPhone, Is.EqualTo("*** (Yêu cầu xác thực để xem)"));
            Assert.That(publicDetail.ContactInformation!.ContactPhone, Is.EqualTo("*** (Yêu cầu xác thực để xem)"));
            Assert.That(publicDetail.ContactInformation.ContactZalo, Is.Null);
        });

        // 7. Student can Favourite the Published unverified listing via POST and /sync
        using var favReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/favourites/{created.ListingId}");
        favReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", student.AccessToken);
        using var favRes = await _client.SendAsync(favReq);
        Assert.That(favRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var otherStudent = await RegisterAndLoginAsync("STUDENT");
        using var syncReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/favourites/sync")
        {
            Content = JsonContent.Create(new { roomIds = new[] { created.ListingId } })
        };
        syncReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", otherStudent.AccessToken);
        using var syncRes = await _client.SendAsync(syncReq);
        Assert.That(syncRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var syncResult = await syncRes.Content.ReadFromJsonAsync<SyncFavouritesResultDto>();
        Assert.That(syncResult!.AddedCount, Is.EqualTo(1));
    }

    [Test]
    public async Task CoverConsistencyAndMinimumStandardGuard_AcrossGalleryAndListingApis()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        var listingId = await CreateUnpublishedAndUploadPhotosAsync(landlord.AccessToken, standardCount: 4, panoCount: 1);

        // Publish
        using var pubReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{listingId}/publish");
        pubReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var pubRes = await _client.SendAsync(pubReq);
        Assert.That(pubRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var published = (await pubRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;
        var standardImages = published.Images!.Where(i => !i.Is360).ToList();
        var panoImage = published.Images!.Single(i => i.Is360);

        // Switch cover via Gallery API PATCH /reorder -> must sync Room, LandlordDetail, Explore, and Map
        using var reorderReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/rooms/{listingId}/gallery/reorder")
        {
            Content = JsonContent.Create(new ReorderRoomPhotosRequest([panoImage.Id, standardImages[2].Id], standardImages[2].Id))
        };
        reorderReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var reorderRes = await _client.SendAsync(reorderReq);
        Assert.That(reorderRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var exploreAfterReorder = await _client.GetFromJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?campusId=campus-ictu");
        var mapAfterReorder = await SearchMapAsync(EnclosingIctuPolygon());
        Assert.Multiple(() =>
        {
            Assert.That(exploreAfterReorder!.Items.Single(i => i.Id == listingId).ThumbnailUrl, Is.EqualTo(standardImages[2].ThumbnailUrl));
            Assert.That(mapAfterReorder.Items.Single(i => i.Id == listingId).ThumbnailUrl, Is.EqualTo(standardImages[2].ThumbnailUrl));
        });

        // Delete current cover (standardImages[2]) -> 3 Standard remain; next Standard promoted (NEVER 360° even at order 0!)
        using var deleteCoverReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/rooms/{listingId}/gallery/photos/{standardImages[2].Id}");
        deleteCoverReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var deleteCoverRes = await _client.SendAsync(deleteCoverReq);
        Assert.That(deleteCoverRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var detailAfterDelete = await GetLandlordDetailAsync(landlord.AccessToken, listingId);
        Assert.Multiple(() =>
        {
            Assert.That(detailAfterDelete.Images!.Count(i => !i.Is360), Is.EqualTo(3));
            Assert.That(detailAfterDelete.CoverImageId, Is.Not.EqualTo(panoImage.Id));
            Assert.That(detailAfterDelete.Images!.Single(i => i.Id == detailAfterDelete.CoverImageId).Is360, Is.False);
        });

        // Trying to delete another Standard photo (dropping from 3 -> 2) MUST be blocked (400 Bad Request)
        var remainingStandardId = detailAfterDelete.Images!.First(i => !i.Is360).Id;
        using var blockedDeleteReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/rooms/{listingId}/gallery/photos/{remainingStandardId}");
        blockedDeleteReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var blockedDeleteRes = await _client.SendAsync(blockedDeleteReq);
        Assert.That(blockedDeleteRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // Deleting the optional 360° photo is STILL allowed (3 Standard remain)
        using var deletePanoReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/rooms/{listingId}/gallery/photos/{panoImage.Id}");
        deletePanoReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var deletePanoRes = await _client.SendAsync(deletePanoReq);
        Assert.That(deletePanoRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
    }

    [Test]
    public async Task MixedLegacyAzureExternalAndNewR2Gallery_EnforcesCombinedQuotaOf12AndSafeStorageDelete()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        const string roomId = "legacy-mixed-room-01";
        var azureUrls = Enumerable.Range(0, 5).Select(i => $"https://listing-images.test/{landlord.UserId:D}/{roomId}/az-{i}.png").ToList();
        var externalUrls = Enumerable.Range(0, 5).Select(i => $"https://external-cdn.example/legacy-{i}.jpg").ToList();
        var allLegacyUrls = azureUrls.Concat(externalUrls).ToList();

        var legacyRoom = new Room
        {
            Id = roomId,
            CampusId = "campus-ictu",
            LandlordId = landlord.UserId,
            Title = "Legacy Mixed Room",
            Description = "Has 10 legacy photos",
            Address = "20 Z115 Street",
            Price = 2_200_000m,
            Deposit = 2_200_000m,
            Area = 22,
            RoomType = "BoardingRoom",
            ImageUrls = allLegacyUrls,
            ThumbnailUrl = azureUrls[0],
            Status = DetailRoomStatus.Available,
            IsVerified = true,
            IsPublished = true,
            ModerationStatus = ModerationStatus.Approved,
            CreatedAt = DateTime.UtcNow
        };
        legacyRoom.SetLocation(new GeoLocation(21.5855, 105.8075));
        _factory.RoomRepository.Upsert(legacyRoom);

        // Upload 2 new R2 photos -> 10 legacy + 2 new = 12 (max)
        var stdJpeg = CreateTestJpeg(1200, 900);
        var panoJpeg = CreateTestJpeg(2000, 1000);
        var newStd = await UploadGalleryPhotoAsync(roomId, landlord.AccessToken, stdJpeg, "r2-std.jpg", is360: false);
        var newPano = await UploadGalleryPhotoAsync(roomId, landlord.AccessToken, panoJpeg, "r2-pano.jpg", is360: true);

        // 13th photo MUST fail with 409 Conflict (quota includes legacy!)
        using var overflowReq = CreateGalleryUploadRequest(roomId, landlord.AccessToken, stdJpeg, "overflow.jpg", "image/jpeg");
        using var overflowRes = await _client.SendAsync(overflowReq);
        Assert.That(overflowRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        // Select a legacy photo as cover via PATCH /cover
        var legacyTargetId = RoomPhoto.CreateDeterministicLegacyId(azureUrls[2]);
        using var coverReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/landlord/listings/{roomId}/cover")
        {
            Content = JsonContent.Create(new SelectListingCoverRequest(legacyTargetId))
        };
        coverReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var coverRes = await _client.SendAsync(coverReq);
        Assert.That(coverRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Delete 1 Azure-managed legacy photo and 1 external legacy photo
        var azureDeleteId = RoomPhoto.CreateDeterministicLegacyId(azureUrls[1]);
        var externalDeleteId = RoomPhoto.CreateDeterministicLegacyId(externalUrls[1]);

        using var delAzReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/rooms/{roomId}/gallery/photos/{azureDeleteId}");
        delAzReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var delAzRes = await _client.SendAsync(delAzReq);
        Assert.That(delAzRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        using var delExtReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/rooms/{roomId}/gallery/photos/{externalDeleteId}");
        delExtReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var delExtRes = await _client.SendAsync(delExtReq);
        Assert.That(delExtRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var finalDetail = await GetLandlordDetailAsync(landlord.AccessToken, roomId);
        Assert.Multiple(() =>
        {
            Assert.That(finalDetail.CoverImageId, Is.EqualTo(legacyTargetId));
            Assert.That(finalDetail.Images, Has.Count.EqualTo(10)); // 12 - 2 deleted
            Assert.That(finalDetail.Images!.Any(i => i.Id == newStd.Id), Is.True);
            Assert.That(finalDetail.Images!.Any(i => i.Id == newPano.Id), Is.True);
            Assert.That(_factory.ListingImageStorage.DeletedUrls, Is.EqualTo(new[] { azureUrls[1] }));
        });
    }

    [Test]
    public async Task PublishWithoutCoordinates_Returns400AndKeepsListingUnpublished()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        using var form = CreateDraftForm("No Coord Listing", latitude: null, longitude: null);
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings") { Content = form };
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var createRes = await _client.SendAsync(createReq);
        var created = (await createRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        var stdJpeg = CreateTestJpeg(1200, 900);
        for (var i = 0; i < 3; i++)
        {
            await UploadGalleryPhotoAsync(created.ListingId, landlord.AccessToken, stdJpeg, $"p{i}.jpg", is360: false);
        }

        using var pubReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{created.ListingId}/publish");
        pubReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var pubRes = await _client.SendAsync(pubReq);
        using var problem = JsonDocument.Parse(await pubRes.Content.ReadAsStringAsync());

        Assert.Multiple(() =>
        {
            Assert.That(pubRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(problem.RootElement.GetProperty("errors").TryGetProperty("coordinates", out _), Is.True);
        });
    }

    [Test]
    public async Task PublishProjectionSyncFailure_Returns503PreservesPhotosAndRetrySucceeds()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        var listingId = await CreateUnpublishedAndUploadPhotosAsync(landlord.AccessToken, standardCount: 3, panoCount: 0);

        _factory.RoomListingRepository.PublishError = new IOException("Transient Cosmos RoomListings outage");

        using var pubReq1 = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{listingId}/publish");
        pubReq1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var pubRes1 = await _client.SendAsync(pubReq1);
        Assert.That(pubRes1.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));

        // Photos must NOT be deleted when projection sync fails
        var detailAfter503 = await GetLandlordDetailAsync(landlord.AccessToken, listingId);
        Assert.That(detailAfter503.Images, Has.Count.EqualTo(3));

        // Recover and retry Publish -> 200 OK and visible on Explore, Search, and Map
        _factory.RoomListingRepository.PublishError = null;
        using var pubReq2 = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{listingId}/publish");
        pubReq2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var pubRes2 = await _client.SendAsync(pubReq2);
        Assert.That(pubRes2.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var map = await SearchMapAsync(EnclosingIctuPolygon());
        Assert.That(map.Items.Select(i => i.Id), Does.Contain(listingId));
    }

    [Test]
    public async Task AdminReject_HidesFromExploreSearchMapAndBlocksAllLandlordMutations()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        var admin = await ProvisionAdminAndLoginAsync();
        var listingId = await CreateUnpublishedAndUploadPhotosAsync(landlord.AccessToken, standardCount: 3, panoCount: 0);

        // Publish first so it appears publicly
        using var pubReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{listingId}/publish");
        pubReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var pubRes = await _client.SendAsync(pubReq);
        Assert.That(pubRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Admin rejects the listing
        using var rejectReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/admin/rooms/{listingId}/reject")
        {
            Content = JsonContent.Create(new { reason = "Policy violation detected" })
        };
        rejectReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin.AccessToken);
        using var rejectRes = await _client.SendAsync(rejectReq);
        Assert.That(rejectRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Immediately hidden from Explore, Search, and Map
        var explore = await _client.GetFromJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?campusId=campus-ictu");
        var search = await _client.GetFromJsonAsync<SearchRoomsResult>("/api/rooms");
        var map = await SearchMapAsync(EnclosingIctuPolygon());

        // Landlord cannot Publish, Update, Unpublish, Cover, or Upload photo on Rejected listing
        using var retryPubReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{listingId}/publish");
        retryPubReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var retryPubRes = await _client.SendAsync(retryPubReq);

        using var retryUploadReq = CreateGalleryUploadRequest(listingId, landlord.AccessToken, CreateTestJpeg(800, 600), "x.jpg", "image/jpeg");
        using var retryUploadRes = await _client.SendAsync(retryUploadReq);

        using var retryUnpubReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{listingId}/unpublish");
        retryUnpubReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var retryUnpubRes = await _client.SendAsync(retryUnpubReq);

        Assert.Multiple(() =>
        {
            Assert.That(explore!.Items.Select(i => i.Id), Does.Not.Contain(listingId));
            Assert.That(search!.Items.Select(i => i.Id), Does.Not.Contain(listingId));
            Assert.That(map.Items.Select(i => i.Id), Does.Not.Contain(listingId));
            Assert.That(retryPubRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(retryUploadRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(retryUnpubRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        });

        // Resubmitting via PUT returns the listing to the hidden Admin Pending queue without bypassing Admin rejection.
        using var resubmitForm = CreateDraftForm("Fixed after rejection", "21.5855", "105.8075");
        using var resubmitReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/landlord/listings/{listingId}") { Content = resubmitForm };
        resubmitReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var resubmitRes = await _client.SendAsync(resubmitReq);
        Assert.That(resubmitRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Direct publish MUST remain blocked (409 Conflict) and listing MUST remain hidden until Admin approves.
        using var bypassPubReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{listingId}/publish");
        bypassPubReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var bypassPubRes = await _client.SendAsync(bypassPubReq);

        var exploreAfterResubmit = await _client.GetFromJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?campusId=campus-ictu");
        var searchAfterResubmit = await _client.GetFromJsonAsync<SearchRoomsResult>("/api/rooms");
        var mapAfterResubmit = await SearchMapAsync(EnclosingIctuPolygon());

        Assert.Multiple(() =>
        {
            Assert.That(bypassPubRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(exploreAfterResubmit!.Items.Select(i => i.Id), Does.Not.Contain(listingId));
            Assert.That(searchAfterResubmit!.Items.Select(i => i.Id), Does.Not.Contain(listingId));
            Assert.That(mapAfterResubmit.Items.Select(i => i.Id), Does.Not.Contain(listingId));
        });
    }

    [Test]
    public async Task ConcurrentMultipartPostWithSameIdempotencyKey_PreservesWinningListingAndGallery()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        const string idemKey = "http-concurrent-multipart-key-001";
        var jpeg = CreateTestJpeg(1200, 900);

        HttpRequestMessage BuildMultipartPost()
        {
            var form = CreateDraftForm("Concurrent Multipart Listing", "21.5855", "105.8075");
            // Override publishImmediately=true and attach 3 standard photos
            var multipart = new MultipartFormDataContent();
            foreach (var part in form)
            {
                var name = part.Headers.ContentDisposition?.Name?.Trim('"');
                if (string.Equals(name, "publishImmediately", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                multipart.Add(part, name!);
            }
            multipart.Add(new StringContent("true"), "publishImmediately");
            for (var i = 0; i < 3; i++)
            {
                var bytesContent = new ByteArrayContent(jpeg);
                bytesContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                multipart.Add(bytesContent, "photos", $"std-{i}.jpg");
            }

            var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings") { Content = multipart };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
            req.Headers.Add("Idempotency-Key", idemKey);
            return req;
        }

        using var reqA = BuildMultipartPost();
        using var reqB = BuildMultipartPost();

        var responses = await Task.WhenAll(_client.SendAsync(reqA), _client.SendAsync(reqB));
        using var resA = responses[0];
        using var resB = responses[1];

        var createdResponses = new[] { resA, resB }.Where(r => r.StatusCode == HttpStatusCode.Created).ToList();
        Assert.That(createdResponses, Has.Count.GreaterThanOrEqualTo(1));
        foreach (var r in new[] { resA, resB })
        {
            Assert.That(r.StatusCode, Is.AnyOf(HttpStatusCode.Created, HttpStatusCode.Conflict));
        }

        var winningListing = (await createdResponses[0].Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        using var detailReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/landlord/listings/{winningListing.ListingId}/detail");
        detailReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var detailRes = await _client.SendAsync(detailReq);
        Assert.That(detailRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var detail = (await detailRes.Content.ReadFromJsonAsync<LandlordListingDetailResponse>())!;

        using var galleryReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/rooms/{winningListing.ListingId}/gallery");
        galleryReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var galleryRes = await _client.SendAsync(galleryReq);
        Assert.That(galleryRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var gallery = (await galleryRes.Content.ReadFromJsonAsync<RoomGalleryResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(detail.Images, Has.Count.EqualTo(3));
            Assert.That(detail.ImageUrls, Has.Count.EqualTo(3));
            Assert.That(detail.CoverImageId, Is.Not.Null.And.Not.Empty);
            Assert.That(gallery.Photos, Has.Count.EqualTo(3));
            Assert.That(gallery.Photos.Count(p => p.IsCover && !p.Is360), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task LegacyListingWithUs03PanoramaAndState_MergesLegacyStandardPhotosAndPublishesSuccessfully()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        const string roomId = "room-legacy-us03-http-merge";
        var now = DateTimeOffset.UtcNow;

        // Seed a pre-T08.7 listing with 3 standard photos in Room.ImageUrls
        var room = new Room
        {
            Id = roomId,
            CampusId = "campus-ictu",
            LandlordId = landlord.UserId,
            Title = "Upgraded Legacy Mixed Listing",
            Description = "Has 3 US08 standard photos and 1 pre-existing US03 panorama",
            Address = "88 Z115 Street",
            Price = 2_400_000m,
            Deposit = 2_400_000m,
            Area = 24,
            RoomType = "MiniApartment",
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            IsPublished = false,
            ModerationStatus = ModerationStatus.Unpublished,
            ImageUrls =
            [
                "https://legacy-azure.test/legacy-std-1.jpg",
                "https://legacy-azure.test/legacy-std-2.jpg",
                "https://legacy-azure.test/legacy-std-3.jpg"
            ],
            ThumbnailUrl = "https://legacy-azure.test/legacy-std-1.jpg",
            CreatedAt = now.UtcDateTime
        };
        room.SetLocation(new GeoLocation(21.5855, 105.8075));
        _factory.RoomRepository.Upsert(room);

        // Seed pre-T08.7 US03 RoomPhotos state (LegacyUrlsMerged = false) + 1 panorama photo
        await _factory.CosmosDb.RoomPhotos.CreateItemAsync(new RoomPhotoDocument
        {
            Id = $"gallery-state-{roomId}",
            RoomId = roomId,
            DocumentType = RoomPhotoDocument.GalleryStateDocumentType,
            PhotoCount = 1,
            NextDisplayOrder = 1,
            CoverPhotoId = "us03-pano-legacy",
            StateVersion = 0,
            MinStandardPhotosRequired = 0,
            LegacyUrlsMerged = false
        }, roomId);
        await _factory.CosmosDb.RoomPhotos.CreateItemAsync(RoomPhotoDocument.FromDomain(
            RoomPhoto.Create(
                "us03-pano-legacy", roomId, "https://r2.test/us03-pano-legacy.jpg", "https://r2.test/us03-pano-legacy_thumb.jpg",
                "rooms/us03-pano-legacy.jpg", "rooms/us03-pano-legacy_thumb.jpg", "image/jpeg", 2048, 4096, 2048,
                is360: true, isCover: true, displayOrder: 0, caption: null, uploadedByUserId: landlord.UserId, uploadedAtUtc: now)), roomId);

        // 1. Landlord detail view before publish shows all 4 merged photos (3 legacy Standard + 1 original US03 panorama)
        using var detailReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/landlord/listings/{roomId}/detail");
        detailReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var detailRes = await _client.SendAsync(detailReq);
        Assert.That(detailRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var detailBefore = (await detailRes.Content.ReadFromJsonAsync<LandlordListingDetailResponse>())!;
        Assert.That(detailBefore.Images, Has.Count.EqualTo(4));
        Assert.That(detailBefore.Images!.Select(p => p.Id), Does.Contain("us03-pano-legacy"));

        // 2. Publish succeeds (3 standard photos recognized) and appears on Public Gallery, Explore, Search, and Map
        using var pubReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{roomId}/publish");
        pubReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var pubRes = await _client.SendAsync(pubReq);
        Assert.That(pubRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var published = (await pubRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        var publicGallery = await _client.GetFromJsonAsync<RoomGalleryResponse>($"/api/v1/rooms/{roomId}/gallery");
        var explore = await _client.GetFromJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?campusId=campus-ictu");
        var search = await _client.GetFromJsonAsync<SearchRoomsResult>("/api/rooms");
        var map = await SearchMapAsync(EnclosingIctuPolygon());

        Assert.Multiple(() =>
        {
            Assert.That(published.IsPublished, Is.True);
            Assert.That(published.Images, Has.Count.EqualTo(4));
            Assert.That(published.ImageUrls, Has.Count.EqualTo(3));
            Assert.That(published.CoverImageUrl, Is.EqualTo("https://legacy-azure.test/legacy-std-1.jpg"));
            Assert.That(publicGallery!.Photos, Has.Count.EqualTo(4));
            Assert.That(publicGallery.Photos.Select(p => p.Id), Does.Contain("us03-pano-legacy"));
            Assert.That(explore!.Items.Select(i => i.Id), Does.Contain(roomId));
            Assert.That(search!.Items.Select(i => i.Id), Does.Contain(roomId));
            Assert.That(map.Items.Select(i => i.Id), Does.Contain(roomId));
        });
    }

    [Test]
    public async Task PutMultipartWithSameIdempotencyKey_DoesNotDuplicateUploadedPhoto()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        var listingId = await CreateUnpublishedAndUploadPhotosAsync(landlord.AccessToken, standardCount: 3, panoCount: 0);
        var jpeg = CreateTestJpeg(1200, 900);
        const string idemKey = "http-put-idempotency-key-1";

        HttpRequestMessage BuildPut()
        {
            var form = CreateDraftForm("Updated Via Idempotent PUT", "21.5855", "105.8075");
            var fileContent = new ByteArrayContent(jpeg);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(fileContent, "photos", "added-4.jpg");
            var req = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/landlord/listings/{listingId}") { Content = form };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
            req.Headers.Add("Idempotency-Key", idemKey);
            return req;
        }

        using var firstReq = BuildPut();
        using var firstRes = await _client.SendAsync(firstReq);
        Assert.That(firstRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var firstBody = (await firstRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        using var retryReq = BuildPut();
        using var retryRes = await _client.SendAsync(retryReq);
        Assert.That(retryRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var retryBody = (await retryRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        using var detailReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/landlord/listings/{listingId}/detail");
        detailReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var detailRes = await _client.SendAsync(detailReq);
        Assert.That(detailRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var detail = (await detailRes.Content.ReadFromJsonAsync<LandlordListingDetailResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(firstBody.Images, Has.Count.EqualTo(4));
            Assert.That(retryBody.Images, Has.Count.EqualTo(4));
            Assert.That(retryBody.ImageUrls, Has.Count.EqualTo(4));
            Assert.That(detail.Images, Has.Count.EqualTo(4));
            Assert.That(detail.ImageUrls, Has.Count.EqualTo(4));
        });
    }

    [Test]
    public async Task UnpublishThenRepublish_TogglesPublicDetail404And200_AndLegacyManagerGalleryResolvesLegacyPhotos()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        var listingId = await CreateUnpublishedAndUploadPhotosAsync(landlord.AccessToken, standardCount: 3, panoCount: 0);

        // Publish -> public detail returns 200
        using (var pubReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{listingId}/publish"))
        {
            pubReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
            using var pubRes = await _client.SendAsync(pubReq);
            Assert.That(pubRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        using (var liveDetail = await _client.GetAsync($"/api/rooms/{listingId}"))
        {
            Assert.That(liveDetail.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        // Unpublish -> public detail MUST return 404 (no draft/hidden detail leakage)
        using (var unpubReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{listingId}/unpublish"))
        {
            unpubReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
            using var unpubRes = await _client.SendAsync(unpubReq);
            Assert.That(unpubRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        }

        using (var hiddenDetail = await _client.GetAsync($"/api/rooms/{listingId}"))
        {
            Assert.That(hiddenDetail.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        // Re-publish directly -> returns 200 and public detail is visible again
        using (var repubReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/landlord/listings/{listingId}/publish"))
        {
            repubReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
            using var repubRes = await _client.SendAsync(repubReq);
            Assert.That(repubRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        using (var visibleAgain = await _client.GetAsync($"/api/rooms/{listingId}"))
        {
            Assert.That(visibleAgain.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        // Legacy unseeded room -> manager gallery endpoint resolves legacy ImageUrls
        var legacyRoomId = $"legacy-mgr-{Guid.NewGuid():N}";
        _factory.RoomRepository.Upsert(new Room
        {
            Id = legacyRoomId,
            CampusId = "campus-ictu",
            LandlordId = landlord.UserId,
            Title = "Legacy Unseeded Manager Room",
            Address = "10 Legacy Road",
            Price = 1_800_000m,
            Area = 20,
            RoomType = "BoardingRoom",
            Status = DetailRoomStatus.Available,
            IsVerified = true,
            IsPublished = true,
            ImageUrls = ["https://cdn.example/legacy-a.jpg", "https://cdn.example/legacy-b.jpg", "https://cdn.example/legacy-c.jpg"],
            ThumbnailUrl = "https://cdn.example/legacy-b.jpg"
        });

        using var mgrReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/rooms/{legacyRoomId}/gallery/manage");
        mgrReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        using var mgrRes = await _client.SendAsync(mgrReq);
        Assert.That(mgrRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var mgrGallery = (await mgrRes.Content.ReadFromJsonAsync<RoomGalleryResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(mgrGallery.TotalCount, Is.EqualTo(3));
            Assert.That(mgrGallery.Photos.Single(p => p.IsCover).Url, Is.EqualTo("https://cdn.example/legacy-b.jpg"));
        });
    }

    private async Task<string> CreateUnpublishedAndUploadPhotosAsync(string token, int standardCount, int panoCount)
    {
        using var form = CreateDraftForm("Published Test Listing", "21.5855", "105.8075");
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings") { Content = form };
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var createRes = await _client.SendAsync(createReq);
        Assert.That(createRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = (await createRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        var stdJpeg = CreateTestJpeg(1200, 900);
        var panoJpeg = CreateTestJpeg(2000, 1000);
        for (var i = 0; i < standardCount; i++)
        {
            await UploadGalleryPhotoAsync(created.ListingId, token, stdJpeg, $"std-{i}.jpg", is360: false);
        }

        for (var i = 0; i < panoCount; i++)
        {
            await UploadGalleryPhotoAsync(created.ListingId, token, panoJpeg, $"pano-{i}.jpg", is360: true);
        }

        return created.ListingId;
    }

    private async Task<RoomPhotoDto> UploadGalleryPhotoAsync(
        string roomId,
        string token,
        byte[] bytes,
        string fileName,
        bool is360,
        string? idempotencyKey = null)
    {
        using var req = CreateGalleryUploadRequest(roomId, token, bytes, fileName, "image/jpeg", is360, idempotencyKey);
        using var res = await _client.SendAsync(req);
        Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        return (await res.Content.ReadFromJsonAsync<RoomPhotoDto>())!;
    }

    private static HttpRequestMessage CreateGalleryUploadRequest(
        string roomId,
        string token,
        byte[] bytes,
        string fileName,
        string contentType,
        bool is360 = false,
        string? idempotencyKey = null)
    {
        var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(fileContent, "file", fileName);
        content.Add(new StringContent(is360 ? "true" : "false"), "is360");
        content.Add(new StringContent("false"), "isCover");

        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/rooms/{roomId}/gallery/photos")
        {
            Content = content
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return req;
    }

    private async Task<LandlordListingDetailResponse> GetLandlordDetailAsync(string token, string listingId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/landlord/listings/{listingId}/detail");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await _client.SendAsync(req);
        Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await res.Content.ReadFromJsonAsync<LandlordListingDetailResponse>())!;
    }

    private async Task<PagedResult<SpatialRoomSearchResultDto>> SearchMapAsync(List<CoordinateDto> polygon)
    {
        var req = new SpatialRoomSearchRequestDto
        {
            PolygonCoordinates = polygon,
            PageIndex = 1,
            PageSize = 20
        };
        using var res = await _client.PostAsJsonAsync("/api/v1/rooms/spatial-search", req);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<PagedResult<SpatialRoomSearchResultDto>>())!;
    }

    private static List<CoordinateDto> EnclosingIctuPolygon() =>
    [
        new(21.580, 105.800),
        new(21.580, 105.815),
        new(21.592, 105.815),
        new(21.592, 105.800)
    ];

    private static List<CoordinateDto> FarOutsidePolygon() =>
    [
        new(21.000, 105.800),
        new(21.000, 105.815),
        new(21.015, 105.815),
        new(21.015, 105.800)
    ];

    private static MultipartFormDataContent CreateDraftForm(
        string title,
        string? latitude,
        string? longitude,
        bool withExtendedT086Fields = true)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(title), "title");
        content.Add(new StringContent("2500000"), "monthlyRentVnd");
        content.Add(new StringContent("2500000"), "depositVnd");
        content.Add(new StringContent("24"), "areaM2");
        content.Add(new StringContent("MiniApartment"), "roomType");
        content.Add(new StringContent("Clean and quiet room near ICTU"), "description");
        content.Add(new StringContent("false"), "publishImmediately");
        if (!string.IsNullOrWhiteSpace(latitude) && !string.IsNullOrWhiteSpace(longitude))
        {
            content.Add(new StringContent(latitude), "latitude");
            content.Add(new StringContent(longitude), "longitude");
        }

        if (withExtendedT086Fields)
        {
            content.Add(new StringContent("2"), "availableRoomCount");
            content.Add(new StringContent("2"), "maxOccupants");
            content.Add(new StringContent("19"), "provinceCode");
            content.Add(new StringContent("01840"), "wardCode");
            content.Add(new StringContent("15 Z115 Street"), "streetAddress");
            content.Add(new StringContent("""{"contactName":"Tran Van B","contactPhone":"0912345678","contactZalo":"0912345678","landlordType":"Owner"}"""), "contactInformation");
            content.Add(new StringContent("""{"electricityFee":{"amount":3500,"billingType":"PerKwh"}}"""), "fees");
            content.Add(new StringContent("""{"washingMachineType":"Shared","bathroomType":"Private","kitchenType":"Private","parkingType":"Shared"}"""), "facilities");
            content.Add(new StringContent("""{"accessHoursType":"Unrestricted","livesWithLandlord":false,"allowsPets":false,"allowsCooking":true,"visitorPolicy":"Allowed","tenantGenderPreference":"Any","minimumLeaseMonths":3,"paymentCycleMonths":1,"hasRentalContract":true}"""), "rentalRules");
            content.Add(new StringContent("""["wifi","aircon"]"""), "amenities");
        }
        else
        {
            content.Add(new StringContent("15 Z115 Street, Thai Nguyen"), "address");
        }

        return content;
    }

    private async Task<AuthSessionResponse> RegisterAndLoginAsync(string role)
    {
        var email = $"t087-{role.ToLowerInvariant()}-{Guid.NewGuid():N}@example.test";
        var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "StrongPassword123!", role, TermsAccepted: true, TermsVersion: "2026-01", PrivacyAccepted: true, PrivacyVersion: "2026-01", AgeConfirmed: true, TermsDocumentHash: AuthWebApplicationFactory.TestTermsDocumentHash, PrivacyDocumentHash: AuthWebApplicationFactory.TestPrivacyDocumentHash));
        Assert.That(reg.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await login.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
    }

    private async Task<AuthSessionResponse> ProvisionAdminAndLoginAsync()
    {
        var email = $"admin-t087-{Guid.NewGuid():N}@roomtorentradar.local";
        const string password = "AdminStrongPassword123!";
        using (var scope = _factory.Services.CreateScope())
        {
            var userRepo = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            var adminUser = User.ProvisionAdminUser(EmailAddress.Create(email), hasher.HashPassword(password), DateTimeOffset.UtcNow);
            await userRepo.AddAsync(adminUser);
            await unitOfWork.SaveChangesAsync();
        }

        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, password));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await login.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
    }

    private static byte[] CreateTestJpeg(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
        return data.ToArray();
    }
}
