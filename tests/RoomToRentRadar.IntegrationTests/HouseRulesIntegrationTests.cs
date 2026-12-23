using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.IntegrationTests;

public class HouseRulesIntegrationTests
{
    private AuthWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        Environment.SetEnvironmentVariable("CosmosDb__AccountEndpoint", "in-memory");
        Environment.SetEnvironmentVariable("CosmosDb__DatabaseName", "IntegrationTestDb");
    }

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
    public async Task HouseRules_Lifecycle_WithRbacVersioningAndConcurrency_ShouldBehaveCorrectly()
    {
        var ownerAuth = await RegisterAndLoginAsync("landlord.owner@ictu.edu.vn", "LANDLORD");
        var otherLandlordAuth = await RegisterAndLoginAsync("landlord.other@ictu.edu.vn", "LANDLORD");
        var studentAuth = await RegisterAndLoginAsync("student.viewer@ictu.edu.vn", "STUDENT");

        var room = new Room
        {
            Id = "room-hr-01",
            Title = "Phòng gần ICTU",
            Price = 2200000m,
            Area = 22,
            Address = "Đường Z115",
            LandlordId = ownerAuth.UserId,
            LandlordPhone = "0988000111",
            Status = RoomStatus.Available,
            IsVerified = true,
            HouseRules = ["Legacy rule 1"]
        };
        _factory.RoomRepository.Upsert(room);

        // 1. Anonymous GET returns legacy fallback
        var getInitialResponse = await _client.GetAsync($"/api/v1/rooms/{room.Id}/house-rules");
        Assert.That(getInitialResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var initialDto = await getInitialResponse.Content.ReadFromJsonAsync<RoomHouseRulesDto>();
        Assert.That(initialDto, Is.Not.Null);
        Assert.That(initialDto!.IsLegacyFallback, Is.True);

        var updatePayloadV1 = new UpdateHouseRulesRequest(
            QuietHours: "22:00 - 06:00",
            GuestPolicy: "Guests allowed until 21:30",
            CookingRules: "Electric cooker allowed",
            ParkingRules: "Free 1 motorbike",
            AdditionalRules: ["No pets"],
            ChangeNote: "Initial structured rules");

        // 2. Anonymous PUT -> 401
        var anonPut = await _client.PutAsJsonAsync($"/api/v1/rooms/{room.Id}/house-rules", updatePayloadV1);
        Assert.That(anonPut.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        // 3. Student PUT -> 403
        var studentPut = await SendAuthorizedPutAsync($"/api/v1/rooms/{room.Id}/house-rules", studentAuth.AccessToken, updatePayloadV1);
        Assert.That(studentPut.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        // 4. Other Landlord PUT -> 403
        var otherLandlordPut = await SendAuthorizedPutAsync($"/api/v1/rooms/{room.Id}/house-rules", otherLandlordAuth.AccessToken, updatePayloadV1);
        Assert.That(otherLandlordPut.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        // 5. Owner Landlord PUT -> 200 (v1)
        var ownerPutV1 = await SendAuthorizedPutAsync($"/api/v1/rooms/{room.Id}/house-rules", ownerAuth.AccessToken, updatePayloadV1);
        Assert.That(ownerPutV1.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var v1Dto = await ownerPutV1.Content.ReadFromJsonAsync<RoomHouseRulesDto>();
        Assert.Multiple(() =>
        {
            Assert.That(v1Dto!.Version, Is.EqualTo(1));
            Assert.That(v1Dto.LandlordId, Is.EqualTo(ownerAuth.UserId));
        });

        // 5b. No-op PUT with identical rules -> stays at v1
        var noOpPut = await SendAuthorizedPutAsync($"/api/v1/rooms/{room.Id}/house-rules", ownerAuth.AccessToken, updatePayloadV1 with { ExpectedVersion = 1 });
        Assert.That(noOpPut.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var noOpDto = await noOpPut.Content.ReadFromJsonAsync<RoomHouseRulesDto>();
        Assert.That(noOpDto!.Version, Is.EqualTo(1));

        // 6. Owner Landlord PUT -> 200 (v2)
        var updatePayloadV2 = new UpdateHouseRulesRequest(
            QuietHours: "23:00 - 06:00",
            GuestPolicy: "Guests allowed until 22:00",
            CookingRules: "Electric cooker allowed",
            ParkingRules: "Free 1 motorbike, 50k for 2nd",
            AdditionalRules: ["No pets", "Keep corridor clean"],
            ChangeNote: "Extended quiet hours",
            ExpectedVersion: 1);

        var ownerPutV2 = await SendAuthorizedPutAsync($"/api/v1/rooms/{room.Id}/house-rules", ownerAuth.AccessToken, updatePayloadV2);
        Assert.That(ownerPutV2.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var v2Dto = await ownerPutV2.Content.ReadFromJsonAsync<RoomHouseRulesDto>();
        Assert.That(v2Dto!.Version, Is.EqualTo(2));

        // 7. Stale ExpectedVersion -> 409 Conflict
        var stalePut = await SendAuthorizedPutAsync($"/api/v1/rooms/{room.Id}/house-rules", ownerAuth.AccessToken, updatePayloadV2);
        Assert.That(stalePut.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        // 8. History endpoint returns [v2, v1]
        var historyResponse = await _client.GetAsync($"/api/v1/rooms/{room.Id}/house-rules/versions");
        Assert.That(historyResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var history = await historyResponse.Content.ReadFromJsonAsync<List<HouseRulesVersionDto>>();
        Assert.That(history, Is.Not.Null);
        Assert.That(history!.Select(h => h.Version), Is.EqualTo(new[] { 2, 1 }));

        // 9. Room details includes StructuredHouseRules at v2
        var roomDetailResponse = await _client.GetAsync($"/api/rooms/{room.Id}");
        Assert.That(roomDetailResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var roomDetail = await roomDetailResponse.Content.ReadFromJsonAsync<RoomDetailsDto>();
        Assert.That(roomDetail?.StructuredHouseRules?.Version, Is.EqualTo(2));
    }

    [Test]
    public async Task LegacyRoomWithoutLandlordId_Returns403UntilAdminAssignsVerifiedLandlord()
    {
        var landlordAuth = await RegisterAndLoginAsync("legacy.landlord@ictu.edu.vn", "LANDLORD");

        var legacyRoom = new Room
        {
            Id = "room-legacy-no-owner",
            Title = "Phòng cũ chưa gán chủ phòng",
            Price = 1800000m,
            Area = 18,
            Address = "Đường Z115",
            LandlordId = null,
            Status = RoomStatus.Available,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(legacyRoom);

        var payload = new UpdateHouseRulesRequest(
            QuietHours: "22:00 - 06:00",
            GuestPolicy: "No overnight guests",
            CookingRules: "Electric cooker allowed",
            ParkingRules: "Free 1 motorbike");

        // 1. Before ownership assignment, landlord gets 403 Forbidden
        var beforeAssign = await SendAuthorizedPutAsync($"/api/v1/rooms/{legacyRoom.Id}/house-rules", landlordAuth.AccessToken, payload);
        Assert.That(beforeAssign.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        // 2. Non-admin cannot assign room landlord -> 403 Forbidden
        var nonAdminAssign = await SendAuthorizedPutAsync(
            $"/api/v1/rooms/{legacyRoom.Id}/landlord",
            landlordAuth.AccessToken,
            new AssignRoomLandlordRequest(landlordAuth.UserId));
        Assert.That(nonAdminAssign.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        // 3. Admin assigns verified landlord -> 204 NoContent
        var adminToken = await CreateAdminAccessTokenAsync();
        var adminAssign = await SendAuthorizedPutAsync(
            $"/api/v1/rooms/{legacyRoom.Id}/landlord",
            adminToken,
            new AssignRoomLandlordRequest(landlordAuth.UserId));
        Assert.That(adminAssign.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        // 4. Assigned landlord can now create/update house rules -> 200 OK
        var afterAssign = await SendAuthorizedPutAsync($"/api/v1/rooms/{legacyRoom.Id}/house-rules", landlordAuth.AccessToken, payload);
        Assert.That(afterAssign.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var createdDto = await afterAssign.Content.ReadFromJsonAsync<RoomHouseRulesDto>();
        Assert.Multiple(() =>
        {
            Assert.That(createdDto!.Version, Is.EqualTo(1));
            Assert.That(createdDto.LandlordId, Is.EqualTo(landlordAuth.UserId));
        });
    }

    [Test]
    public async Task ReassignLandlordOwnership_OldLandlordGets403_NewLandlordUpdatesSuccessfully_AndHistoryPreserved()
    {
        var landlordA = await RegisterAndLoginAsync($"landlord.a.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var landlordB = await RegisterAndLoginAsync($"landlord.b.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var room = new Room
        {
            Id = $"room-reassign-{Guid.NewGuid():N}",
            Title = "Room Reassign Ownership Test",
            Price = 1800000m,
            Area = 22,
            Address = "Thai Nguyen",
            LandlordId = landlordA.UserId,
            Status = RoomStatus.Available,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(room);

        // 1. Landlord A creates v1
        var v1Payload = new UpdateHouseRulesRequest(
            QuietHours: "22:00 - 06:00",
            GuestPolicy: "No overnight guests",
            CookingRules: "Electric cooker allowed",
            ParkingRules: "Free 1 motorbike",
            ChangeNote: "Initial rules by A",
            ExpectedVersion: 0);
        var v1Res = await SendAuthorizedPutAsync($"/api/v1/rooms/{room.Id}/house-rules", landlordA.AccessToken, v1Payload);
        Assert.That(v1Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // 2. Admin reassigns room to Landlord B
        var adminToken = await CreateAdminAccessTokenAsync();
        var assignRes = await SendAuthorizedPutAsync(
            $"/api/v1/rooms/{room.Id}/landlord",
            adminToken,
            new AssignRoomLandlordRequest(landlordB.UserId));
        Assert.That(assignRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        // 3. Old landlord A gets 403 Forbidden
        var v2ByAPayload = new UpdateHouseRulesRequest(
            QuietHours: "23:00 - 06:00",
            GuestPolicy: "No overnight guests",
            CookingRules: "Electric cooker allowed",
            ParkingRules: "Free 1 motorbike",
            ExpectedVersion: 1);
        var v2ByARes = await SendAuthorizedPutAsync($"/api/v1/rooms/{room.Id}/house-rules", landlordA.AccessToken, v2ByAPayload);
        Assert.That(v2ByARes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        // 4. New landlord B updates to v2 -> 200 OK with current LandlordId == B
        var v2ByBPayload = new UpdateHouseRulesRequest(
            QuietHours: "23:00 - 06:00",
            GuestPolicy: "Guests until 22:00",
            CookingRules: "Electric cooker allowed",
            ParkingRules: "Free 1 motorbike",
            ChangeNote: "Updated by new landlord B",
            ExpectedVersion: 1);
        var v2ByBRes = await SendAuthorizedPutAsync($"/api/v1/rooms/{room.Id}/house-rules", landlordB.AccessToken, v2ByBPayload);
        Assert.That(v2ByBRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var updatedDto = await v2ByBRes.Content.ReadFromJsonAsync<RoomHouseRulesDto>();

        var getRes = await _client.GetAsync($"/api/v1/rooms/{room.Id}/house-rules");
        Assert.That(getRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var fetchedDto = await getRes.Content.ReadFromJsonAsync<RoomHouseRulesDto>();

        var historyRes = await _client.GetAsync($"/api/v1/rooms/{room.Id}/house-rules/versions");
        Assert.That(historyRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var history = await historyRes.Content.ReadFromJsonAsync<List<HouseRulesVersionDto>>();

        Assert.Multiple(() =>
        {
            Assert.That(updatedDto!.Version, Is.EqualTo(2));
            Assert.That(updatedDto.LandlordId, Is.EqualTo(landlordB.UserId));
            Assert.That(fetchedDto!.LandlordId, Is.EqualTo(landlordB.UserId));
            Assert.That(history!.Select(h => h.Version), Is.EqualTo(new[] { 2, 1 }));
        });
    }

    [Test]
    public async Task LegacyMigration_WhenExpectedVersionZeroAndVersion1Exists_Returns409Conflict()
    {
        var landlordAuth = await RegisterAndLoginAsync($"landlord.legacy.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var room = new Room
        {
            Id = $"room-legacy-race-{Guid.NewGuid():N}",
            Title = "Legacy Migration Race Test",
            Price = 1600000m,
            Area = 20,
            Address = "Thai Nguyen",
            LandlordId = landlordAuth.UserId,
            Status = RoomStatus.Available,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(room);

        var session1Payload = new UpdateHouseRulesRequest(
            QuietHours: "22:00 - 06:00",
            GuestPolicy: "No overnight guests",
            CookingRules: "Electric cooker allowed",
            ParkingRules: "Free 1 motorbike",
            ChangeNote: "First migration",
            ExpectedVersion: 0);
        var session1Res = await SendAuthorizedPutAsync($"/api/v1/rooms/{room.Id}/house-rules", landlordAuth.AccessToken, session1Payload);
        Assert.That(session1Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Second concurrent session migrating from legacy fallback (ExpectedVersion = 0) must get 409 Conflict
        var session2Payload = new UpdateHouseRulesRequest(
            QuietHours: "23:00 - 06:00",
            GuestPolicy: "Guests until 21:00",
            CookingRules: "Electric cooker allowed",
            ParkingRules: "Free 1 motorbike",
            ChangeNote: "Stale migration",
            ExpectedVersion: 0);
        var session2Res = await SendAuthorizedPutAsync($"/api/v1/rooms/{room.Id}/house-rules", landlordAuth.AccessToken, session2Payload);
        Assert.That(session2Res.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    [Test]
    public async Task PutHouseRules_WithExpandedStructuredFields_PersistsVersionHistoryAndValidatesCurfew()
    {
        var landlordAuth = await RegisterAndLoginAsync($"landlord.expanded.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var room = new Room
        {
            Id = $"room-expanded-{Guid.NewGuid():N}",
            Title = "Expanded House Rules Test Room",
            Price = 1800000m,
            Area = 22,
            Address = "Thai Nguyen",
            LandlordId = landlordAuth.UserId,
            Status = RoomStatus.Available,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(room);

        var invalidCurfewRes = await SendAuthorizedPutAsync(
            $"/api/v1/rooms/{room.Id}/house-rules",
            landlordAuth.AccessToken,
            new UpdateHouseRulesRequest(
                QuietHours: "22:30 - 06:00",
                GuestPolicy: "Until 22:00",
                CookingRules: "Allowed",
                ParkingRules: "1 motorbike",
                ExpectedVersion: 0,
                AccessHoursType: RoomToRentRadar.Domain.Enums.AccessHoursType.Curfew,
                CurfewTime: null));
        Assert.That(invalidCurfewRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        var expandedRes = await SendAuthorizedPutAsync(
            $"/api/v1/rooms/{room.Id}/house-rules",
            landlordAuth.AccessToken,
            new UpdateHouseRulesRequest(
                QuietHours: "22:30 - 06:00",
                GuestPolicy: "Conditional",
                CookingRules: "Allowed",
                ParkingRules: "1 motorbike",
                AdditionalRules: ["No smoking"],
                ChangeNote: "Add structured lease & pet rules",
                ExpectedVersion: 0,
                AccessHoursType: RoomToRentRadar.Domain.Enums.AccessHoursType.Curfew,
                CurfewTime: "23:00",
                LivesWithLandlord: false,
                AllowsPets: false,
                AllowsCooking: true,
                VisitorPolicy: RoomToRentRadar.Domain.Enums.VisitorPolicy.Conditional,
                VisitorConditions: "Before 21:30",
                TenantGenderPreference: RoomToRentRadar.Domain.Enums.TenantGenderPreference.Female,
                MinimumLeaseMonths: 6,
                PaymentCycleMonths: 3,
                HasRentalContract: true));
        Assert.That(expandedRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var expandedDto = (await expandedRes.Content.ReadFromJsonAsync<RoomHouseRulesDto>())!;

        var historyAfterExpanded = await _client.GetFromJsonAsync<List<HouseRulesVersionDto>>(
            $"/api/v1/rooms/{room.Id}/house-rules/versions");

        Assert.That(historyAfterExpanded, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(expandedDto.Version, Is.EqualTo(1));
            Assert.That(expandedDto.AccessHoursType, Is.EqualTo(RoomToRentRadar.Domain.Enums.AccessHoursType.Curfew));
            Assert.That(expandedDto.CurfewTime, Is.EqualTo("23:00"));
            Assert.That(expandedDto.LivesWithLandlord, Is.False);
            Assert.That(expandedDto.AllowsPets, Is.False);
            Assert.That(expandedDto.AllowsCooking, Is.True);
            Assert.That(expandedDto.VisitorPolicy, Is.EqualTo(RoomToRentRadar.Domain.Enums.VisitorPolicy.Conditional));
            Assert.That(expandedDto.VisitorConditions, Is.EqualTo("Before 21:30"));
            Assert.That(expandedDto.TenantGenderPreference, Is.EqualTo(RoomToRentRadar.Domain.Enums.TenantGenderPreference.Female));
            Assert.That(expandedDto.MinimumLeaseMonths, Is.EqualTo(6));
            Assert.That(expandedDto.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(expandedDto.HasRentalContract, Is.True);
            Assert.That(historyAfterExpanded!.First().Version, Is.EqualTo(1));
            Assert.That(historyAfterExpanded.First().PaymentCycleMonths, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task CreateAndEditListing_WithRentalRules_SyncsVersionedHouseRulesWithHouseRulesApi()
    {
        var landlordAuth = await RegisterAndLoginAsync($"landlord.sync.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", landlordAuth.AccessToken);

        using var createForm = new MultipartFormDataContent();
        createForm.Add(new StringContent("Synced listing with house rules"), "title");
        createForm.Add(new StringContent("2400000"), "monthlyRentVnd");
        createForm.Add(new StringContent("2400000"), "depositVnd");
        createForm.Add(new StringContent("24"), "areaM2");
        createForm.Add(new StringContent("BoardingRoom"), "roomType");
        createForm.Add(new StringContent("Clean room"), "description");
        createForm.Add(new StringContent("21.5928"), "latitude");
        createForm.Add(new StringContent("105.8442"), "longitude");
        createForm.Add(new StringContent("2"), "availableRoomCount");
        createForm.Add(new StringContent("2"), "maxOccupants");
        createForm.Add(new StringContent("19"), "provinceCode");
        createForm.Add(new StringContent("01840"), "wardCode");
        createForm.Add(new StringContent("10 Street A"), "streetAddress");
        createForm.Add(new StringContent("""["Wifi","AirConditioner"]"""), "amenities");
        createForm.Add(new StringContent("""
            {
              "electricityFee": { "amount": 3500, "billingType": "PerKwh" },
              "waterFee": { "amount": 100000, "billingType": "PerPersonPerMonth" },
              "garbageFee": { "amount": 20000, "billingType": "PerRoomPerMonth" },
              "internetFee": { "amount": 0, "billingType": "IncludedInRent" },
              "parkingFee": { "amount": 50000, "billingType": "PerVehiclePerMonth" }
            }
            """), "fees");
        createForm.Add(new StringContent("""{"contactName":"Nguyen Van A","contactPhone":"0901234567","landlordType":"Owner"}"""), "contactInformation");
        createForm.Add(new StringContent("""{"washingMachineType":"Shared","bathroomType":"Private","kitchenType":"Private","parkingType":"Shared"}"""), "facilities");
        createForm.Add(new StringContent("""
            {
              "accessHoursType": "Curfew",
              "curfewTime": "23:00:00",
              "livesWithLandlord": false,
              "allowsPets": false,
              "allowsCooking": true,
              "visitorPolicy": "Conditional",
              "visitorConditions": "Before 21:30",
              "tenantGenderPreference": "Female",
              "minimumLeaseMonths": 6,
              "paymentCycleMonths": 1,
              "hasRentalContract": true
            }
            """), "rentalRules");
        for (var i = 0; i < 3; i++)
        {
            var photo = new ByteArrayContent([1, 2, 3]);
            photo.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            createForm.Add(photo, "photos", $"photo-{i}.png");
        }

        using var createRes = await _client.PostAsync("/api/v1/landlord/listings", createForm);
        var createBody = await createRes.Content.ReadAsStringAsync();
        Assert.That(createRes.StatusCode, Is.EqualTo(HttpStatusCode.Created), createBody);
        var created = System.Text.Json.JsonSerializer.Deserialize<ListingWriteResponse>(
            createBody,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;

        var rulesV1 = await _client.GetFromJsonAsync<RoomHouseRulesDto>($"/api/v1/rooms/{created.ListingId}/house-rules");
        Assert.Multiple(() =>
        {
            Assert.That(rulesV1, Is.Not.Null);
            Assert.That(rulesV1!.IsLegacyFallback, Is.False);
            Assert.That(rulesV1.Version, Is.EqualTo(1));
            Assert.That(rulesV1.AccessHoursType, Is.EqualTo(RoomToRentRadar.Domain.Enums.AccessHoursType.Curfew));
            Assert.That(rulesV1.CurfewTime, Is.EqualTo("23:00"));
            Assert.That(rulesV1.AllowsPets, Is.False);
            Assert.That(rulesV1.MinimumLeaseMonths, Is.EqualTo(6));
            Assert.That(rulesV1.PaymentCycleMonths, Is.EqualTo(1));
        });

        // Edit Listing changes PaymentCycleMonths to 3 -> bumps HouseRules to v2
        using var updateForm = new MultipartFormDataContent();
        updateForm.Add(new StringContent("Synced listing with house rules"), "title");
        updateForm.Add(new StringContent("2400000"), "monthlyRentVnd");
        updateForm.Add(new StringContent("2400000"), "depositVnd");
        updateForm.Add(new StringContent("24"), "areaM2");
        updateForm.Add(new StringContent("BoardingRoom"), "roomType");
        updateForm.Add(new StringContent("""{"paymentCycleMonths":3,"allowsPets":true}"""), "rentalRules");

        using var updateRes = await _client.PutAsync($"/api/v1/landlord/listings/{created.ListingId}", updateForm);
        Assert.That(updateRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var rulesV2 = await _client.GetFromJsonAsync<RoomHouseRulesDto>($"/api/v1/rooms/{created.ListingId}/house-rules");
        Assert.Multiple(() =>
        {
            Assert.That(rulesV2!.Version, Is.EqualTo(2));
            Assert.That(rulesV2.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(rulesV2.AllowsPets, Is.True);
            Assert.That(rulesV2.MinimumLeaseMonths, Is.EqualTo(6));
        });

        // House Rules API updates CurfewTime -> bumps to v3 and syncs back to Listing Detail
        var putRulesRes = await SendAuthorizedPutAsync(
            $"/api/v1/rooms/{created.ListingId}/house-rules",
            landlordAuth.AccessToken,
            new UpdateHouseRulesRequest(
                QuietHours: "22:30 - 06:00",
                GuestPolicy: "Before 21:30",
                CookingRules: "Cooking allowed",
                ParkingRules: "Free parking",
                ExpectedVersion: 2,
                CurfewTime: "22:30"));
        Assert.That(putRulesRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var history = await _client.GetFromJsonAsync<List<HouseRulesVersionDto>>(
            $"/api/v1/rooms/{created.ListingId}/house-rules/versions");
        var landlordDetail = await _client.GetFromJsonAsync<LandlordListingDetailResponse>(
            $"/api/v1/landlord/listings/{created.ListingId}/detail");

        Assert.Multiple(() =>
        {
            Assert.That(history!.Select(h => h.Version), Is.EqualTo(new[] { 3, 2, 1 }));
            Assert.That(landlordDetail!.RentalRules!.CurfewTime, Is.EqualTo("22:30:00"));
            Assert.That(landlordDetail.RentalRules.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(landlordDetail.RentalRules.AllowsPets, Is.True);
            Assert.That(landlordDetail.RentalRules.MinimumLeaseMonths, Is.EqualTo(6));
        });
        // Edit Listing with 420-char VisitorConditions -> truncates GuestPolicy to 300 while keeping full VisitorConditions
        var longConditions = new string('a', 420);
        using var longConditionForm = new MultipartFormDataContent();
        longConditionForm.Add(new StringContent("Synced listing with house rules"), "title");
        longConditionForm.Add(new StringContent("2400000"), "monthlyRentVnd");
        longConditionForm.Add(new StringContent("2400000"), "depositVnd");
        longConditionForm.Add(new StringContent("24"), "areaM2");
        longConditionForm.Add(new StringContent("BoardingRoom"), "roomType");
        longConditionForm.Add(new StringContent($$"""{"visitorPolicy":"Conditional","visitorConditions":"{{longConditions}}"}"""), "rentalRules");

        using var longRes = await _client.PutAsync($"/api/v1/landlord/listings/{created.ListingId}", longConditionForm);
        Assert.That(longRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var rulesV4 = await _client.GetFromJsonAsync<RoomHouseRulesDto>($"/api/v1/rooms/{created.ListingId}/house-rules");
        Assert.Multiple(() =>
        {
            Assert.That(rulesV4!.Version, Is.EqualTo(4));
            Assert.That(rulesV4.GuestPolicy.Length, Is.EqualTo(HouseRulesPolicy.MaxRuleSectionLength));
            Assert.That(rulesV4.VisitorConditions, Is.EqualTo(longConditions));
        });
    }

    [Test]
    public async Task AnonymousGetHouseRulesAndVersions_WhenRoomRemovedByAdmin_Return404NotFound()
    {
        var landlordAuth = await RegisterAndLoginAsync("landlord.hr.removed@ictu.edu.vn", "LANDLORD");
        var adminToken = await CreateAdminAccessTokenAsync();

        var room = new Room
        {
            Id = "room-hr-removed-anon",
            CampusId = "campus-ictu",
            Title = "Phòng có nội quy rồi bị admin gỡ",
            Price = 2_100_000m,
            Area = 21,
            Address = "Đường Z115",
            LandlordId = landlordAuth.UserId,
            Status = RoomStatus.Available,
            IsVerified = true,
            IsPublished = true,
            ModerationStatus = RoomToRentRadar.Domain.Enums.ModerationStatus.Approved
        };
        _factory.RoomRepository.Upsert(room);

        var putRes = await SendAuthorizedPutAsync(
            $"/api/v1/rooms/{room.Id}/house-rules",
            landlordAuth.AccessToken,
            new UpdateHouseRulesRequest(
                QuietHours: "22:00 - 06:00",
                GuestPolicy: "No overnight guests",
                CookingRules: "Electric cooker allowed",
                ParkingRules: "Free 1 motorbike",
                ChangeNote: "Initial rules",
                ExpectedVersion: 0));
        Assert.That(putRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Before removal: anonymous client can read both house rules and version history.
        var rulesBefore = await _client.GetAsync($"/api/v1/rooms/{room.Id}/house-rules");
        var versionsBefore = await _client.GetAsync($"/api/v1/rooms/{room.Id}/house-rules/versions");
        Assert.Multiple(() =>
        {
            Assert.That(rulesBefore.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(versionsBefore.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });

        // Admin removes the listing.
        var removeRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/admin/rooms/{room.Id}/remove")
        {
            Content = JsonContent.Create(new RemoveReportedListingRequest("Tin đăng vi phạm nghiêm trọng"))
        };
        removeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var removeRes = await _client.SendAsync(removeRequest);
        Assert.That(removeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // After removal: anonymous client receives 404 NotFound for both endpoints.
        var rulesAfter = await _client.GetAsync($"/api/v1/rooms/{room.Id}/house-rules");
        var versionsAfter = await _client.GetAsync($"/api/v1/rooms/{room.Id}/house-rules/versions");
        Assert.Multiple(() =>
        {
            Assert.That(rulesAfter.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(versionsAfter.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task PutHouseRules_WhenRoomRemovedByAdmin_ForLandlord_Returns409ConflictAndDoesNotCreateNewVersion()
    {
        var landlordAuth = await RegisterAndLoginAsync($"landlord.hr.removed.put.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var adminToken = await CreateAdminAccessTokenAsync();

        var room = new Room
        {
            Id = $"room-hr-removed-put-{Guid.NewGuid():N}",
            CampusId = "campus-ictu",
            Title = "Phòng bị gỡ không cho sửa nội quy",
            Price = 2_100_000m,
            Area = 21,
            Address = "Đường Z115",
            LandlordId = landlordAuth.UserId,
            Status = RoomStatus.Available,
            IsVerified = true,
            IsPublished = true,
            ModerationStatus = RoomToRentRadar.Domain.Enums.ModerationStatus.Approved
        };
        _factory.RoomRepository.Upsert(room);

        var initialPutRes = await SendAuthorizedPutAsync(
            $"/api/v1/rooms/{room.Id}/house-rules",
            landlordAuth.AccessToken,
            new UpdateHouseRulesRequest(
                QuietHours: "22:00 - 06:00",
                GuestPolicy: "No overnight guests",
                CookingRules: "Electric cooker allowed",
                ParkingRules: "Free 1 motorbike",
                ChangeNote: "Initial rules",
                ExpectedVersion: 0));
        Assert.That(initialPutRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var removeRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/admin/rooms/{room.Id}/remove")
        {
            Content = JsonContent.Create(new RemoveReportedListingRequest("Tin đăng vi phạm"))
        };
        removeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var removeRes = await _client.SendAsync(removeRequest);
        Assert.That(removeRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var updateAfterRemovalRes = await SendAuthorizedPutAsync(
            $"/api/v1/rooms/{room.Id}/house-rules",
            landlordAuth.AccessToken,
            new UpdateHouseRulesRequest(
                QuietHours: "23:00 - 06:00",
                GuestPolicy: "Updated policy",
                CookingRules: "Updated cooking",
                ParkingRules: "Updated parking",
                ChangeNote: "Should be blocked",
                ExpectedVersion: 1));

        Assert.That(updateAfterRemovalRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        using var scope = _factory.Services.CreateScope();
        var houseRulesRepo = scope.ServiceProvider.GetRequiredService<IHouseRulesRepository>();
        var stored = await houseRulesRepo.GetByRoomIdAsync(room.Id);
        Assert.That(stored?.CurrentVersion, Is.EqualTo(1));
    }

    private async Task<string> CreateAdminAccessTokenAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var adminUser = User.ProvisionAdminUser(
            EmailAddress.Create("admin.verifier@ictu.edu.vn"),
            "hashed-password",
            DateTimeOffset.UtcNow);
        await userRepository.AddAsync(adminUser);
        await unitOfWork.SaveChangesAsync();
        return tokenService.GenerateAccessToken(adminUser, DateTimeOffset.UtcNow).Token;
    }

    private async Task<AuthSessionResponse> RegisterAndLoginAsync(string email, string role)
    {
        var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "StrongPassword123!", role));
        Assert.That(reg.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        return (await login.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
    }

    private Task<HttpResponseMessage> SendAuthorizedPutAsync<T>(string url, string token, T body)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, url)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(request);
    }
}
