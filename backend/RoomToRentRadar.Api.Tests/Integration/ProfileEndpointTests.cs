using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Api.Tests.Infrastructure;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Profile;
using RoomToRentRadar.Shared.Serialization;
using RoomToRentRadar.SqliteDataAccess;

namespace RoomToRentRadar.Api.Tests.Integration;

[TestFixture]
public sealed class ProfileEndpointTests
{
    private ListingsApiFactory _factory = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new ListingsApiFactory();
        await _factory.InitializeDatabaseAsync();
        _client = _factory.CreateClient();
    }

    [SetUp]
    public async Task SetUp()
    {
        await _factory.ResetDataAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await TestUsersSeed.SeedAsync(dbContext);
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task GetProfile_WithToken_ReturnsAccountDetails()
    {
        var login = await LoginAndReadAsync();

        var response = await SendAsync(HttpMethod.Get, login.AccessToken);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var profile = await response.Content.ReadFromJsonAsync<UserProfileDto>(ApiJson.Options);
        Assert.Multiple(() =>
        {
            Assert.That(profile, Is.Not.Null);
            Assert.That(profile!.UserId, Is.EqualTo(TestUsersSeed.Id));
            Assert.That(profile.Email, Is.EqualTo(TestUsersSeed.Email));
            Assert.That(profile.DisplayName, Is.EqualTo(TestUsersSeed.DisplayName));
            Assert.That(profile.Role, Is.EqualTo(UserRoleWire.Student));
            Assert.That(profile.CreatedAt, Is.EqualTo(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
        });
    }

    [Test]
    public async Task GetProfile_WithoutToken_ReturnsUnauthorizedProblem()
    {
        var response = await _client.GetAsync("/api/v1/auth/me");

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Test]
    public async Task UpdateProfile_WithSurroundingWhitespace_TrimsAndPersistsName()
    {
        var login = await LoginAndReadAsync();

        var update = await SendAsync(HttpMethod.Put, login.AccessToken, new UpdateProfileRequest("  Updated Name  "));

        Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var updated = await update.Content.ReadFromJsonAsync<UserProfileDto>(ApiJson.Options);
        Assert.That(updated!.DisplayName, Is.EqualTo("Updated Name"));

        var fetched = await GetProfileAsync(login.AccessToken);
        Assert.That(fetched!.DisplayName, Is.EqualTo("Updated Name"));

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await dbContext.Users.SingleAsync(user => user.Id == TestUsersSeed.Id);
        Assert.That(stored.DisplayName, Is.EqualTo("Updated Name"));
    }

    [Test]
    public async Task UpdateProfile_WithEmptyName_ReturnsInvalidDisplayName()
    {
        var login = await LoginAndReadAsync();

        var response = await SendAsync(HttpMethod.Put, login.AccessToken, new UpdateProfileRequest("   "));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "invalid_display_name");

        var profile = await GetProfileAsync(login.AccessToken);
        Assert.That(profile!.DisplayName, Is.EqualTo(TestUsersSeed.DisplayName));
    }

    [Test]
    public async Task UpdateProfile_WithTooLongName_ReturnsInvalidDisplayName()
    {
        var login = await LoginAndReadAsync();

        var response = await SendAsync(
            HttpMethod.Put,
            login.AccessToken,
            new UpdateProfileRequest(new string('a', AccountRules.DisplayNameMaxLength + 1)));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "invalid_display_name");
    }

    [Test]
    public async Task UpdateProfile_WithoutToken_ReturnsUnauthorizedProblem()
    {
        var response = await _client.PutAsJsonAsync(
            "/api/v1/auth/me",
            new UpdateProfileRequest("Updated Name"),
            ApiJson.Options);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Test]
    public async Task GetProfile_AsLandlord_ReturnsLandlordRole()
    {
        const string email = "profile.landlord@example.test";
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await TestUsersSeed.SeedAdditionalAsync(
                dbContext,
                Guid.NewGuid(),
                email,
                UserRole.Landlord,
                "Profile Landlord");
        }

        var login = await LoginAndReadAsync(email);

        var response = await SendAsync(HttpMethod.Get, login.AccessToken);

        var profile = await response.Content.ReadFromJsonAsync<UserProfileDto>(ApiJson.Options);
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(profile!.Role, Is.EqualTo(UserRoleWire.Landlord));
            Assert.That(profile.DisplayName, Is.EqualTo("Profile Landlord"));
        });
    }

    [Test]
    public async Task GetProfile_NewAccount_HasNoDetailsOrStats()
    {
        var login = await LoginAndReadAsync();

        var profile = await GetProfileAsync(login.AccessToken);

        Assert.Multiple(() =>
        {
            Assert.That(profile!.Details, Is.Null);
            Assert.That(profile.LandlordStats, Is.Null);
        });
    }

    [Test]
    public async Task UpdateProfileDetails_AsStudent_PersistsAndReturnsDetails()
    {
        var login = await LoginAndReadAsync();

        var response = await SendDetailsAsync(login.AccessToken, StudentDetails());

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var updated = await response.Content.ReadFromJsonAsync<UserProfileDto>(ApiJson.Options);
        Assert.Multiple(() =>
        {
            Assert.That(updated!.Details, Is.Not.Null);
            Assert.That(updated.Details!.Phone, Is.EqualTo("0901234567"));
            Assert.That(updated.Details.Gender, Is.EqualTo("Nam"));
            Assert.That(updated.Details.University, Is.EqualTo("Đại học Bách khoa TP.HCM"));
            Assert.That(updated.Details.DateOfBirth, Is.EqualTo(new DateTime(2003, 5, 12)));
            Assert.That(updated.Details.HasPets, Is.True);
            Assert.That(updated.Details.BusinessName, Is.Empty);
        });

        var fetched = await GetProfileAsync(login.AccessToken);
        Assert.That(fetched!.Details!.PreferredLocation, Is.EqualTo("Quận 10"));

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await dbContext.UserProfiles.SingleAsync(x => x.UserId == TestUsersSeed.Id);
        Assert.Multiple(() =>
        {
            Assert.That(stored.Phone, Is.EqualTo("0901234567"));
            Assert.That(stored.Gender, Is.EqualTo("Nam"));
            Assert.That(stored.UpdatedAt, Is.Not.EqualTo(default(DateTime)));
        });
    }

    [Test]
    public async Task UpdateProfileDetails_AsStudentTwice_OverwritesPreviousValues()
    {
        var login = await LoginAndReadAsync();
        await SendDetailsAsync(login.AccessToken, StudentDetails());

        var second = await SendDetailsAsync(
            login.AccessToken,
            StudentDetails() with { Phone = "0912345678", University = "Đại học Kinh tế" });

        var updated = await second.Content.ReadFromJsonAsync<UserProfileDto>(ApiJson.Options);
        Assert.Multiple(() =>
        {
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(updated!.Details!.Phone, Is.EqualTo("0912345678"));
            Assert.That(updated.Details.University, Is.EqualTo("Đại học Kinh tế"));
        });

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.That(await dbContext.UserProfiles.CountAsync(x => x.UserId == TestUsersSeed.Id), Is.EqualTo(1));
    }

    [Test]
    public async Task UpdateProfileDetails_AsLandlord_StoresBusinessFieldsOnly()
    {
        const string email = "details.landlord@example.test";
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await TestUsersSeed.SeedAdditionalAsync(
                dbContext,
                Guid.NewGuid(),
                email,
                UserRole.Landlord,
                "Details Landlord");
        }

        var login = await LoginAndReadAsync(email);

        var response = await SendDetailsAsync(
            login.AccessToken,
            StudentDetails() with
            {
                BusinessName = "Nhà trọ Bình An",
                ContactAddress = "12 Nguyễn Trãi, Quận 5"
            });

        var updated = await response.Content.ReadFromJsonAsync<UserProfileDto>(ApiJson.Options);
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(updated!.Details!.BusinessName, Is.EqualTo("Nhà trọ Bình An"));
            Assert.That(updated.Details.ContactAddress, Is.EqualTo("12 Nguyễn Trãi, Quận 5"));
            Assert.That(updated.Details.University, Is.Empty);
            Assert.That(updated.Details.DateOfBirth, Is.Null);
            Assert.That(updated.Details.HasPets, Is.False);
        });
    }

    [Test]
    public async Task UpdateProfileDetails_WithInvalidPhone_ReturnsInvalidProfileField()
    {
        var login = await LoginAndReadAsync();

        var response = await SendDetailsAsync(
            login.AccessToken,
            StudentDetails() with { Phone = "12345" });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "invalid_profile_field");

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(document.RootElement.GetProperty("field").GetString(), Is.EqualTo("phone"));
    }

    [Test]
    public async Task UpdateProfileDetails_WithFutureBirthDate_ReturnsInvalidProfileField()
    {
        var login = await LoginAndReadAsync();

        var response = await SendDetailsAsync(
            login.AccessToken,
            StudentDetails() with { DateOfBirth = DateTime.Today.AddDays(1) });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "invalid_profile_field");

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(document.RootElement.GetProperty("field").GetString(), Is.EqualTo("date_of_birth"));
    }

    [Test]
    public async Task UpdateProfileDetails_AsModerator_ReturnsForbiddenProblem()
    {
        const string email = "details.moderator@example.test";
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await TestUsersSeed.SeedAdditionalAsync(
                dbContext,
                Guid.NewGuid(),
                email,
                UserRole.Moderator,
                "Details Moderator");
        }

        var login = await LoginAndReadAsync(email);

        var response = await SendDetailsAsync(login.AccessToken, StudentDetails());

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    [Test]
    public async Task UpdateProfileDetails_WithoutToken_ReturnsUnauthorizedProblem()
    {
        var response = await _client.PutAsJsonAsync(
            "/api/v1/auth/me/details",
            StudentDetails(),
            ApiJson.Options);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Test]
    public async Task GetProfile_AsLandlord_IncludesListingCounts()
    {
        const string email = "stats.landlord@example.test";
        var ownerId = Guid.NewGuid();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await TestUsersSeed.SeedAdditionalAsync(
                dbContext,
                ownerId,
                email,
                UserRole.Landlord,
                "Stats Landlord");

            var now = DateTime.UtcNow;
            foreach (var status in new[]
            {
                ListingStatus.Published,
                ListingStatus.Published,
                ListingStatus.PendingReview,
                ListingStatus.Draft
            })
            {
                dbContext.Listings.Add(new Listing
                {
                    Id = Guid.NewGuid(),
                    Title = $"Stats listing {status}",
                    Description = "Stats listing",
                    Price = 5_000_000,
                    Deposit = 5_000_000,
                    AreaM2 = 30,
                    Bedrooms = 1,
                    RoomType = RoomType.SingleRoom,
                    Address = "Stats address",
                    Lat = 10.7,
                    Lng = 106.7,
                    Status = status,
                    CreatedAt = now,
                    UpdatedAt = now,
                    OwnerId = ownerId,
                    LandlordName = "Stats Landlord",
                    LandlordPhone = "0900 000 111"
                });
            }

            await dbContext.SaveChangesAsync();
        }

        var login = await LoginAndReadAsync(email);

        var profile = await GetProfileAsync(login.AccessToken);

        Assert.Multiple(() =>
        {
            Assert.That(profile!.LandlordStats, Is.Not.Null);
            Assert.That(profile.LandlordStats!.TotalListings, Is.EqualTo(4));
            Assert.That(profile.LandlordStats.PublishedListings, Is.EqualTo(2));
            Assert.That(profile.LandlordStats.PendingReviewListings, Is.EqualTo(1));
        });
    }

    private static UpdateUserProfileDetailsRequest StudentDetails()
        => new(
            "0901234567",
            new DateTime(2003, 5, 12),
            "Nam",
            "Đại học Bách khoa TP.HCM",
            "Khoa học máy tính",
            "Năm 3",
            "3 – 5 triệu/tháng",
            "Quận 10",
            "Phòng trọ",
            new DateTime(2026, 12, 20),
            "6 tháng",
            "1 người",
            "Không yêu cầu",
            true,
            false,
            "Mình là sinh viên năm 3.",
            null,
            null);

    private Task<HttpResponseMessage> SendDetailsAsync(string token, UpdateUserProfileDetailsRequest body)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/v1/auth/me/details");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(body, options: ApiJson.Options);
        return _client.SendAsync(request);
    }

    private Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string token,
        object? body = null)
    {
        var request = new HttpRequestMessage(method, "/api/v1/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: ApiJson.Options);
        }

        return _client.SendAsync(request);
    }

    private async Task<UserProfileDto?> GetProfileAsync(string token)
    {
        var response = await SendAsync(HttpMethod.Get, token);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return await response.Content.ReadFromJsonAsync<UserProfileDto>(ApiJson.Options);
    }

    private async Task<LoginResponse> LoginAndReadAsync(string email = TestUsersSeed.Email)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(email, TestUsersSeed.Password),
            ApiJson.Options);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options);
        Assert.That(login, Is.Not.Null);
        return login!;
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code)
    {
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(status));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        });

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(document.RootElement.GetProperty("code").GetString(), Is.EqualTo(code));
    }
}
