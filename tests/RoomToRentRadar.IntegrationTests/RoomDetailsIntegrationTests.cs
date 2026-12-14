using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Outbound.Authentication;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomDetailsStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.IntegrationTests;

public class RoomDetailsIntegrationTests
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
    public async Task GetRoomDetails_InMemoryMode_AnonymousUser_ShouldMaskLandlordPhone()
    {
        // Arrange
        var room = new Room
        {
            Id = "room-avail-01",
            Title = "Phòng trọ tiện nghi gần trường ICTU",
            Description = "Đầy đủ điều hòa, nóng lạnh, ban công thoáng",
            Price = 2500000m,
            Area = 25,
            Address = "Số 123 Đường Z115, Thái Nguyên",
            LandlordPhone = "0987654321",
            Status = RoomDetailsStatus.Available,
            IsVerified = true,
            RoomType = "Khép kín"
        };
        _factory.RoomRepository.Upsert(room);

        // Act - Call GET /api/rooms/{id} directly in in-memory mode anonymously
        var response = await _client.GetAsync($"/api/rooms/{room.Id}");

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var dto = await response.Content.ReadFromJsonAsync<RoomDetailsDto>();
        Assert.That(dto, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(dto!.Id, Is.EqualTo(room.Id));
            Assert.That(dto.IsAvailable, Is.True);
            Assert.That(dto.LandlordPhone, Is.EqualTo("*** (Yêu cầu xác thực để xem)"));
            Assert.That(dto.Address, Is.EqualTo(room.Address));
        });
    }

    [Test]
    public async Task GetRoomDetails_WhenUserIsSignedIn_ShouldReturnActualLandlordPhoneAndContactDetails()
    {
        // Arrange - Seed room with structured ContactInformation
        var contact = ContactInformation.Create("Nguyễn Văn Chủ", "0912345678", "0912345678", LandlordType.Owner);
        var room = new Room
        {
            Id = "room-avail-02",
            Title = "Phòng trọ giá rẻ",
            Price = 1800000m,
            Area = 20,
            Address = "Ngõ 45 Quang Trung, Thái Nguyên",
            Status = RoomDetailsStatus.Available,
            IsPublished = true,
            IsVerified = false
        };
        room.UpdateContactInformation(contact);
        _factory.RoomRepository.Upsert(room);

        // Register and sign in a normal student user (US02 AC4: signed-in users see landlord phone)
        var registerResponse = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(
            "signedin.student@ictu.edu.vn",
            "StrongPassword123!",
            "STUDENT"));
        Assert.That(registerResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var loginResponse = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(
            "signedin.student@ictu.edu.vn",
            "StrongPassword123!"));
        Assert.That(loginResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var authPayload = await loginResponse.Content.ReadFromJsonAsync<AuthSessionResponse>();
        Assert.That(authPayload, Is.Not.Null);

        // Act - Call with JWT from signed-in user
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{room.Id}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authPayload!.AccessToken);
        var response = await _client.SendAsync(request);

        // Assert - Phone and Zalo are revealed to signed-in user
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var dto = await response.Content.ReadFromJsonAsync<RoomDetailsDto>();
        Assert.That(dto, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(dto!.LandlordPhone, Is.EqualTo("0912345678"));
            Assert.That(dto.ContactInformation, Is.Not.Null);
            Assert.That(dto.ContactInformation!.ContactName, Is.EqualTo("Nguyễn Văn Chủ"));
            Assert.That(dto.ContactInformation.ContactPhone, Is.EqualTo("0912345678"));
            Assert.That(dto.ContactInformation.ContactZalo, Is.EqualTo("0912345678"));
            Assert.That(dto.ContactInformation.LandlordType, Is.EqualTo("Owner"));
        });
    }

    [Test]
    public async Task GetRoomDetails_WithExpiredOrInvalidBearerToken_Returns401UnauthorizedForClientTokenRefresh()
    {
        var contact = ContactInformation.Create("Nguyễn Văn Chủ", "0912345678", "0912345678", LandlordType.Owner);
        var room = new Room
        {
            Id = "room-invalid-jwt-01",
            Title = "Phòng trọ gần ICTU",
            Price = 2200000m,
            Area = 22,
            Address = "Số 15 Tân Thịnh, Thái Nguyên",
            Status = RoomDetailsStatus.Available,
            IsPublished = true
        };
        room.UpdateContactInformation(contact);
        _factory.RoomRepository.Upsert(room);

        // Issue a genuinely expired JWT for an existing active user to simulate access token expiration on mobile
        var now = DateTimeOffset.UtcNow;
        var expiredUser = User.RegisterLocalUser(
            EmailAddress.Create($"expired-{Guid.NewGuid():N}@ictu.edu.vn"),
            "hashed-password",
            UserRole.Student,
            now.AddHours(-3));
        var userDoc = CosmosUnitOfWork.MapUserToDocument(expiredUser);
        await _factory.CosmosDb.Users.CreateItemAsync(userDoc, userDoc.Id);

        var tokenService = _factory.Services.GetRequiredService<ITokenService>();
        var expiredJwt = tokenService.GenerateAccessToken(expiredUser, now.AddHours(-2)).Token;
        var refreshedJwt = tokenService.GenerateAccessToken(expiredUser, now).Token;

        using var expiredLegacyReq = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{room.Id}");
        expiredLegacyReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", expiredJwt);
        using var expiredLegacyResp = await _client.SendAsync(expiredLegacyReq);

        using var expiredV1Req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/rooms/{room.Id}");
        expiredV1Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", expiredJwt);
        using var expiredV1Resp = await _client.SendAsync(expiredV1Req);

        using var invalidV1Req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/rooms/{room.Id}");
        invalidV1Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "invalid.jwt.token");
        using var invalidV1Resp = await _client.SendAsync(invalidV1Req);

        // Retry after refreshing token -> 200 OK with full contact details
        using var refreshedV1Req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/rooms/{room.Id}");
        refreshedV1Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshedJwt);
        using var refreshedV1Resp = await _client.SendAsync(refreshedV1Req);
        var refreshedDto = await refreshedV1Resp.Content.ReadFromJsonAsync<RoomDetailsDto>();

        Assert.Multiple(() =>
        {
            Assert.That(expiredLegacyResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(expiredV1Resp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(invalidV1Resp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(refreshedV1Resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(refreshedDto!.LandlordPhone, Is.EqualTo("0912345678"));
            Assert.That(refreshedDto.ContactInformation!.ContactPhone, Is.EqualTo("0912345678"));
            Assert.That(refreshedDto.ContactInformation.ContactZalo, Is.EqualTo("0912345678"));
        });
    }

    [Test]
    public async Task GetRoomDetails_WhenListingIsUnpublishedOrRejectedDespiteAvailableStatus_HidesAddressPhotosAndContactEvenForSignedInUser()
    {
        var contact = ContactInformation.Create("Nguyễn Văn Chủ", "0912345678", "0912345678", LandlordType.Owner);
        var unpublishedRoom = new Room
        {
            Id = "room-nonpublic-draft",
            Title = "Phòng chưa xuất bản",
            Price = 2400000m,
            Area = 24,
            Address = "Số 99 Đường Z115, Phường Tân Thịnh, Tỉnh Thái Nguyên",
            AdministrativeAddress = AdministrativeAddress.Create("19", "01840", "Số 99 Đường Z115"),
            ThumbnailUrl = "https://cdn.example.test/private-thumb.jpg",
            ImageUrls = ["https://cdn.example.test/private-1.jpg"],
            Latitude = 21.5855,
            Longitude = 105.8075,
            LandlordId = Guid.NewGuid(),
            Status = RoomDetailsStatus.Available,
            IsPublished = false,
            IsVerified = false
        };
        unpublishedRoom.UpdateContactInformation(contact);
        _factory.RoomRepository.Upsert(unpublishedRoom);

        var email = $"viewer-{Guid.NewGuid():N}@ictu.edu.vn";
        await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "StrongPassword123!", "STUDENT"));
        var loginResp = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        var session = (await loginResp.Content.ReadFromJsonAsync<AuthSessionResponse>())!;

        using var legacyReq = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{unpublishedRoom.Id}");
        legacyReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        using var legacyResp = await _client.SendAsync(legacyReq);
        var legacyDto = await legacyResp.Content.ReadFromJsonAsync<RoomDetailsDto>();

        using var v1Req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/rooms/{unpublishedRoom.Id}");
        v1Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        using var v1Resp = await _client.SendAsync(v1Req);
        var v1Dto = await v1Resp.Content.ReadFromJsonAsync<RoomDetailsDto>();

        Assert.Multiple(() =>
        {
            Assert.That(legacyResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(v1Resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            foreach (var dto in new[] { legacyDto!, v1Dto! })
            {
                Assert.That(dto.IsAvailable, Is.False);
                Assert.That(dto.UnavailableMessage, Is.EqualTo("Phòng này hiện không khả dụng."));
                Assert.That(dto.Address, Is.Empty);
                Assert.That(dto.AdministrativeAddress, Is.Null);
                Assert.That(dto.Latitude, Is.Null);
                Assert.That(dto.Longitude, Is.Null);
                Assert.That(dto.LandlordId, Is.Null);
                Assert.That(dto.StructuredHouseRules, Is.Not.Null);
                Assert.That(dto.StructuredHouseRules!.LandlordId, Is.Null);
                Assert.That(dto.StructuredHouseRules.UpdatedByUserId, Is.Null);
                Assert.That(dto.LandlordPhone, Is.Empty);
                Assert.That(dto.ContactInformation, Is.Null);
                Assert.That(dto.ThumbnailUrl, Is.Null);
                Assert.That(dto.CoverImageId, Is.Null);
                Assert.That(dto.CoverImageUrl, Is.Null);
                Assert.That(dto.ImageUrls, Is.Empty);
                Assert.That(dto.Images, Is.Empty);
            }
        });
    }

    [Test]
    public async Task GetRoomDetails_ExtendedFieldsAndV1RouteParity_ReturnsAvailabilityMoveInDateFeesAmenitiesAndContactDetails()
    {
        var landlordId = Guid.NewGuid();
        var contact = ContactInformation.Create("Trần Thị Môi Giới", "0909112233", "0909112233", LandlordType.Broker);
        var room = new Room
        {
            Id = "room-t023-full",
            CampusId = "campus-ictu",
            Title = "Căn hộ mini đầy đủ tiện nghi ICTU",
            Description = "Phòng mới xây, có thang máy, khoá vân tay",
            Price = 3200000m,
            Deposit = 3200000m,
            Area = 30,
            RoomType = "MiniApartment",
            Address = "25 Đường Z115, Phường Quyết Thắng, Tỉnh Thái Nguyên",
            AdministrativeAddress = AdministrativeAddress.Create("19", "01840", "25 Đường Z115"),
            Latitude = 21.5855,
            Longitude = 105.8075,
            LandlordId = landlordId,
            Status = RoomDetailsStatus.Available,
            IsPublished = true,
            IsVerified = false,
            AvailableRoomCount = 3,
            MaxOccupants = 2,
            AvailableFrom = new DateOnly(2027, 1, 5),
            Amenities = [AmenityCatalog.Codes.AirConditioner, AmenityCatalog.Codes.Wifi, AmenityCatalog.Codes.SecurityCamera],
            Facilities = RoomFacilities.Create(
                FacilityAccessType.Shared,
                FacilityAccessType.Private,
                FacilityAccessType.Private,
                FacilityAccessType.Shared),
            RentalFees = RentalFees.Create(
                electricityFee: UtilityFee.Create(UtilityFeeKind.Electricity, 3500m, FeeBillingType.PerKwh, "electricityFee"),
                waterFee: UtilityFee.Create(UtilityFeeKind.Water, 90000m, FeeBillingType.PerPersonPerMonth, "waterFee"),
                garbageFee: UtilityFee.Create(UtilityFeeKind.Garbage, 20000m, FeeBillingType.PerRoomPerMonth, "garbageFee"),
                internetFee: UtilityFee.Create(UtilityFeeKind.Internet, 0m, FeeBillingType.IncludedInRent, "internetFee"),
                parkingFee: UtilityFee.Create(UtilityFeeKind.Parking, null, FeeBillingType.Free, "parkingFee"),
                otherFees: [AdditionalFee.Create("Thang máy", 50000m, FeeBillingType.PerPersonPerMonth)])
        };
        room.UpdateContactInformation(contact);
        _factory.RoomRepository.Upsert(room);

        // 1. Anonymous request to both /api/rooms/{id} and /api/v1/rooms/{id}
        var legacyAnon = await _client.GetFromJsonAsync<RoomDetailsDto>($"/api/rooms/{room.Id}");
        var v1Anon = await _client.GetFromJsonAsync<RoomDetailsDto>($"/api/v1/rooms/{room.Id}");

        // 2. Signed-in student request to /api/v1/rooms/{id}
        var email = $"student-{Guid.NewGuid():N}@ictu.edu.vn";
        await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "StrongPassword123!", "STUDENT"));
        var loginResp = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        var session = (await loginResp.Content.ReadFromJsonAsync<AuthSessionResponse>())!;

        using var authReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/rooms/{room.Id}");
        authReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        using var authResp = await _client.SendAsync(authReq);
        Assert.That(authResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var v1SignedIn = await authResp.Content.ReadFromJsonAsync<RoomDetailsDto>();

        Assert.Multiple(() =>
        {
            Assert.That(legacyAnon, Is.Not.Null);
            Assert.That(v1Anon, Is.Not.Null);
            Assert.That(v1SignedIn, Is.Not.Null);

            // Parity between /api/rooms/{id} and /api/v1/rooms/{id}
            Assert.That(v1Anon!.Id, Is.EqualTo(legacyAnon!.Id));
            Assert.That(v1Anon.IsAvailable, Is.True);
            Assert.That(v1Anon.IsPublished, Is.True);
            Assert.That(v1Anon.IsVerified, Is.False);
            Assert.That(v1Anon.LandlordId, Is.EqualTo(landlordId));
            Assert.That(v1Anon.AvailableRoomCount, Is.EqualTo(3));
            Assert.That(v1Anon.AvailableRoomCount, Is.EqualTo(legacyAnon.AvailableRoomCount));
            Assert.That(v1Anon.MaxOccupants, Is.EqualTo(2));
            Assert.That(v1Anon.AvailableFrom, Is.EqualTo("2027-01-05"));
            Assert.That(v1Anon.RentalFees!.ElectricityFee!.Amount, Is.EqualTo(3500m));
            Assert.That(v1Anon.RentalFees.ElectricityFee.BillingType, Is.EqualTo("PerKwh"));
            Assert.That(v1Anon.RentalFees.InternetFee!.BillingType, Is.EqualTo("IncludedInRent"));
            Assert.That(v1Anon.RentalFees.ParkingFee!.BillingType, Is.EqualTo("Free"));
            Assert.That(v1Anon.RentalFees.ParkingFee.Amount, Is.Null);
            Assert.That(v1Anon.RentalFees.OtherFees, Has.Count.EqualTo(1));
            Assert.That(v1Anon.RentalFees.OtherFees[0].Name, Is.EqualTo("Thang máy"));
            Assert.That(v1Anon.Amenities, Is.EqualTo(new[] { "aircon", "wifi", "security_camera" }));
            Assert.That(v1Anon.Facilities!.BathroomType, Is.EqualTo("Private"));
            Assert.That(v1Anon.AdministrativeAddress!.ProvinceCode, Is.EqualTo("19"));
            Assert.That(v1Anon.AdministrativeAddress.ProvinceName, Does.Contain("Thái Nguyên"));

            // Contact masking on anonymous vs signed-in
            Assert.That(v1Anon.LandlordPhone, Is.EqualTo("*** (Yêu cầu xác thực để xem)"));
            Assert.That(v1Anon.ContactInformation!.ContactName, Is.EqualTo("Trần Thị Môi Giới"));
            Assert.That(v1Anon.ContactInformation.LandlordType, Is.EqualTo("Broker"));
            Assert.That(v1Anon.ContactInformation.ContactPhone, Is.EqualTo("*** (Yêu cầu xác thực để xem)"));
            Assert.That(v1Anon.ContactInformation.ContactZalo, Is.Null);

            Assert.That(v1SignedIn!.LandlordPhone, Is.EqualTo("0909112233"));
            Assert.That(v1SignedIn.ContactInformation!.ContactPhone, Is.EqualTo("0909112233"));
            Assert.That(v1SignedIn.ContactInformation.ContactZalo, Is.EqualTo("0909112233"));
        });
    }

    [Test]
    public async Task GetRoomDetails_WhenUserIsAuthenticatedAndVerified_ShouldReturnActualLandlordPhone()
    {
        // Arrange - Seed room
        var room = new Room
        {
            Id = "room-avail-03",
            Title = "Phòng cao cấp cho sinh viên",
            Price = 3000000m,
            Area = 30,
            Address = "Số 88 Tân Thịnh, Thái Nguyên",
            LandlordPhone = "0988776655",
            Status = RoomDetailsStatus.Available,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(room);

        // Create verified user and issue real JWT token
        var now = DateTimeOffset.UtcNow;
        var verifiedUser = User.RegisterLocalUser(
            EmailAddress.Create("verified.student@ictu.edu.vn"),
            "hashed-password",
            UserRole.Student,
            now);
        verifiedUser.MarkAsVerified(now);

        var userDoc = CosmosUnitOfWork.MapUserToDocument(verifiedUser);
        await _factory.CosmosDb.Users.CreateItemAsync(userDoc, userDoc.Id);

        var tokenService = _factory.Services.GetRequiredService<ITokenService>();
        var generatedToken = tokenService.GenerateAccessToken(verifiedUser, now);

        // Act - Call with real JWT bearing IsVerified = true
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{room.Id}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", generatedToken.Token);
        var response = await _client.SendAsync(request);

        // Assert - Actual phone number is revealed
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var dto = await response.Content.ReadFromJsonAsync<RoomDetailsDto>();
        Assert.That(dto, Is.Not.Null);
        Assert.That(dto!.LandlordPhone, Is.EqualTo("0988776655"));
    }

    [Test]
    public async Task GetRoomDetails_WhenRoomIsUnavailable_ShouldReturnSimilarRoomsAndMaskSensitiveInfo()
    {
        // Arrange - Seed an unavailable room
        var unavailableRoom = new Room
        {
            Id = "room-rented-01",
            Title = "Phòng đã cho thuê",
            Price = 2000000m,
            Area = 22,
            Address = "Số 10 Ga Thái Nguyên",
            LandlordPhone = "0933221100",
            Status = RoomDetailsStatus.Rented,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(unavailableRoom);

        // Seed similar available rooms
        var similarRoom1 = new Room
        {
            Id = "room-similar-01",
            Title = "Phòng tương tự 1",
            Price = 2100000m,
            Area = 20,
            Address = "Số 12 Ga Thái Nguyên",
            Status = RoomDetailsStatus.Available,
            IsVerified = true
        };
        var similarRoom2 = new Room
        {
            Id = "room-similar-02",
            Title = "Phòng tương tự 2",
            Price = 1900000m,
            Area = 23,
            Address = "Số 14 Ga Thái Nguyên",
            Status = RoomDetailsStatus.Available,
            IsVerified = true
        };
        var similarRoomOutOfArea = new Room
        {
            Id = "room-similar-out-of-area",
            Title = "Phòng giá hợp lệ nhưng diện tích ngoài khoảng (quá lớn)",
            Price = 2000000m,
            Area = 40,
            Address = "Số 16 Ga Thái Nguyên",
            Status = RoomDetailsStatus.Available,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(similarRoom1);
        _factory.RoomRepository.Upsert(similarRoom2);
        _factory.RoomRepository.Upsert(similarRoomOutOfArea);

        // Act
        var response = await _client.GetAsync($"/api/rooms/{unavailableRoom.Id}");

        // Assert - AC3: IsAvailable = false, UnavailableMessage, sensitive info masked, SimilarRooms returned
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var dto = await response.Content.ReadFromJsonAsync<RoomDetailsDto>();
        Assert.That(dto, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(dto!.IsAvailable, Is.False);
            Assert.That(dto.UnavailableMessage, Is.EqualTo("Phòng này hiện không khả dụng."));
            Assert.That(dto.Address, Is.Empty);
            Assert.That(dto.LandlordPhone, Is.Empty);
            Assert.That(dto.SimilarRooms, Is.Not.Empty);
            Assert.That(dto.SimilarRooms.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(dto.SimilarRooms.Any(r => r.Id == "room-similar-01"), Is.True);
            Assert.That(dto.SimilarRooms.Any(r => r.Id == "room-similar-02"), Is.True);
            Assert.That(dto.SimilarRooms.Any(r => r.Id == "room-similar-out-of-area"), Is.False, "Phòng có diện tích nằm ngoài khoảng cho phép không được xuất hiện trong SimilarRooms");
        });
    }

    [Test]
    public async Task GetRoomDetails_WhenRoomDoesNotExist_ShouldReturn404NotFound()
    {
        var response = await _client.GetAsync("/api/rooms/non-existing-room-id");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }
}
