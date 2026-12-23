using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public class RemovedListingVisibilityAndLifecycleIntegrationTests
{
    private static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    private static readonly List<CoordinateDto> IctuBoundingPolygon =
    [
        new(21.5800, 105.8000),
        new(21.5800, 105.8160),
        new(21.5930, 105.8160),
        new(21.5930, 105.8000)
    ];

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
    public async Task RemovedListing_DisappearsFromExploreSearchLegacySearchMapAndDirectLink_ForDirectPublishedAndApprovedListings(
        [Values(false, true)] bool approveBeforeRemoval)
    {
        var suffix = approveBeforeRemoval ? "approved" : "direct";
        var uniqueKeyword = $"RemovedFlowToken{suffix}";

        var landlord = await RegisterAndLoginAsync($"landlord.t145.{suffix}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.t145.{suffix}@ictu.edu.vn", "STUDENT");
        var (_, adminToken) = await CreateAdminSessionAsync($"admin.t145.{suffix}@ictu.edu.vn");

        // 1. Create target listing and a sibling control listing that stays live.
        var targetListing = await CreateListingAsync(
            landlord.AccessToken,
            title: $"Phòng trọ {uniqueKeyword} gần ICTU",
            publishImmediately: true);
        var controlListing = await CreateListingAsync(
            landlord.AccessToken,
            title: $"Phòng trọ đối chứng {uniqueKeyword} đang hoạt động",
            publishImmediately: true);

        if (approveBeforeRemoval)
        {
            var approveRes = await SendAuthorizedAsync(
                HttpMethod.Post,
                $"/api/v1/admin/rooms/{targetListing.ListingId}/approve",
                adminToken);
            Assert.That(approveRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        var filteredSearchUrl =
            $"/api/v1/rooms?campusId=campus-ictu&keyword={Uri.EscapeDataString(uniqueKeyword)}&minPrice=1500000&maxPrice=2500000&minArea=18&maxArea=30&roomType=MiniApartment&amenities=wifi&amenities=aircon";
        var legacySearchUrl =
            $"/api/rooms?keyword={Uri.EscapeDataString(uniqueKeyword)}&minPrice=1500000&maxPrice=2500000";

        // 2. Verify target listing is visible across ALL public discovery surfaces before removal (also warms caches).
        var exploreBeforeRes = await _client.GetAsync("/api/v1/rooms?campusId=campus-ictu");
        var exploreBefore = (await exploreBeforeRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;

        var filteredBeforeRes = await _client.GetAsync(filteredSearchUrl);
        var filteredBefore = (await filteredBeforeRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;

        var legacyBeforeRes = await _client.GetAsync(legacySearchUrl);
        var legacyBefore = (await legacyBeforeRes.Content.ReadFromJsonAsync<SearchRoomsResult>())!;

        var mapBeforeRes = await _client.PostAsJsonAsync("/api/v1/rooms/spatial-search", CreateSpatialSearchRequest());
        var mapBefore = (await mapBeforeRes.Content.ReadFromJsonAsync<PagedResult<SpatialRoomSearchResultDto>>())!;

        var detailV1Before = await _client.GetAsync($"/api/v1/rooms/{targetListing.ListingId}");
        var detailLegacyBefore = await _client.GetAsync($"/api/rooms/{targetListing.ListingId}");
        var galleryBeforeRes = await _client.GetAsync($"/api/v1/rooms/{targetListing.ListingId}/gallery");
        var galleryBefore = (await galleryBeforeRes.Content.ReadFromJsonAsync<RoomGalleryResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(exploreBeforeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(exploreBefore.Items.Select(i => i.Id), Does.Contain(targetListing.ListingId));
            Assert.That(exploreBefore.Items.Select(i => i.Id), Does.Contain(controlListing.ListingId));

            Assert.That(filteredBeforeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(filteredBefore.Items.Select(i => i.Id), Does.Contain(targetListing.ListingId));

            Assert.That(legacyBeforeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(legacyBefore.Items.Select(i => i.Id), Does.Contain(targetListing.ListingId));

            Assert.That(mapBeforeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(mapBefore.Items.Select(i => i.Id), Does.Contain(targetListing.ListingId));
            Assert.That(mapBefore.Items.Select(i => i.Id), Does.Contain(controlListing.ListingId));

            Assert.That(detailV1Before.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(detailLegacyBefore.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(galleryBeforeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(galleryBefore.Photos.Count, Is.GreaterThanOrEqualTo(3));
        });

        // 3. Student reports the listing and Admin removes it.
        var reportRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{targetListing.ListingId}/reports",
            student.AccessToken,
            new SubmitListingReportRequest(ReportReason.SuspectedScam, "Yêu cầu chuyển cọc trước khi xem phòng"));
        Assert.That(reportRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var removeRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{targetListing.ListingId}/remove",
            adminToken,
            new RemoveReportedListingRequest("Xác minh tin đăng vi phạm chính sách lừa đảo"));
        Assert.That(removeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 4. Immediately after removal, target disappears from Explore, Search, Legacy Search, Map, Direct Links, and Gallery.
        var exploreAfterRes = await _client.GetAsync("/api/v1/rooms?campusId=campus-ictu");
        var exploreAfter = (await exploreAfterRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;

        var filteredAfterRes = await _client.GetAsync(filteredSearchUrl);
        var filteredAfter = (await filteredAfterRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;

        var legacyAfterRes = await _client.GetAsync(legacySearchUrl);
        var legacyAfter = (await legacyAfterRes.Content.ReadFromJsonAsync<SearchRoomsResult>())!;

        var mapAfterRes = await _client.PostAsJsonAsync("/api/v1/rooms/spatial-search", CreateSpatialSearchRequest());
        var mapAfter = (await mapAfterRes.Content.ReadFromJsonAsync<PagedResult<SpatialRoomSearchResultDto>>())!;

        var detailV1After = await _client.GetAsync($"/api/v1/rooms/{targetListing.ListingId}");
        var detailLegacyAfter = await _client.GetAsync($"/api/rooms/{targetListing.ListingId}");
        var galleryAfterRes = await _client.GetAsync($"/api/v1/rooms/{targetListing.ListingId}/gallery");
        var galleryAfter = (await galleryAfterRes.Content.ReadFromJsonAsync<RoomGalleryResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(exploreAfterRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(exploreAfter.Items.Select(i => i.Id), Does.Not.Contain(targetListing.ListingId));
            Assert.That(exploreAfter.Items.Select(i => i.Id), Does.Contain(controlListing.ListingId));

            Assert.That(filteredAfterRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(filteredAfter.Items.Select(i => i.Id), Does.Not.Contain(targetListing.ListingId));
            Assert.That(filteredAfter.Items.Select(i => i.Id), Does.Contain(controlListing.ListingId));

            Assert.That(legacyAfterRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(legacyAfter.Items.Select(i => i.Id), Does.Not.Contain(targetListing.ListingId));
            Assert.That(legacyAfter.Items.Select(i => i.Id), Does.Contain(controlListing.ListingId));

            Assert.That(mapAfterRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(mapAfter.Items.Select(i => i.Id), Does.Not.Contain(targetListing.ListingId));
            Assert.That(mapAfter.Items.Select(i => i.Id), Does.Contain(controlListing.ListingId));

            Assert.That(detailV1After.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(detailLegacyAfter.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            Assert.That(galleryAfterRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(galleryAfter.TotalCount, Is.EqualTo(0));
            Assert.That(galleryAfter.Photos, Is.Empty);

            Assert.That(_factory.RoomListingRepository.IsRemovedTombstone(targetListing.ListingId), Is.True);
            Assert.That(_factory.RoomListingRepository.GetById(targetListing.ListingId)?.IsDisplayable, Is.False);
        });
    }

    [Test]
    public async Task RemovedListing_DirectLink_Returns404ForAllRolesOnPublicRoute_ExcludedFromSimilarRooms_AndAdminAuditStillAccessible()
    {
        var landlord = await RegisterAndLoginAsync("landlord.t145.directlink@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync("student.t145.directlink@ictu.edu.vn", "STUDENT");
        var (_, adminToken) = await CreateAdminSessionAsync("admin.t145.directlink@ictu.edu.vn");

        var targetListing = await CreateListingAsync(
            landlord.AccessToken,
            title: "Phòng bị gỡ kiểm tra direct link",
            publishImmediately: true);
        var siblingLiveListing = await CreateListingAsync(
            landlord.AccessToken,
            title: "Phòng tương tự đang hiển thị",
            publishImmediately: true);

        // Seed an unavailable (Rented) verified room with matching price & area so GetRoomDetailsUseCase populates SimilarRooms.
        var rentedRoom = new Room
        {
            Id = "room-rented-similar-probe",
            CampusId = "campus-ictu",
            Title = "Phòng đã cho thuê cùng tầm giá",
            Description = "Phòng đã cho thuê để kiểm tra gợi ý phòng tương tự",
            Price = 1_800_000m,
            Deposit = 500_000m,
            Area = 22.0,
            RoomType = "MiniApartment",
            Address = "Ngõ 89 Đường Z115, Quyết Thắng",
            ThumbnailUrl = "https://listing-images.test/thumb.png",
            ImageUrls = ["https://listing-images.test/1.png", "https://listing-images.test/2.png", "https://listing-images.test/3.png"],
            Latitude = 21.5865,
            Longitude = 105.8080,
            LandlordId = landlord.UserId,
            LandlordPhone = "0901234567",
            Status = DetailRoomStatus.Rented,
            IsVerified = true,
            IsPublished = true,
            ModerationStatus = ModerationStatus.Approved,
            CreatedAt = DateTime.UtcNow
        };
        _factory.RoomRepository.Upsert(rentedRoom);

        const string removalReason = "Tin đăng cung cấp thông tin sai sự thật";
        var removeRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{targetListing.ListingId}/remove",
            adminToken,
            new RemoveReportedListingRequest(removalReason));
        Assert.That(removeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 1. Public direct link routes must return 404 for Anonymous, Student, Owning Landlord, and Admin.
        var anonV1 = await _client.GetAsync($"/api/v1/rooms/{targetListing.ListingId}");
        var anonLegacy = await _client.GetAsync($"/api/rooms/{targetListing.ListingId}");
        var studentV1 = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/rooms/{targetListing.ListingId}", student.AccessToken);
        var studentLegacy = await SendAuthorizedAsync(HttpMethod.Get, $"/api/rooms/{targetListing.ListingId}", student.AccessToken);
        var landlordV1 = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/rooms/{targetListing.ListingId}", landlord.AccessToken);
        var landlordLegacy = await SendAuthorizedAsync(HttpMethod.Get, $"/api/rooms/{targetListing.ListingId}", landlord.AccessToken);
        var adminPublicV1 = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/rooms/{targetListing.ListingId}", adminToken);
        var adminPublicLegacy = await SendAuthorizedAsync(HttpMethod.Get, $"/api/rooms/{targetListing.ListingId}", adminToken);

        // 2. SimilarRooms on an unavailable room must include the live sibling and exclude the removed listing.
        var rentedDetailRes = await _client.GetAsync($"/api/v1/rooms/{rentedRoom.Id}");
        Assert.That(rentedDetailRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var rentedDetail = (await rentedDetailRes.Content.ReadFromJsonAsync<RoomDetailsDto>())!;

        // 3. Admin audit detail endpoint remains accessible with removal metadata.
        var adminAuditRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/admin/rooms/{targetListing.ListingId}", adminToken);
        Assert.That(adminAuditRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var adminAudit = (await adminAuditRes.Content.ReadFromJsonAsync<AdminRoomDetailDto>())!;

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

            Assert.That(rentedDetail.IsAvailable, Is.False);
            Assert.That(rentedDetail.SimilarRooms.Select(r => r.Id), Does.Contain(siblingLiveListing.ListingId));
            Assert.That(rentedDetail.SimilarRooms.Select(r => r.Id), Does.Not.Contain(targetListing.ListingId));

            Assert.That(adminAudit.Id, Is.EqualTo(targetListing.ListingId));
            Assert.That(adminAudit.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(adminAudit.RemovalReason, Is.EqualTo(removalReason));
        });
    }

    [Test]
    public async Task RemovedListing_LandlordCannotRepublishEditUnpublishOrChangeCover_AndListingRemainsHiddenEverywhere()
    {
        const string uniqueKeyword = "LandlordBlockedToken";
        const string removalReason = "Chủ trọ vi phạm nghiêm trọng điều khoản đăng tin";

        var landlord = await RegisterAndLoginAsync("landlord.t145.actions@ictu.edu.vn", "LANDLORD");
        var (adminId, adminToken) = await CreateAdminSessionAsync("admin.t145.actions@ictu.edu.vn");

        var created = await CreateListingAsync(
            landlord.AccessToken,
            title: $"Phòng {uniqueKeyword} chờ gỡ",
            publishImmediately: true);

        var secondPhotoId = created.Images?.Skip(1).FirstOrDefault()?.Id
            ?? RoomPhoto.CreateDeterministicLegacyId(created.ImageUrls.Skip(1).First());

        var removeRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{created.ListingId}/remove",
            adminToken,
            new RemoveReportedListingRequest(removalReason));
        Assert.That(removeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 1. GET /api/v1/landlord/listings reports Removed, hidden, and CanPublish = false.
        var myListingsRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/landlord/listings", landlord.AccessToken);
        Assert.That(myListingsRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var myListings = (await myListingsRes.Content.ReadFromJsonAsync<List<LandlordListingSummaryResponse>>())!;
        var removedSummary = myListings.Single(item => item.ListingId == created.ListingId);

        // 2. Attempt every landlord lifecycle mutation -> all must return 409 Conflict.
        var republishRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/listings/{created.ListingId}/publish",
            landlord.AccessToken,
            new { });

        using var editForm = CreateMultipartListingForm($"Phòng {uniqueKeyword} cố tình sửa lại", includeNewPhotos: false, publishImmediately: true);
        using var editReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/landlord/listings/{created.ListingId}") { Content = editForm };
        editReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var editRes = await _client.SendAsync(editReq);

        var unpublishRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/listings/{created.ListingId}/unpublish",
            landlord.AccessToken);

        var selectCoverRes = await SendAuthorizedAsync(
            HttpMethod.Patch,
            $"/api/v1/landlord/listings/{created.ListingId}/cover",
            landlord.AccessToken,
            new { coverImageId = secondPhotoId });

        // 3. Verify persistence metadata and public invisibility across Explore, Search, Map, and Direct Link.
        var persistedRoom = await _factory.RoomRepository.GetByIdAsync(created.ListingId);
        var exploreAfterRes = await _client.GetAsync("/api/v1/rooms?campusId=campus-ictu");
        var exploreAfter = (await exploreAfterRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;
        var searchAfterRes = await _client.GetAsync($"/api/v1/rooms?keyword={Uri.EscapeDataString(uniqueKeyword)}");
        var searchAfter = (await searchAfterRes.Content.ReadFromJsonAsync<PagedResult<RoomListingDto>>())!;
        var mapAfterRes = await _client.PostAsJsonAsync("/api/v1/rooms/spatial-search", CreateSpatialSearchRequest());
        var mapAfter = (await mapAfterRes.Content.ReadFromJsonAsync<PagedResult<SpatialRoomSearchResultDto>>())!;
        var directLinkAfterRes = await _client.GetAsync($"/api/v1/rooms/{created.ListingId}");

        Assert.Multiple(() =>
        {
            Assert.That(removedSummary.ModerationState, Is.EqualTo("Removed"));
            Assert.That(removedSummary.IsPubliclyVisible, Is.False);
            Assert.That(removedSummary.IsVerified, Is.False);
            Assert.That(removedSummary.CanPublish, Is.False);

            Assert.That(republishRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(editRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(unpublishRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(selectCoverRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            Assert.That(persistedRoom, Is.Not.Null);
            Assert.That(persistedRoom!.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(persistedRoom.IsPublished, Is.False);
            Assert.That(persistedRoom.IsVerified, Is.False);
            Assert.That(persistedRoom.IsDisplayable, Is.False);
            Assert.That(persistedRoom.RemovalReason, Is.EqualTo(removalReason));
            Assert.That(persistedRoom.RemovedByAdminId, Is.EqualTo(adminId));
            Assert.That(persistedRoom.RemovedAtUtc, Is.Not.Null);

            Assert.That(exploreAfter.Items.Select(i => i.Id), Does.Not.Contain(created.ListingId));
            Assert.That(searchAfter.Items.Select(i => i.Id), Does.Not.Contain(created.ListingId));
            Assert.That(mapAfter.Items.Select(i => i.Id), Does.Not.Contain(created.ListingId));
            Assert.That(directLinkAfterRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    private async Task<ListingWriteResponse> CreateListingAsync(
        string landlordAccessToken,
        string title,
        bool publishImmediately)
    {
        using var form = CreateMultipartListingForm(title, includeNewPhotos: true, publishImmediately: publishImmediately);
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlordAccessToken);
        var res = await _client.SendAsync(req);
        Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        return (await res.Content.ReadFromJsonAsync<ListingWriteResponse>())!;
    }

    private static SpatialRoomSearchRequestDto CreateSpatialSearchRequest() => new()
    {
        PolygonCoordinates = IctuBoundingPolygon,
        PageIndex = 1,
        PageSize = 20
    };

    private static MultipartFormDataContent CreateMultipartListingForm(
        string title,
        bool includeNewPhotos = true,
        bool publishImmediately = false,
        string campusId = "campus-ictu")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(title), "title" },
            { new StringContent("1800000"), "monthlyRentVnd" },
            { new StringContent("500000"), "depositVnd" },
            { new StringContent("22"), "areaM2" },
            { new StringContent("MiniApartment"), "roomType" },
            { new StringContent("Phòng khép kín đầy đủ tiện nghi gần ICTU"), "description" },
            { new StringContent("21.5865"), "latitude" },
            { new StringContent("105.8080"), "longitude" },
            { new StringContent("2"), "availableRoomCount" },
            { new StringContent("2"), "maxOccupants" },
            { new StringContent("19"), "provinceCode" },
            { new StringContent("01840"), "wardCode" },
            { new StringContent("Số 15 Ngõ 89 Đường Z115"), "streetAddress" },
            { new StringContent("""["Wifi","AirConditioner"]"""), "amenities" },
            { new StringContent("""{"contactName":"Owner T145","contactPhone":"0901234567","landlordType":"Owner"}"""), "contactInformation" },
            { new StringContent("""{"washingMachineType":"Shared","bathroomType":"Private","kitchenType":"Private","parkingType":"Shared"}"""), "facilities" },
            { new StringContent("""{"accessHoursType":"Unrestricted","livesWithLandlord":false,"allowsPets":false,"allowsCooking":true,"visitorPolicy":"Allowed","tenantGenderPreference":"Any","minimumLeaseMonths":3,"paymentCycleMonths":1,"hasRentalContract":true}"""), "rentalRules" },
            { new StringContent(campusId), "campusId" },
            { new StringContent(publishImmediately ? "true" : "false"), "publishImmediately" }
        };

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
