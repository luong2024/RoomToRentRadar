using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;
using VerificationStatus = RoomToRentRadar.Domain.Enums.VerificationStatus;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public sealed class ExtendedListingIntegrationTests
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
    public async Task CreateUpdateAndDetailRoundTrip_PersistsEveryFieldAndMasksPublicContactUntilVerified()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);

        using var createForm = BuildFullExtendedForm(3);
        createForm.Add(new StringContent(Guid.NewGuid().ToString("D")), "landlordId");
        createForm.Add(new StringContent("true"), "isVerified");
        createForm.Add(new StringContent("Available"), "status");

        using var createResponse = await _client.PostAsync("/api/v1/landlord/listings", createForm);
        Assert.That(createResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = (await createResponse.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        var persistedAfterCreate = await _factory.RoomRepository.GetByIdAsync(created.ListingId);
        var landlordDetail = await _client.GetFromJsonAsync<LandlordListingDetailResponse>(
            $"/api/v1/landlord/listings/{created.ListingId}/detail");

        Assert.Multiple(() =>
        {
            Assert.That(persistedAfterCreate, Is.Not.Null);
            Assert.That(persistedAfterCreate!.LandlordId, Is.EqualTo(landlord.UserId));
            Assert.That(persistedAfterCreate.IsVerified, Is.False);
            Assert.That(persistedAfterCreate.IsPublished, Is.True);
            Assert.That(persistedAfterCreate.Status, Is.EqualTo(DetailRoomStatus.Available));
            Assert.That(persistedAfterCreate.AvailableRoomCount, Is.EqualTo(3));
            Assert.That(persistedAfterCreate.MaxOccupants, Is.EqualTo(2));
            Assert.That(persistedAfterCreate.AdministrativeAddress!.ProvinceCode, Is.EqualTo("19"));
            Assert.That(persistedAfterCreate.AdministrativeAddress.WardCode, Is.EqualTo("01840"));
            Assert.That(persistedAfterCreate.ContactInformation!.ContactPhone, Is.EqualTo("0901234567"));
            Assert.That(persistedAfterCreate.LandlordPhone, Is.EqualTo("0901234567"));
            Assert.That(persistedAfterCreate.Amenities, Has.Count.EqualTo(20));

            Assert.That(landlordDetail!.AvailableRoomCount, Is.EqualTo(3));
            Assert.That(landlordDetail.AvailableFrom, Is.EqualTo("2026-12-20"));
            Assert.That(landlordDetail.RentalFees!.ElectricityFee!.Amount, Is.EqualTo(3500m));
            Assert.That(landlordDetail.RentalFees.ElectricityFee.BillingType, Is.EqualTo("PerKwh"));
            Assert.That(landlordDetail.RentalFees.OtherFees, Has.Count.EqualTo(1));
            Assert.That(landlordDetail.AdministrativeAddress!.ProvinceName, Does.Contain("Thái Nguyên"));
            Assert.That(landlordDetail.ContactInformation!.ContactZalo, Is.EqualTo("0901234567"));
            Assert.That(landlordDetail.Facilities!.BathroomType, Is.EqualTo("Private"));
            Assert.That(landlordDetail.RentalRules!.CurfewTime, Is.EqualTo("23:00:00"));
        });

        // Partial update: change AvailableRoomCount to 0, AllowsPets to false, clear ContactZalo & AvailableFrom, empty Amenities.
        using var updateForm = new MultipartFormDataContent();
        updateForm.Add(new StringContent("Updated full listing"), "title");
        updateForm.Add(new StringContent("2600000"), "monthlyRentVnd");
        updateForm.Add(new StringContent("2500000"), "depositVnd");
        updateForm.Add(new StringContent("26"), "areaM2");
        updateForm.Add(new StringContent("BoardingRoom"), "roomType");
        updateForm.Add(new StringContent("0"), "availableRoomCount");
        updateForm.Add(new StringContent("null"), "availableFrom");
        updateForm.Add(new StringContent("""{"contactZalo":null}"""), "contactInformation");
        updateForm.Add(new StringContent("""{"allowsPets":false,"accessHoursType":"Unrestricted"}"""), "rentalRules");
        updateForm.Add(new StringContent("[]"), "amenities");

        using var updateResponse = await _client.PutAsync($"/api/v1/landlord/listings/{created.ListingId}", updateForm);
        Assert.That(updateResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var afterUpdateDetail = await _client.GetFromJsonAsync<LandlordListingDetailResponse>(
            $"/api/v1/landlord/listings/{created.ListingId}/detail");
        var afterUpdateRoom = await _factory.RoomRepository.GetByIdAsync(created.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(afterUpdateDetail!.AvailableRoomCount, Is.Zero);
            Assert.That(afterUpdateDetail.MaxOccupants, Is.EqualTo(2));
            Assert.That(afterUpdateDetail.AvailableFrom, Is.Null);
            Assert.That(afterUpdateDetail.ContactInformation!.ContactName, Is.EqualTo("Nguyen Van A"));
            Assert.That(afterUpdateDetail.ContactInformation.ContactZalo, Is.Null);
            Assert.That(afterUpdateDetail.RentalRules!.AllowsPets, Is.False);
            Assert.That(afterUpdateDetail.RentalRules.AccessHoursType, Is.EqualTo("Unrestricted"));
            Assert.That(afterUpdateDetail.RentalRules.CurfewTime, Is.Null);
            Assert.That(afterUpdateDetail.Amenities, Is.Empty);
            Assert.That(afterUpdateRoom!.AvailableRoomCount, Is.Zero);
            Assert.That(afterUpdateRoom.Amenities, Is.Empty);
        });

        // Simulate moderation approval & RoomListing sync, then verify public detail masking.
        afterUpdateRoom!.Amenities = [AmenityCatalog.Codes.AirConditioner, AmenityCatalog.Codes.Wifi];
        afterUpdateRoom.Status = DetailRoomStatus.Available;
        afterUpdateRoom.IsVerified = true;
        _factory.RoomRepository.Upsert(afterUpdateRoom);
        var projection = RoomListing.TryCreateFromRoom(afterUpdateRoom)!;
        await _factory.RoomListingRepository.AddAsync(projection);

        // Anonymous public detail -> phone & Zalo masked
        using var anonClient = _factory.CreateClient();
        var anonDetail = await anonClient.GetFromJsonAsync<RoomDetailsDto>($"/api/rooms/{created.ListingId}");

        // Verified student -> phone & contact revealed
        var verifiedToken = await CreateVerifiedStudentTokenAsync();
        using var verifiedClient = _factory.CreateClient();
        verifiedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", verifiedToken);
        var verifiedDetail = await verifiedClient.GetFromJsonAsync<RoomDetailsDto>($"/api/rooms/{created.ListingId}");

        // Verify search by synced amenity works on /api/v1/rooms
        var searchResult = await anonClient.GetFromJsonAsync<PagedResult<RoomListingDto>>("/api/v1/rooms?campusId=campus-ictu&amenities=aircon&amenities=wifi");

        Assert.Multiple(() =>
        {
            Assert.That(anonDetail!.LandlordPhone, Is.EqualTo("*** (Yêu cầu xác thực để xem)"));
            Assert.That(anonDetail.ContactInformation!.ContactPhone, Is.EqualTo("*** (Yêu cầu xác thực để xem)"));
            Assert.That(anonDetail.ContactInformation.ContactZalo, Is.Null);
            Assert.That(anonDetail.AvailableRoomCount, Is.Zero);
            Assert.That(anonDetail.RentalRules!.AllowsPets, Is.False);

            Assert.That(verifiedDetail!.LandlordPhone, Is.EqualTo("0901234567"));
            Assert.That(verifiedDetail.ContactInformation!.ContactPhone, Is.EqualTo("0901234567"));
            Assert.That(searchResult!.Items.Select(x => x.Id), Does.Contain(created.ListingId));
        });
    }

    [Test]
    public async Task MalformedJsonAndIntegerEnums_Return400WithoutUploadingPhotosOrMutatingDb()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);

        using var badJsonForm = BuildBaseForm(3);
        badJsonForm.Add(new StringContent("{invalid json"), "rentalRules");
        using var badJsonResp = await _client.PostAsync("/api/v1/landlord/listings", badJsonForm);

        using var intEnumForm = BuildBaseForm(3);
        intEnumForm.Add(new StringContent("""{"contactName":"A","contactPhone":"0901234567","landlordType":0}"""), "contactInformation");
        using var intEnumResp = await _client.PostAsync("/api/v1/landlord/listings", intEnumForm);

        Assert.Multiple(() =>
        {
            Assert.That(badJsonResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(intEnumResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(_factory.ListingImageStorage.StoredUrls, Is.Empty);
        });
    }

    [Test]
    public async Task LegacyRoomInPersistence_RemainsReadableAndEditableWithoutBackfillingFakeDefaults()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        var legacyRoom = new Room
        {
            Id = "legacy-db-room",
            CampusId = "campus-ictu",
            LandlordId = landlord.UserId,
            Title = "Legacy room",
            Address = "Old street",
            Price = 1500000m,
            Deposit = 0m,
            Area = 18,
            RoomType = "BoardingRoom",
            ImageUrls = ["https://img.test/1.jpg", "https://img.test/2.jpg", "https://img.test/3.jpg"],
            LandlordPhone = "0988112233",
            Amenities = ["Bed & wardrobe", "Independent access", "AC"],
            Status = DetailRoomStatus.Pending
        };
        _factory.RoomRepository.Upsert(legacyRoom);

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);
        var beforeEdit = await _client.GetFromJsonAsync<LandlordListingDetailResponse>("/api/v1/landlord/listings/legacy-db-room/detail");

        using var updateForm = new MultipartFormDataContent();
        updateForm.Add(new StringContent("Legacy room renamed"), "title");
        updateForm.Add(new StringContent("Old street"), "address");
        updateForm.Add(new StringContent("1600000"), "monthlyRentVnd");
        updateForm.Add(new StringContent("0"), "depositVnd");
        updateForm.Add(new StringContent("18"), "areaM2");
        updateForm.Add(new StringContent("BoardingRoom"), "roomType");

        using var editResp = await _client.PutAsync("/api/v1/landlord/listings/legacy-db-room", updateForm);
        var afterEdit = await _client.GetFromJsonAsync<LandlordListingDetailResponse>("/api/v1/landlord/listings/legacy-db-room/detail");
        var savedRoom = await _factory.RoomRepository.GetByIdAsync("legacy-db-room");

        Assert.Multiple(() =>
        {
            Assert.That(beforeEdit!.AvailableRoomCount, Is.Null);
            Assert.That(beforeEdit.ContactInformation, Is.Null);
            Assert.That(beforeEdit.Facilities, Is.Null);
            Assert.That(beforeEdit.RentalRules, Is.Null);
            Assert.That(editResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(afterEdit!.Title, Is.EqualTo("Legacy room renamed"));
            Assert.That(afterEdit.Amenities, Is.EqualTo(new[] { "Bed & wardrobe", "Independent access", "AC" }));
            Assert.That(savedRoom!.Amenities, Is.EqualTo(new[] { "Bed & wardrobe", "Independent access", "AC" }));
            Assert.That(afterEdit.AvailableRoomCount, Is.Null);
            Assert.That(afterEdit.Facilities, Is.Null);
        });
    }

    [Test]
    public async Task CreateListing_ExplicitNullOnNonNullableFieldsInTransitionalMode_Returns400ConsistentlyWithUpdate()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);

        using var nullProvinceForm = BuildBaseForm(3);
        nullProvinceForm.Add(new StringContent("null"), "provinceCode");
        using var nullProvinceResp = await _client.PostAsync("/api/v1/landlord/listings", nullProvinceForm);

        using var nullContactForm = BuildBaseForm(3);
        nullContactForm.Add(new StringContent("null"), "contactInformation");
        using var nullContactResp = await _client.PostAsync("/api/v1/landlord/listings", nullContactForm);

        Assert.Multiple(() =>
        {
            Assert.That(nullProvinceResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(nullContactResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(_factory.ListingImageStorage.StoredUrls, Is.Empty);
        });
    }

    [Test]
    public async Task DefaultOfficialValidation_RejectsLegacyPayloadAndDirectApiScalarBypassAttempts()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);

        // 1. Legacy payload omitting extended fields must be rejected by default without config overrides
        using var legacyForm = BuildBaseForm(3);
        using var legacyResponse = await _client.PostAsync("/api/v1/landlord/listings", legacyForm);
        using var legacyProblem = JsonDocument.Parse(await legacyResponse.Content.ReadAsStringAsync());

        // 2. Direct API bypass attempt with short title, low rent, excessive deposit, out-of-range area, and long description
        using var bypassForm = BuildFullExtendedForm(3);
        using var badScalarForm = new MultipartFormDataContent();
        foreach (var part in bypassForm)
        {
            var name = part.Headers.ContentDisposition?.Name?.Trim('"');
            if (name is "title" or "monthlyRentVnd" or "depositVnd" or "areaM2" or "description")
            {
                continue;
            }
            if (part.Headers.ContentDisposition?.FileName is { } fileName)
            {
                badScalarForm.Add(part, name!, fileName.Trim('"'));
            }
            else
            {
                badScalarForm.Add(part, name!);
            }
        }
        badScalarForm.Add(new StringContent("TooShort"), "title");
        badScalarForm.Add(new StringContent("50000"), "monthlyRentVnd");
        badScalarForm.Add(new StringContent("200000000"), "depositVnd");
        badScalarForm.Add(new StringContent("3"), "areaM2");
        badScalarForm.Add(new StringContent(new string('d', 2001)), "description");

        using var bypassResponse = await _client.PostAsync("/api/v1/landlord/listings", badScalarForm);
        using var bypassProblem = JsonDocument.Parse(await bypassResponse.Content.ReadAsStringAsync());

        Assert.Multiple(() =>
        {
            Assert.That(legacyResponse.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(legacyProblem.RootElement.GetProperty("errors").TryGetProperty("availableRoomCount", out _), Is.True);
            Assert.That(legacyProblem.RootElement.GetProperty("errors").TryGetProperty("provinceCode", out _), Is.True);
            Assert.That(legacyProblem.RootElement.GetProperty("errors").TryGetProperty("contactInformation", out _), Is.True);
            Assert.That(legacyProblem.RootElement.GetProperty("errors").TryGetProperty("facilities", out _), Is.True);
            Assert.That(legacyProblem.RootElement.GetProperty("errors").TryGetProperty("rentalRules", out _), Is.True);
            Assert.That(legacyProblem.RootElement.GetProperty("errors").TryGetProperty("coordinates", out _), Is.True);

            Assert.That(bypassResponse.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(bypassProblem.RootElement.GetProperty("errors").TryGetProperty("title", out _), Is.True);
            Assert.That(bypassProblem.RootElement.GetProperty("errors").TryGetProperty("monthlyRentVnd", out _), Is.True);
            Assert.That(bypassProblem.RootElement.GetProperty("errors").TryGetProperty("depositVnd", out _), Is.True);
            Assert.That(bypassProblem.RootElement.GetProperty("errors").TryGetProperty("areaM2", out _), Is.True);
            Assert.That(bypassProblem.RootElement.GetProperty("errors").TryGetProperty("description", out _), Is.True);
            Assert.That(_factory.ListingImageStorage.StoredUrls, Is.Empty);
        });
    }

    [Test]
    public async Task StrictCreateMode_RejectsLegacyPayloadMissingExtendedRequiredFields()
    {
        using var strictFactory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Listings:RequireExtendedFieldsOnCreate"] = "true"
                })));
        using var strictClient = strictFactory.CreateClient();
        var landlord = await RegisterAndLoginWithClientAsync(strictClient, "LANDLORD");
        strictClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);

        using var legacyForm = BuildBaseForm(3);
        using var response = await strictClient.PostAsync("/api/v1/landlord/listings", legacyForm);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(problem.RootElement.GetProperty("errors").TryGetProperty("availableRoomCount", out _), Is.True);
            Assert.That(problem.RootElement.GetProperty("errors").TryGetProperty("provinceCode", out _), Is.True);
            Assert.That(problem.RootElement.GetProperty("errors").TryGetProperty("contactInformation", out _), Is.True);
            Assert.That(problem.RootElement.GetProperty("errors").TryGetProperty("facilities", out _), Is.True);
            Assert.That(problem.RootElement.GetProperty("errors").TryGetProperty("rentalRules", out _), Is.True);
        });
    }

    [Test]
    public async Task UpdateAddressWithStructuredFields_RequiresNewCoordinatesAndReplacesSynthesizedAddress()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);

        using var createForm = BuildFullExtendedForm(3);
        using var createResp = await _client.PostAsync("/api/v1/landlord/listings", createForm);
        Assert.That(createResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = (await createResp.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        // Change streetAddress without coordinates -> 400
        using var missingCoordsForm = new MultipartFormDataContent();
        missingCoordsForm.Add(new StringContent("Extended room listing"), "title");
        missingCoordsForm.Add(new StringContent("2500000"), "monthlyRentVnd");
        missingCoordsForm.Add(new StringContent("2500000"), "depositVnd");
        missingCoordsForm.Add(new StringContent("25"), "areaM2");
        missingCoordsForm.Add(new StringContent("BoardingRoom"), "roomType");
        missingCoordsForm.Add(new StringContent("99 Updated Street"), "streetAddress");
        using var missingCoordsResp = await _client.PutAsync($"/api/v1/landlord/listings/{created.ListingId}", missingCoordsForm);
        Assert.That(missingCoordsResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // Change province, ward, streetAddress WITH valid new coordinates -> 200 and updated synthesized address
        using var validMoveForm = new MultipartFormDataContent();
        validMoveForm.Add(new StringContent("Extended room listing"), "title");
        validMoveForm.Add(new StringContent("2500000"), "monthlyRentVnd");
        validMoveForm.Add(new StringContent("2500000"), "depositVnd");
        validMoveForm.Add(new StringContent("25"), "areaM2");
        validMoveForm.Add(new StringContent("BoardingRoom"), "roomType");
        validMoveForm.Add(new StringContent("01"), "provinceCode");
        validMoveForm.Add(new StringContent("00004"), "wardCode");
        validMoveForm.Add(new StringContent("99 Updated Street"), "streetAddress");
        validMoveForm.Add(new StringContent("21.0333"), "latitude");
        validMoveForm.Add(new StringContent("105.8222"), "longitude");

        using var moveResp = await _client.PutAsync($"/api/v1/landlord/listings/{created.ListingId}", validMoveForm);
        Assert.That(moveResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var detail = await _client.GetFromJsonAsync<LandlordListingDetailResponse>($"/api/v1/landlord/listings/{created.ListingId}/detail");
        var room = await _factory.RoomRepository.GetByIdAsync(created.ListingId);
        Assert.Multiple(() =>
        {
            Assert.That(detail!.AdministrativeAddress!.ProvinceCode, Is.EqualTo("01"));
            Assert.That(detail.AdministrativeAddress.WardCode, Is.EqualTo("00004"));
            Assert.That(detail.Address, Does.Contain("99 Updated Street"));
            Assert.That(detail.Address, Does.Contain("Hà Nội"));
            Assert.That(detail.Latitude, Is.EqualTo(21.0333));
            Assert.That(detail.Longitude, Is.EqualTo(105.8222));
            Assert.That(room!.AdministrativeAddress!.ProvinceCode, Is.EqualTo("01"));
        });
    }

    [Test]
    public async Task CreateAndUpdate_MassAssignmentOfPrivilegedFields_IsIgnoredByBackend()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        var spoofedOwnerId = Guid.NewGuid();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);

        using var createForm = BuildFullExtendedForm(0);
        createForm.Add(new StringContent("false"), "publishImmediately");
        createForm.Add(new StringContent("true"), "isVerified");
        createForm.Add(new StringContent("true"), "isPublished");
        createForm.Add(new StringContent("Available"), "status");
        createForm.Add(new StringContent("Verified"), "moderationStatus");
        createForm.Add(new StringContent(spoofedOwnerId.ToString()), "landlordId");

        using var createResp = await _client.PostAsync("/api/v1/landlord/listings", createForm);
        Assert.That(createResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = (await createResp.Content.ReadFromJsonAsync<ListingWriteResponse>())!;
        var storedAfterCreate = await _factory.RoomRepository.GetByIdAsync(created.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(created.IsVerified, Is.False);
            Assert.That(created.IsPublished, Is.False);
            Assert.That(created.IsPubliclyVisible, Is.False);
            Assert.That(storedAfterCreate!.LandlordId, Is.EqualTo(landlord.UserId));
            Assert.That(storedAfterCreate.IsVerified, Is.False);
            Assert.That(storedAfterCreate.ModerationStatus, Is.EqualTo(ModerationStatus.Unpublished));
        });

        using var updateForm = new MultipartFormDataContent();
        updateForm.Add(new StringContent("Mass Assignment Check Title"), "title");
        updateForm.Add(new StringContent("2500000"), "monthlyRentVnd");
        updateForm.Add(new StringContent("1000000"), "depositVnd");
        updateForm.Add(new StringContent("25"), "areaM2");
        updateForm.Add(new StringContent("BoardingRoom"), "roomType");
        updateForm.Add(new StringContent("true"), "isVerified");
        updateForm.Add(new StringContent("Verified"), "moderationStatus");
        updateForm.Add(new StringContent(spoofedOwnerId.ToString()), "landlordId");

        using var updateResp = await _client.PutAsync($"/api/v1/landlord/listings/{created.ListingId}", updateForm);
        Assert.That(updateResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var storedAfterUpdate = await _factory.RoomRepository.GetByIdAsync(created.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(storedAfterUpdate!.LandlordId, Is.EqualTo(landlord.UserId));
            Assert.That(storedAfterUpdate.IsVerified, Is.False);
            Assert.That(storedAfterUpdate.ModerationStatus, Is.EqualTo(ModerationStatus.Unpublished));
        });
    }

    [Test]
    public async Task UnpublishAndRepublishLifecycle_TogglesPublicVisibilityAndContactMaskingWithoutAdminApproval()
    {
        var landlord = await RegisterAndLoginAsync("LANDLORD");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", landlord.AccessToken);

        // 1. Direct publish on Create without Admin approval
        using var createForm = BuildFullExtendedForm(3);
        using var createResp = await _client.PostAsync("/api/v1/landlord/listings", createForm);
        Assert.That(createResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = (await createResp.Content.ReadFromJsonAsync<ListingWriteResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(created.IsPublished, Is.True);
            Assert.That(created.IsVerified, Is.False);
            Assert.That(created.IsPubliclyVisible, Is.True);
        });

        // 2. Update availableRoomCount -> 0
        using var roomCountForm = new MultipartFormDataContent();
        roomCountForm.Add(new StringContent("Extended room listing"), "title");
        roomCountForm.Add(new StringContent("2500000"), "monthlyRentVnd");
        roomCountForm.Add(new StringContent("2500000"), "depositVnd");
        roomCountForm.Add(new StringContent("25"), "areaM2");
        roomCountForm.Add(new StringContent("BoardingRoom"), "roomType");
        roomCountForm.Add(new StringContent("0"), "availableRoomCount");
        using var countResp = await _client.PutAsync($"/api/v1/landlord/listings/{created.ListingId}", roomCountForm);
        Assert.That(countResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 3. Unpublish -> public detail returns 404 (hidden)
        using var unpublishResp = await _client.PostAsync($"/api/v1/landlord/listings/{created.ListingId}/unpublish", null);
        Assert.That(unpublishResp.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        using var anonClient = _factory.CreateClient();
        using var hiddenDetailResp = await anonClient.GetAsync($"/api/rooms/{created.ListingId}");
        Assert.That(hiddenDetailResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        // 4. Re-publish directly without Admin approval -> public detail visible again with contact masking intact
        using var republishResp = await _client.PostAsJsonAsync($"/api/v1/landlord/listings/{created.ListingId}/publish", new { });
        Assert.That(republishResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var republished = (await republishResp.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        var anonDetail = await anonClient.GetFromJsonAsync<RoomDetailsDto>($"/api/rooms/{created.ListingId}");
        var verifiedToken = await CreateVerifiedStudentTokenAsync();
        using var verifiedClient = _factory.CreateClient();
        verifiedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", verifiedToken);
        var verifiedDetail = await verifiedClient.GetFromJsonAsync<RoomDetailsDto>($"/api/rooms/{created.ListingId}");

        Assert.Multiple(() =>
        {
            Assert.That(republished.IsPublished, Is.True);
            Assert.That(republished.IsPubliclyVisible, Is.True);
            Assert.That(anonDetail!.AvailableRoomCount, Is.Zero);
            Assert.That(anonDetail.ContactInformation!.ContactPhone, Is.EqualTo("*** (Yêu cầu xác thực để xem)"));
            Assert.That(anonDetail.ContactInformation.ContactZalo, Is.Null);
            Assert.That(verifiedDetail!.ContactInformation!.ContactPhone, Is.EqualTo("0901234567"));
            Assert.That(verifiedDetail.ContactInformation.ContactZalo, Is.EqualTo("0901234567"));
        });
    }

    [Test]
    public async Task CrossTenantAuthorization_BlocksAnonymousStudentAndOtherLandlordAcrossUs08Endpoints()
    {
        var owner = await RegisterAndLoginAsync("LANDLORD");
        var otherLandlord = await RegisterAndLoginAsync("LANDLORD");
        var student = await RegisterAndLoginAsync("STUDENT");

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", owner.AccessToken);
        using var createForm = BuildFullExtendedForm(3);
        using var createResp = await _client.PostAsync("/api/v1/landlord/listings", createForm);
        Assert.That(createResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = (await createResp.Content.ReadFromJsonAsync<ListingWriteResponse>())!;

        // 1. Anonymous caller -> 401
        using var anonClient = _factory.CreateClient();
        using var anonList = await anonClient.GetAsync("/api/v1/landlord/listings");
        using var anonDetail = await anonClient.GetAsync($"/api/v1/landlord/listings/{created.ListingId}/detail");
        using var anonPublish = await anonClient.PostAsJsonAsync($"/api/v1/landlord/listings/{created.ListingId}/publish", new { });
        using var anonUnpublish = await anonClient.PostAsync($"/api/v1/landlord/listings/{created.ListingId}/unpublish", null);

        // 2. Student caller -> 403
        using var studentClient = _factory.CreateClient();
        studentClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", student.AccessToken);
        using var studentList = await studentClient.GetAsync("/api/v1/landlord/listings");
        using var studentCreate = await studentClient.PostAsync("/api/v1/landlord/listings", BuildFullExtendedForm(3));
        using var studentUnpublish = await studentClient.PostAsync($"/api/v1/landlord/listings/{created.ListingId}/unpublish", null);

        // 3. Other Landlord caller -> 404/403 (concealed / forbidden) and zero mutation
        using var otherClient = _factory.CreateClient();
        otherClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherLandlord.AccessToken);
        using var otherDetail = await otherClient.GetAsync($"/api/v1/landlord/listings/{created.ListingId}/detail");
        using var otherCoords = await otherClient.GetAsync($"/api/v1/landlord/listings/{created.ListingId}");
        using var otherUpdate = await otherClient.PutAsync($"/api/v1/landlord/listings/{created.ListingId}", BuildFullExtendedForm(0));
        using var otherPublish = await otherClient.PostAsJsonAsync($"/api/v1/landlord/listings/{created.ListingId}/publish", new { });
        using var otherUnpublish = await otherClient.PostAsync($"/api/v1/landlord/listings/{created.ListingId}/unpublish", null);

        var roomAfterAttempts = await _factory.RoomRepository.GetByIdAsync(created.ListingId);

        Assert.Multiple(() =>
        {
            Assert.That(anonList.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(anonDetail.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(anonPublish.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(anonUnpublish.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            Assert.That(studentList.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(studentCreate.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(studentUnpublish.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            Assert.That(otherDetail.StatusCode, Is.EqualTo(HttpStatusCode.NotFound).Or.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(otherCoords.StatusCode, Is.EqualTo(HttpStatusCode.NotFound).Or.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(otherUpdate.StatusCode, Is.EqualTo(HttpStatusCode.NotFound).Or.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(otherPublish.StatusCode, Is.EqualTo(HttpStatusCode.NotFound).Or.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(otherUnpublish.StatusCode, Is.EqualTo(HttpStatusCode.NotFound).Or.EqualTo(HttpStatusCode.Forbidden));

            Assert.That(roomAfterAttempts!.LandlordId, Is.EqualTo(owner.UserId));
            Assert.That(roomAfterAttempts.IsPublished, Is.True);
        });
    }

    private async Task<string> CreateVerifiedStudentTokenAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var verifiedUser = User.RegisterLocalUser(
            EmailAddress.Create($"verified-{Guid.NewGuid():N}@ictu.edu.vn"),
            "hashed-password",
            UserRole.Student,
            now);
        verifiedUser.MarkAsVerified(now);
        verifiedUser.AcceptTerms(AuthWebApplicationFactory.TestTermsVersion, now);
        verifiedUser.AcceptPrivacy(AuthWebApplicationFactory.TestPrivacyVersion, now);
        verifiedUser.ConfirmAge18Plus(now);

        var userDoc = CosmosUnitOfWork.MapUserToDocument(verifiedUser);
        await _factory.CosmosDb.Users.CreateItemAsync(userDoc, userDoc.Id);

        var tokenService = _factory.Services.GetRequiredService<ITokenService>();
        return tokenService.GenerateAccessToken(verifiedUser, now).Token;
    }

    private Task<AuthSessionResponse> RegisterAndLoginAsync(string role) =>
        RegisterAndLoginWithClientAsync(_client, role);

    private static async Task<AuthSessionResponse> RegisterAndLoginWithClientAsync(HttpClient client, string role)
    {
        var email = $"ext-{Guid.NewGuid():N}@example.test";
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "StrongPassword123!", role, TermsAccepted: true, TermsVersion: "2026-01", PrivacyAccepted: true, PrivacyVersion: "2026-01", AgeConfirmed: true, TermsDocumentHash: AuthWebApplicationFactory.TestTermsDocumentHash, PrivacyDocumentHash: AuthWebApplicationFactory.TestPrivacyDocumentHash));
        Assert.That(reg.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await login.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
    }

    private static MultipartFormDataContent BuildBaseForm(int photoCount)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent("Extended room listing"), "title");
        content.Add(new StringContent("10 Street A"), "address");
        content.Add(new StringContent("2500000"), "monthlyRentVnd");
        content.Add(new StringContent("2500000"), "depositVnd");
        content.Add(new StringContent("25"), "areaM2");
        content.Add(new StringContent("BoardingRoom"), "roomType");
        content.Add(new StringContent("Full amenities"), "description");
        for (var i = 0; i < photoCount; i++)
        {
            var photo = new ByteArrayContent([1, 2, 3]);
            photo.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            content.Add(photo, "photos", $"photo-{i}.png");
        }
        return content;
    }

    private static MultipartFormDataContent BuildFullExtendedForm(int photoCount)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent("Extended room listing"), "title");
        content.Add(new StringContent("2500000"), "monthlyRentVnd");
        content.Add(new StringContent("2500000"), "depositVnd");
        content.Add(new StringContent("25"), "areaM2");
        content.Add(new StringContent("BoardingRoom"), "roomType");
        content.Add(new StringContent("Full amenities"), "description");
        content.Add(new StringContent("21.5928"), "latitude");
        content.Add(new StringContent("105.8442"), "longitude");
        content.Add(new StringContent("3"), "availableRoomCount");
        content.Add(new StringContent("2"), "maxOccupants");
        content.Add(new StringContent("2026-12-20"), "availableFrom");
        content.Add(new StringContent("19"), "provinceCode");
        content.Add(new StringContent("01840"), "wardCode");
        content.Add(new StringContent("10 Street A"), "streetAddress");
        content.Add(new StringContent("""
            {
              "electricityFee": { "amount": 3500, "billingType": "PerKwh" },
              "waterFee": { "amount": 100000, "billingType": "PerPersonPerMonth" },
              "garbageFee": { "amount": 20000, "billingType": "PerRoomPerMonth" },
              "internetFee": { "amount": 0, "billingType": "IncludedInRent" },
              "parkingFee": { "amount": 50000, "billingType": "PerVehiclePerMonth" }
            }
            """), "fees");
        content.Add(new StringContent("""[{"name":"Cleaning","amount":30000,"billingType":"PerRoomPerMonth"}]"""), "otherFees");
        content.Add(new StringContent("""{"contactName":"Nguyen Van A","contactPhone":"0901234567","contactZalo":"0901234567","landlordType":"Owner"}"""), "contactInformation");
        content.Add(new StringContent("""
            [
              "AirConditioner","WaterHeater","Refrigerator","Bed","Wardrobe",
              "StudyDesk","Fan","KitchenCounter","FullyFurnished","Balcony",
              "Window","Mezzanine","ClothesDryingArea","Wifi","SecurityCamera",
              "SecureGate","FireSafetyEquipment","EmergencyExit","SecurityGuard","PrivateDoorLock"
            ]
            """), "amenities");
        content.Add(new StringContent("""{"washingMachineType":"Shared","bathroomType":"Private","kitchenType":"Private","parkingType":"Shared"}"""), "facilities");
        content.Add(new StringContent("""
            {
              "accessHoursType": "Curfew",
              "curfewTime": "23:00:00",
              "livesWithLandlord": false,
              "allowsPets": true,
              "allowsCooking": true,
              "visitorPolicy": "Conditional",
              "visitorConditions": "No overnight stay",
              "tenantGenderPreference": "Any",
              "minimumLeaseMonths": 3,
              "paymentCycleMonths": 1,
              "hasRentalContract": true
            }
            """), "rentalRules");
        for (var i = 0; i < photoCount; i++)
        {
            var photo = new ByteArrayContent([1, 2, 3]);
            photo.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            content.Add(photo, "photos", $"photo-{i}.png");
        }
        return content;
    }
}
