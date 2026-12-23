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

    [TestCase(false, TestName = "RemovedListing_DirectPublished_DisappearsFromExploreSearchMapAndDirectLink")]
    [TestCase(true, TestName = "RemovedListing_AdminApproved_DisappearsFromExploreSearchMapAndDirectLink")]
    public async Task RemovedListing_DisappearsFromExploreSearchLegacySearchMapAndDirectLink_ForDirectPublishedAndApprovedListings(
        bool approveByAdmin)
    {
        var suffix = approveByAdmin ? "approved" : "direct";
        var landlord = await RegisterAndLoginAsync($"landlord.t145.{suffix}@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync($"student.t145.{suffix}@ictu.edu.vn", "STUDENT");
        var (_, adminToken) = await CreateAdminSessionAsync($"admin.t145.{suffix}@ictu.edu.vn");

        var uniqueKeyword = $"T145Target{suffix}";
        var target = await CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            $"Phòng trọ {uniqueKeyword} gần cổng ICTU",
            approveByAdmin);
        var control = await CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            $"Phòng trọ đối chứng T145Control{suffix}",
            approveByAdmin);

        var polygon = EnclosingIctuPolygon();
        var filteredSearchUrl =
            $"/api/v1/rooms?campusId=campus-ictu&keyword={Uri.EscapeDataString(uniqueKeyword)}" +
            "&minPrice=1500000&maxPrice=2500000&minArea=18&maxArea=30&roomType=BoardingRoom" +
            "&amenities=wifi&amenities=aircon&latitude=21.5852&longitude=105.8074&radiusInKm=5";
        var legacySearchUrl =
            $"/api/rooms?campusId=campus-ictu&keyword={Uri.EscapeDataString(uniqueKeyword)}&minPrice=1500000&maxPrice=2500000";

        // 1. Before removal: verify target & control appear in Explore (primes cache), Search, Legacy Search, Map, and Direct Link.
        var exploreBefore = await GetJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?campusId=campus-ictu");
        var searchBefore = await GetJsonAsync<PagedResult<RoomListingDto>>(filteredSearchUrl);
        var legacySearchBefore = await GetJsonAsync<SearchRoomsResult>(legacySearchUrl);
        var mapBefore = await PostSpatialSearchAsync(polygon);
        var detailV1Before = await _client.GetAsync($"/api/v1/rooms/{target.ListingId}");
        var detailLegacyBefore = await _client.GetAsync($"/api/rooms/{target.ListingId}");

        Assert.Multiple(() =>
        {
            Assert.That(exploreBefore.Items.Select(x => x.Id), Does.Contain(target.ListingId));
            Assert.That(exploreBefore.Items.Select(x => x.Id), Does.Contain(control.ListingId));
            Assert.That(searchBefore.Items.Select(x => x.Id), Is.EqualTo(new[] { target.ListingId }));
            Assert.That(searchBefore.TotalCount, Is.EqualTo(1));
            Assert.That(legacySearchBefore.Items.Select(x => x.Id), Is.EqualTo(new[] { target.ListingId }));
            Assert.That(legacySearchBefore.TotalCount, Is.EqualTo(1));
            Assert.That(mapBefore.Items.Select(x => x.Id), Does.Contain(target.ListingId));
            Assert.That(mapBefore.Items.Select(x => x.Id), Does.Contain(control.ListingId));
            Assert.That(detailV1Before.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(detailLegacyBefore.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });

        // 2. Student reports the target listing and Admin removes it.
        var reportRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{target.ListingId}/reports",
            student.AccessToken,
            new SubmitListingReportRequest(ReportReason.SuspectedScam, "Tin đăng có dấu hiệu lừa đảo cọc"));
        Assert.That(reportRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var removeRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{target.ListingId}/remove",
            adminToken,
            new RemoveReportedListingRequest("Xác minh tin đăng vi phạm chính sách nền tảng"));
        Assert.That(removeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 3. Immediately after removal: target disappears from Explore, Search, Legacy Search, Map, and Direct Link; control remains.
        var exploreAfter = await GetJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?campusId=campus-ictu");
        var searchAfter = await GetJsonAsync<PagedResult<RoomListingDto>>(filteredSearchUrl);
        var legacySearchAfter = await GetJsonAsync<SearchRoomsResult>(legacySearchUrl);
        var mapAfter = await PostSpatialSearchAsync(polygon);
        var detailV1After = await _client.GetAsync($"/api/v1/rooms/{target.ListingId}");
        var detailLegacyAfter = await _client.GetAsync($"/api/rooms/{target.ListingId}");

        Assert.Multiple(() =>
        {
            Assert.That(exploreAfter.Items.Select(x => x.Id), Does.Not.Contain(target.ListingId));
            Assert.That(exploreAfter.Items.Select(x => x.Id), Does.Contain(control.ListingId));
            Assert.That(exploreAfter.TotalCount, Is.EqualTo(exploreBefore.TotalCount - 1));

            Assert.That(searchAfter.Items, Is.Empty);
            Assert.That(searchAfter.TotalCount, Is.EqualTo(0));

            Assert.That(legacySearchAfter.Items, Is.Empty);
            Assert.That(legacySearchAfter.TotalCount, Is.EqualTo(0));

            Assert.That(mapAfter.Items.Select(x => x.Id), Does.Not.Contain(target.ListingId));
            Assert.That(mapAfter.Items.Select(x => x.Id), Does.Contain(control.ListingId));
            Assert.That(mapAfter.TotalCount, Is.EqualTo(mapBefore.TotalCount - 1));

            Assert.That(detailV1After.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(detailLegacyAfter.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task RemovedListing_DirectLink_Returns404ForAllRolesOnPublicRoute_ExcludedFromSimilarRooms_AndAdminAuditStillAccessible()
    {
        var landlord = await RegisterAndLoginAsync("landlord.t145.directlink@ictu.edu.vn", "LANDLORD");
        var student = await RegisterAndLoginAsync("student.t145.directlink@ictu.edu.vn", "STUDENT");
        var (_, adminToken) = await CreateAdminSessionAsync("admin.t145.directlink@ictu.edu.vn");

        var removedListing = await CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            "Phòng bị gỡ kiểm tra direct link",
            approveByAdmin: false);
        var controlListing = await CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            "Phòng đối chứng cho SimilarRooms",
            approveByAdmin: false);

        // Seed an unavailable (Rented) verified room in the same price & area band so SimilarRooms is populated.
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

        const string removalReason = "Tin đăng không đúng thực tế theo xác minh của quản trị viên";
        var removeRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{removedListing.ListingId}/remove",
            adminToken,
            new RemoveReportedListingRequest(removalReason));
        Assert.That(removeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Public direct links must return 404 for Anonymous, Student, Landlord owner, and Admin alike.
        var anonV1 = await _client.GetAsync($"/api/v1/rooms/{removedListing.ListingId}");
        var anonLegacy = await _client.GetAsync($"/api/rooms/{removedListing.ListingId}");
        var studentV1 = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/rooms/{removedListing.ListingId}", student.AccessToken);
        var studentLegacy = await SendAuthorizedAsync(HttpMethod.Get, $"/api/rooms/{removedListing.ListingId}", student.AccessToken);
        var landlordV1 = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/rooms/{removedListing.ListingId}", landlord.AccessToken);
        var adminPublicV1 = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/rooms/{removedListing.ListingId}", adminToken);

        // SimilarRooms on an unavailable listing must never suggest the removed listing.
        var unavailableDetailRes = await _client.GetAsync($"/api/v1/rooms/{unavailableRoom.Id}");
        Assert.That(unavailableDetailRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var unavailableDetail = (await unavailableDetailRes.Content.ReadFromJsonAsync<RoomDetailsDto>())!;

        // Admin audit detail endpoint remains accessible to Admin (200) and blocked for Student/Landlord (403).
        var adminAuditRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/admin/rooms/{removedListing.ListingId}", adminToken);
        var studentAuditRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/admin/rooms/{removedListing.ListingId}", student.AccessToken);
        var landlordAuditRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/admin/rooms/{removedListing.ListingId}", landlord.AccessToken);
        var adminAuditDetail = (await adminAuditRes.Content.ReadFromJsonAsync<AdminRoomDetailDto>())!;

        Assert.Multiple(() =>
        {
            Assert.That(anonV1.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(anonLegacy.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(studentV1.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(studentLegacy.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(landlordV1.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(adminPublicV1.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            Assert.That(unavailableDetail.IsAvailable, Is.False);
            Assert.That(unavailableDetail.SimilarRooms.Select(r => r.Id), Does.Not.Contain(removedListing.ListingId));
            Assert.That(unavailableDetail.SimilarRooms.Select(r => r.Id), Does.Contain(controlListing.ListingId));

            Assert.That(adminAuditRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(adminAuditDetail.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(adminAuditDetail.RemovalReason, Is.EqualTo(removalReason));
            Assert.That(studentAuditRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(landlordAuditRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task RemovedListing_LandlordCannotRepublishEditUnpublishOrChangeCover_AndListingRemainsHiddenEverywhere()
    {
        var landlord = await RegisterAndLoginAsync("landlord.t145.republish@ictu.edu.vn", "LANDLORD");
        var (_, adminToken) = await CreateAdminSessionAsync("admin.t145.republish@ictu.edu.vn");

        const string uniqueKeyword = "T145NoRepublish";
        var listing = await CreateAndPublishListingAsync(
            landlord.AccessToken,
            adminToken,
            $"Phòng trọ {uniqueKeyword} bị cấm đăng lại",
            approveByAdmin: false);

        var coverImageId = listing.Images?.FirstOrDefault(i => !i.Is360)?.Id
            ?? listing.CoverImageId
            ?? RoomPhoto.CreateDeterministicLegacyId(listing.ImageUrls[0]);

        // Admin removes the listing.
        var removeRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/admin/rooms/{listing.ListingId}/remove",
            adminToken,
            new RemoveReportedListingRequest("Vi phạm quy định đăng tin nghiêm trọng"));
        Assert.That(removeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 1. Landlord's own listing summary reflects Removed state and CanPublish = false.
        var myListingsRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/landlord/listings", landlord.AccessToken);
        Assert.That(myListingsRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var myListings = (await myListingsRes.Content.ReadFromJsonAsync<List<LandlordListingSummaryResponse>>())!;
        var summary = myListings.Single(s => s.ListingId == listing.ListingId);

        // 2. Landlord attempts to republish (without cover and with cover), edit, unpublish, and change cover -> ALL 409 Conflict.
        var republishRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/listings/{listing.ListingId}/publish",
            landlord.AccessToken,
            new { });
        var republishWithCoverRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/listings/{listing.ListingId}/publish",
            landlord.AccessToken,
            new PublishListingRequest(coverImageId));

        using var updateForm = CreateMultipartListingForm("Chủ trọ cố gắng sửa để đăng lại", includeNewPhotos: false);
        using var updateReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/landlord/listings/{listing.ListingId}")
        {
            Content = updateForm
        };
        updateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var editRes = await _client.SendAsync(updateReq);

        var unpublishRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/listings/{listing.ListingId}/unpublish",
            landlord.AccessToken);

        var changeCoverRes = await SendAuthorizedAsync(
            HttpMethod.Patch,
            $"/api/v1/landlord/listings/{listing.ListingId}/cover",
            landlord.AccessToken,
            new SelectListingCoverRequest(coverImageId));

        // 3. Verify the removed listing STILL does not reappear anywhere publicly and stays Removed in persistence.
        var exploreAfter = await GetJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?campusId=campus-ictu");
        var searchAfter = await GetJsonAsync<PagedResult<RoomListingDto>>(
            $"/api/v1/rooms?campusId=campus-ictu&keyword={Uri.EscapeDataString(uniqueKeyword)}");
        var mapAfter = await PostSpatialSearchAsync(EnclosingIctuPolygon());
        var detailAfter = await _client.GetAsync($"/api/v1/rooms/{listing.ListingId}");
        var storedRoom = await _factory.RoomRepository.GetByIdAsync(listing.ListingId);
        var projected = _factory.RoomListingRepository.GetById(listing.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(summary.ModerationState, Is.EqualTo("Removed"));
            Assert.That(summary.IsPubliclyVisible, Is.False);
            Assert.That(summary.IsVerified, Is.False);
            Assert.That(summary.CanPublish, Is.False);

            Assert.That(republishRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(republishWithCoverRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(editRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(unpublishRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(changeCoverRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            Assert.That(exploreAfter.Items.Select(x => x.Id), Does.Not.Contain(listing.ListingId));
            Assert.That(searchAfter.Items, Is.Empty);
            Assert.That(mapAfter.Items.Select(x => x.Id), Does.Not.Contain(listing.ListingId));
            Assert.That(detailAfter.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            Assert.That(storedRoom, Is.Not.Null);
            Assert.That(storedRoom!.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(storedRoom.IsPublished, Is.False);
            Assert.That(storedRoom.IsDisplayable, Is.False);
            Assert.That(projected?.IsDisplayable, Is.False);
            Assert.That(_factory.RoomListingRepository.IsRemovedTombstone(listing.ListingId), Is.True);
        });
    }

    private async Task<ListingWriteResponse> CreateAndPublishListingAsync(
        string landlordToken,
        string adminToken,
        string title,
        bool approveByAdmin)
    {
        using var createForm = CreateMultipartListingForm(title, includeNewPhotos: true);
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings")
        {
            Content = createForm
        };
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlordToken);
        var createRes = await _client.SendAsync(createReq);
        Assert.That(createRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = (await createRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        if (approveByAdmin)
        {
            var approveRes = await SendAuthorizedAsync(
                HttpMethod.Post,
                $"/api/v1/admin/rooms/{created.ListingId}/approve",
                adminToken);
            Assert.That(approveRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            return created;
        }

        var publishRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/listings/{created.ListingId}/publish",
            landlordToken,
            new { });
        Assert.That(publishRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await publishRes.Content.ReadFromJsonAsync<ListingWriteResponse>())!;
    }

    private async Task<T> GetJsonAsync<T>(string url)
    {
        var response = await _client.GetAsync(url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"GET {url} failed with {response.StatusCode}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<PagedResult<SpatialRoomSearchResultDto>> PostSpatialSearchAsync(List<CoordinateDto> polygon)
    {
        var request = new SpatialRoomSearchRequestDto
        {
            PolygonCoordinates = polygon,
            MinPrice = 1_500_000m,
            MaxPrice = 2_500_000m,
            RoomType = "BoardingRoom",
            Amenities = [AmenityCatalog.Codes.Wifi, AmenityCatalog.Codes.AirConditioner],
            PageIndex = 1,
            PageSize = 20
        };
        using var response = await _client.PostAsJsonAsync("/api/v1/rooms/spatial-search", request);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await response.Content.ReadFromJsonAsync<PagedResult<SpatialRoomSearchResultDto>>())!;
    }

    private static List<CoordinateDto> EnclosingIctuPolygon() =>
    [
        new(21.580, 105.800),
        new(21.580, 105.815),
        new(21.595, 105.815),
        new(21.595, 105.800),
        new(21.580, 105.800)
    ];

    private static MultipartFormDataContent CreateMultipartListingForm(
        string title,
        bool includeNewPhotos = true,
        string? campusId = "campus-ictu")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(title), "title" },
            { new StringContent("1900000"), "monthlyRentVnd" },
            { new StringContent("500000"), "depositVnd" },
            { new StringContent("22"), "areaM2" },
            { new StringContent("BoardingRoom"), "roomType" },
            { new StringContent("Phòng khép kín đầy đủ tiện nghi gần trường ICTU"), "description" },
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
