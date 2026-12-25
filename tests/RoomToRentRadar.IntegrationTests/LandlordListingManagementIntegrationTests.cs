namespace RoomToRentRadar.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;
using VerificationStatus = RoomToRentRadar.Domain.Enums.VerificationStatus;

public sealed class LandlordListingManagementIntegrationTests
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
    public async Task LandlordReadEndpoints_RequireLandlordRoleAndConcealOtherOwnersListings()
    {
        var owner = await RegisterAndLoginAsync("LANDLORD");
        var otherLandlord = await RegisterAndLoginAsync("LANDLORD");
        var student = await RegisterAndLoginAsync("STUDENT");
        var created = await CreateListingAsync(owner.AccessToken, "Owner A Listing");

        using var anonList = await _client.GetAsync("/api/v1/landlord/listings");
        using var anonDetail = await _client.GetAsync($"/api/v1/landlord/listings/{created.ListingId}/detail");

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", student.AccessToken);
        using var studentList = await _client.GetAsync("/api/v1/landlord/listings");
        using var studentDetail = await _client.GetAsync($"/api/v1/landlord/listings/{created.ListingId}/detail");

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherLandlord.AccessToken);
        using var otherDetail = await _client.GetAsync($"/api/v1/landlord/listings/{created.ListingId}/detail");
        var otherList = await _client.GetFromJsonAsync<List<LandlordListingSummaryResponse>>("/api/v1/landlord/listings");

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", owner.AccessToken);
        using var missingDetail = await _client.GetAsync("/api/v1/landlord/listings/missing-id/detail");

        Assert.Multiple(() =>
        {
            Assert.That(anonList.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(anonDetail.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(studentList.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(studentDetail.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(otherDetail.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(otherList, Is.Empty);
            Assert.That(missingDetail.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task MyListingsAndDetail_IncludePendingAndVerifiedAndPreserveDataAcrossEditAndUnpublish()
    {
        var owner = await RegisterAndLoginAsync("LANDLORD");
        var other = await RegisterAndLoginAsync("LANDLORD");
        var unpublishedCreated = await CreateListingAsync(owner.AccessToken, "Unpublished Studio", 21.5851, 105.8071, publishImmediately: false);
        var verifiedCreated = await CreateListingAsync(owner.AccessToken, "Verified Studio", 21.5862, 105.8082);
        await CreateListingAsync(other.AccessToken, "Other Landlord Listing");
        await PublishListingForTestAsync(verifiedCreated);

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", owner.AccessToken);
        var myListings = await _client.GetFromJsonAsync<List<LandlordListingSummaryResponse>>("/api/v1/landlord/listings");
        var detail = await _client.GetFromJsonAsync<LandlordListingDetailResponse>($"/api/v1/landlord/listings/{unpublishedCreated.ListingId}/detail");

        Assert.Multiple(() =>
        {
            Assert.That(myListings, Is.Not.Null);
            Assert.That(myListings, Has.Count.EqualTo(2));
            Assert.That(myListings!.Select(x => x.ListingId), Is.EquivalentTo(new[] { unpublishedCreated.ListingId, verifiedCreated.ListingId }));

            var unpublishedSummaryBefore = myListings!.Single(x => x.ListingId == unpublishedCreated.ListingId);
            Assert.That(unpublishedSummaryBefore.ModerationState, Is.EqualTo("Unpublished"));
            Assert.That(unpublishedSummaryBefore.IsPubliclyVisible, Is.False);

            var verifiedSummary = myListings!.Single(x => x.ListingId == verifiedCreated.ListingId);
            Assert.That(verifiedSummary.ModerationState, Is.EqualTo("Verified"));
            Assert.That(verifiedSummary.IsPubliclyVisible, Is.True);

            Assert.That(detail, Is.Not.Null);
            Assert.That(detail!.Title, Is.EqualTo("Unpublished Studio"));
            Assert.That(detail.ImageUrls, Has.Count.EqualTo(3));
            Assert.That(detail.Latitude, Is.EqualTo(21.5851));
            Assert.That(detail.Longitude, Is.EqualTo(105.8071));
        });

        // Edit keeping 2 existing images + adding 1 new image while preserving coordinates and hidden status
        using var editForm = CreateForm(1, "Updated Unpublished Studio", includeExtended: false);
        foreach (var retained in detail!.ImageUrls.Take(2))
        {
            editForm.Add(new StringContent(retained), "imageUrlsToRetain");
        }
        using var editResponse = await _client.PutAsync($"/api/v1/landlord/listings/{unpublishedCreated.ListingId}", editForm);
        Assert.That(editResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var editedDetail = await _client.GetFromJsonAsync<LandlordListingDetailResponse>($"/api/v1/landlord/listings/{unpublishedCreated.ListingId}/detail");
        Assert.Multiple(() =>
        {
            Assert.That(editedDetail!.Title, Is.EqualTo("Updated Unpublished Studio"));
            Assert.That(editedDetail.IsPubliclyVisible, Is.False);
            Assert.That(editedDetail.ImageUrls, Has.Count.EqualTo(3));
            Assert.That(editedDetail.ImageUrls, Does.Contain(detail.ImageUrls[0]));
            Assert.That(editedDetail.ImageUrls, Does.Contain(detail.ImageUrls[1]));
            Assert.That(editedDetail.Latitude, Is.EqualTo(21.5851));
            Assert.That(editedDetail.Longitude, Is.EqualTo(105.8071));
        });

        // Unpublish the verified listing: stays in My Listings, hidden from public search
        using var unpublishResponse = await _client.PostAsync($"/api/v1/landlord/listings/{verifiedCreated.ListingId}/unpublish", null);
        Assert.That(unpublishResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var afterUnpublishMyListings = await _client.GetFromJsonAsync<List<LandlordListingSummaryResponse>>("/api/v1/landlord/listings");
        var unpublishedSummary = afterUnpublishMyListings!.Single(x => x.ListingId == verifiedCreated.ListingId);
        var publicSearch = await _client.GetFromJsonAsync<SearchRoomsResult>("/api/rooms");
        var campusPublicSearch = await _client.GetFromJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?CampusId=campus-ictu");

        Assert.Multiple(() =>
        {
            Assert.That(unpublishedSummary.IsPubliclyVisible, Is.False);
            Assert.That(unpublishedSummary.IsVerified, Is.False);
            Assert.That(publicSearch!.Items.Select(x => x.Id), Does.Not.Contain(verifiedCreated.ListingId));
            Assert.That(campusPublicSearch!.Items.Select(x => x.Id), Does.Not.Contain(verifiedCreated.ListingId));
        });
    }

    private async Task PublishListingForTestAsync(ListingWriteResponse created)
    {
        var room = await _factory.RoomRepository.GetByIdAsync(created.ListingId);
        Assert.That(room, Is.Not.Null);
        room!.Status = RoomStatus.Available;
        room.IsVerified = true;
        _factory.RoomRepository.Upsert(room);

        await _factory.RoomListingRepository.AddAsync(new RoomListing(
            room.Id, room.Title, room.Description, new Money(room.Price, "VND"), room.Area,
            room.Address, new GeoLocation(21.5862, 105.8082), ListingRoomStatus.Available,
            VerificationStatus.Verified, "campus-ictu", room.ThumbnailUrl));
    }

    private async Task<AuthSessionResponse> RegisterAndLoginAsync(string role)
    {
        var email = $"mgmt-{Guid.NewGuid():N}@example.test";
        var registration = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "StrongPassword123!", role, TermsAccepted: true, TermsVersion: "2026-01", PrivacyAccepted: true, PrivacyVersion: "2026-01", AgeConfirmed: true, TermsDocumentHash: AuthWebApplicationFactory.TestTermsDocumentHash, PrivacyDocumentHash: AuthWebApplicationFactory.TestPrivacyDocumentHash));
        Assert.That(registration.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await response.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
    }

    private async Task<ListingWriteResponse> CreateListingAsync(
        string accessToken, string title, double? latitude = null, double? longitude = null, bool? publishImmediately = null)
    {
        using var form = CreateForm(3, title);
        var effectiveLat = latitude ?? 21.5855;
        var effectiveLon = longitude ?? 105.8075;
        form.Add(new StringContent(effectiveLat.ToString(System.Globalization.CultureInfo.InvariantCulture)), "latitude");
        form.Add(new StringContent(effectiveLon.ToString(System.Globalization.CultureInfo.InvariantCulture)), "longitude");
        if (publishImmediately.HasValue)
        {
            form.Add(new StringContent(publishImmediately.Value ? "true" : "false"), "publishImmediately");
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/landlord/listings") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var response = await _client.SendAsync(request);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        return (await response.Content.ReadFromJsonAsync<ListingWriteResponse>())!;
    }

    private static MultipartFormDataContent CreateForm(int photoCount, string title, bool includeExtended = true)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(title), "title");
        content.Add(new StringContent("2500000"), "monthlyRentVnd");
        content.Add(new StringContent("1000000"), "depositVnd");
        content.Add(new StringContent("22"), "areaM2");
        content.Add(new StringContent("BoardingRoom"), "roomType");
        content.Add(new StringContent("Test description"), "description");
        if (includeExtended)
        {
            content.Add(new StringContent("2"), "availableRoomCount");
            content.Add(new StringContent("2"), "maxOccupants");
            content.Add(new StringContent("19"), "provinceCode");
            content.Add(new StringContent("01840"), "wardCode");
            content.Add(new StringContent("10 Campus Street"), "streetAddress");
            content.Add(new StringContent("""{"contactName":"Owner A","contactPhone":"0901234567","landlordType":"Owner"}"""), "contactInformation");
            content.Add(new StringContent("""{"washingMachineType":"Shared","bathroomType":"Private","kitchenType":"Private","parkingType":"Shared"}"""), "facilities");
            content.Add(new StringContent("""{"accessHoursType":"Unrestricted","livesWithLandlord":false,"allowsPets":false,"allowsCooking":true,"visitorPolicy":"Allowed","tenantGenderPreference":"Any","minimumLeaseMonths":3,"paymentCycleMonths":1,"hasRentalContract":true}"""), "rentalRules");
        }
        for (var i = 0; i < photoCount; i++)
        {
            var photo = new ByteArrayContent([1, 2, 3]);
            photo.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            content.Add(photo, "photos", $"photo-{i}.png");
        }
        return content;
    }
}
