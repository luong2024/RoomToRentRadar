using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadarUnitTests.Fixtures.Images;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>
/// T08.7 / US08 — End-to-end tests of <c>HttpMyListingGateway</c> through the real
/// <c>AddClientAdapters</c> pipeline (<c>NetworkErrorHandler</c> → <c>AuthTokenHandler</c>) against
/// the real ASP.NET Core API in-process (<c>TestApiFactory</c>, SQLite, SkiaSharp, local-disk media).
/// Proves all 11 landlord operations, error codes, anti-IDOR, <c>If-Match</c>, media URL rewriting
/// and real 401 token-refresh replay.
/// </summary>
[TestFixture]
public class HttpMyListingGatewayRealApiTests
{
    private const string Password = "StrongPass123";
    private const string AdminEmail = "admin@roomtorentradar.local";
    private const string AdminPassword = "Admin@12345";
    private const string PublicMediaBaseUrl = "http://localhost:5000";
    private static readonly Uri EmulatorApiBase = new("http://10.0.2.2:5000");

    private TestApiFactory _factory = null!;
    private readonly List<ServiceProvider> _providers = [];

    [SetUp]
    public void SetUp()
    {
        _factory = new TestApiFactory(new TestApiHostOptions
        {
            SeedDemoRooms = false,
            SeedExtendedDemoData = false,
            SeedDemoPhotos = false,
            UseMockPush = true,
            DisableMediaBackgroundJobs = true,
            MediaPublicBaseUrl = PublicMediaBaseUrl
        });
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var provider in _providers)
        {
            provider.Dispose();
        }

        _providers.Clear();
        _factory.Dispose();
    }

    [Test]
    [CancelAfter(30000)]
    public async Task AllElevenOperations_FullLifecycle_WorksEndToEndAgainstRealApi()
    {
        var landlord = await CreateVerifiedLandlordClientAsync("lifecycle-landlord@example.com");
        var admin = await CreateSignedInAdminClientAsync();

        // 1 & 2. uploadPhoto (Standard JPEG/PNG + Panorama 2:1) & deletePhoto (unattached)
        var photo1 = await UploadJpegAsync(landlord.Listings, "cover.jpg", 1280, 720);
        var photo2 = await UploadPngAsync(landlord.Listings, "bath.png", 800, 600);
        var photo3 = await UploadJpegAsync(landlord.Listings, "balcony.jpg", 1024, 768);
        var panorama = await UploadPanoramaAsync(landlord.Listings, "pano360.jpg", 2000);
        var extraPhoto = await UploadJpegAsync(landlord.Listings, "unused.jpg", 640, 480);

        Assert.Multiple(() =>
        {
            Assert.That(photo1.Kind, Is.EqualTo(PhotoKind.Standard));
            Assert.That(photo1.ThumbUrl, Does.StartWith("http://10.0.2.2:5000/media/rooms/"));
            Assert.That(photo1.MediumUrl, Does.StartWith("http://10.0.2.2:5000/media/rooms/"));
            Assert.That(panorama.Kind, Is.EqualTo(PhotoKind.Panorama));
            Assert.That(panorama.Width, Is.EqualTo(2000));
            Assert.That(panorama.Height, Is.EqualTo(1000));
        });

        await landlord.Listings.DeletePhotoAsync(extraPhoto.Id);

        // 3. createListing -> Available (v1), published directly for a verified landlord
        var initialPhotoIds = new[] { photo1.Id, photo2.Id, photo3.Id, panorama.Id };
        var created = await landlord.Listings.CreateListingAsync(
            BuildListingRequest("Phong tro sinh vien gan ICTU", initialPhotoIds));

        Assert.Multiple(() =>
        {
            Assert.That(created.Id, Is.Not.Null.And.Not.Empty);
            Assert.That(created.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(created.Version, Is.EqualTo(1));
            Assert.That(created.IsVerified, Is.True, "BR-LST-06.");
            Assert.That(created.IsSafetyVerified, Is.False, "BR-LST-08.");
            Assert.That(created.PublishedAtUtc, Is.Not.Null, "BR-ALR-02: publish time is set on create.");
            Assert.That(created.Photos, Has.Count.EqualTo(4));
            Assert.That(created.Photos[0].ThumbUrl, Does.StartWith("http://10.0.2.2:5000/media/rooms/"));
            Assert.That(created.Photos[0].MediumUrl, Does.StartWith("http://10.0.2.2:5000/media/rooms/"));
            Assert.That(created.Photos[0].OriginalUrl, Does.StartWith("http://10.0.2.2:5000/media/rooms/"));
        });

        // 4. listMyListings (all + status filters + CountsByStatus)
        var allListings = await landlord.Listings.ListMyListingsAsync();
        var pendingOnly = await landlord.Listings.ListMyListingsAsync(ListingStatus.PendingReview, pageNumber: 1, pageSize: 10);
        var availableOnly = await landlord.Listings.ListMyListingsAsync(ListingStatus.Available, pageNumber: 1, pageSize: 10);

        Assert.Multiple(() =>
        {
            Assert.That(allListings.TotalCount, Is.EqualTo(1));
            Assert.That(allListings.Items.Single().Id, Is.EqualTo(created.Id));
            Assert.That(allListings.Items.Single().CoverThumbUrl, Does.StartWith("http://10.0.2.2:5000/media/rooms/"));
            Assert.That(allListings.CountsByStatus[ListingStatus.Available], Is.EqualTo(1));
            Assert.That(allListings.CountsByStatus[ListingStatus.PendingReview], Is.EqualTo(0));
            Assert.That(pendingOnly.TotalCount, Is.EqualTo(0));
            Assert.That(availableOnly.TotalCount, Is.EqualTo(1));
            Assert.That(availableOnly.CountsByStatus[ListingStatus.PendingReview], Is.EqualTo(0));
        });

        // 5. getMyListing
        var fetched = await landlord.Listings.GetMyListingAsync(created.Id);
        Assert.Multiple(() =>
        {
            Assert.That(fetched.Id, Is.EqualTo(created.Id));
            Assert.That(fetched.Version, Is.EqualTo(1));
            Assert.That(fetched.Listing.Title, Is.EqualTo("Phong tro sinh vien gan ICTU"));
            Assert.That(fetched.Photos, Has.Count.EqualTo(4));
        });

        // 6. markListingRented (Available v1 -> Rented v2)
        var rented = await landlord.Listings.MarkListingRentedAsync(created.Id, created.Version);
        Assert.Multiple(() =>
        {
            Assert.That(rented.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(rented.Version, Is.EqualTo(2));
        });

        // 7. markListingAvailable (Rented v2 -> Available v3)
        var availableAgain = await landlord.Listings.MarkListingAvailableAsync(created.Id, rented.Version);
        Assert.Multiple(() =>
        {
            Assert.That(availableAgain.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(availableAgain.Version, Is.EqualTo(3));
        });

        // 8. unpublishListing (Available v3 -> Unpublished v4)
        var unpublished = await landlord.Listings.UnpublishListingAsync(created.Id, availableAgain.Version);
        Assert.Multiple(() =>
        {
            Assert.That(unpublished.Status, Is.EqualTo(ListingStatus.Unpublished));
            Assert.That(unpublished.Version, Is.EqualTo(4));
        });

        // 9. republishListing (Unpublished v4 -> Available v5)
        var republished = await landlord.Listings.RepublishListingAsync(created.Id, unpublished.Version);
        Assert.Multiple(() =>
        {
            Assert.That(republished.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(republished.Version, Is.EqualTo(5));
        });

        // Admin suspends (Available v5 -> Suspended v6).
        var suspended = await admin.Admin.SuspendListingAsync(
            created.Id,
            new ReasonRequest("Suspicious listing details reported by students."),
            expectedVersion: republished.Version);
        Assert.Multiple(() =>
        {
            Assert.That(suspended.Status, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(suspended.Version, Is.EqualTo(6));
        });

        // 10. resubmitListing on a Suspended row is retired (UC-41) and always fails with 409.
        await AssertApiErrorAsync(
            () => landlord.Listings.ResubmitListingAsync(created.Id, suspended.Version),
            HttpStatusCode.Conflict,
            ProblemCodes.InvalidStateTransition);

        var stillSuspended = await landlord.Listings.GetMyListingAsync(created.Id);
        Assert.Multiple(() =>
        {
            Assert.That(stillSuspended.Status, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(stillSuspended.Version, Is.EqualTo(6));
        });

        // 11. updateListing (legacy Suspended edit applies immediately, keeps status, bumps to v7)
        var reorderedPhotos = new[] { photo2.Id, photo1.Id, photo3.Id, panorama.Id };
        var updated = await landlord.Listings.UpdateListingAsync(
            created.Id,
            BuildListingRequest("Phong tro sinh vien gan ICTU (cap nhat)", reorderedPhotos),
            expectedVersion: stillSuspended.Version);

        Assert.Multiple(() =>
        {
            Assert.That(updated.Version, Is.EqualTo(7));
            Assert.That(updated.Status, Is.EqualTo(ListingStatus.Suspended),
                "BR-LST-05: edits never reopen the retired re-review queue or change status.");
            Assert.That(updated.Listing.Title, Is.EqualTo("Phong tro sinh vien gan ICTU (cap nhat)"));
            Assert.That(updated.Listing.PhotoIds, Is.EqualTo(reorderedPhotos));
        });
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ResubmitListingAsync_OnLegacyRejectedRow_Returns409InvalidStateTransition()
    {
        var landlord = await CreateVerifiedLandlordClientAsync("reject-resubmit@example.com");
        var photoIds = await UploadThreeStandardPhotosAsync(landlord.Listings);

        var created = await landlord.Listings.CreateListingAsync(
            BuildListingRequest("Phong tro cho duyet de kiem thu tu choi", photoIds));

        // Legacy pre-UC-41 row: simulate a direct DB status change without a version bump.
        await SetRoomStatusAsync(created.Id, ListingStatus.Rejected);

        var reloaded = await landlord.Listings.GetMyListingAsync(created.Id);
        Assert.Multiple(() =>
        {
            Assert.That(reloaded.Status, Is.EqualTo(ListingStatus.Rejected));
            Assert.That(reloaded.Version, Is.EqualTo(created.Version));
        });

        await AssertApiErrorAsync(
            () => landlord.Listings.ResubmitListingAsync(created.Id, reloaded.Version),
            HttpStatusCode.Conflict,
            ProblemCodes.InvalidStateTransition);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task AuthorizationAndOwnership_ReturnsExpectedApiExceptionCodes()
    {
        // Guest -> 401 UNAUTHORIZED
        var guest = CreateClientContext();
        await AssertApiErrorAsync(
            () => guest.Listings.ListMyListingsAsync(),
            HttpStatusCode.Unauthorized,
            ProblemCodes.Unauthorized);

        // Student -> 403 FORBIDDEN
        var student = CreateClientContext();
        await student.Auth.RegisterAsync(new RegisterUserRequest(
            "student-denied@ictu.edu.vn", Password, "Student User", "Student", "0912345678", "DTC225180", AcceptedTerms: true, TermsVersion: "1.0"));
        var studentTokens = await student.Auth.VerifyEmailAsync(
            new VerifyEmailRequest("student-denied@ictu.edu.vn", _factory.EmailCapture.GetRequiredOtp("student-denied@ictu.edu.vn")));
        await student.Session.SaveSessionAsync(studentTokens);
        await AssertApiErrorAsync(
            () => student.Listings.ListMyListingsAsync(),
            HttpStatusCode.Forbidden,
            ProblemCodes.Forbidden);

        // Unverified landlord -> 403 FORBIDDEN on uploadPhoto and createListing (BR-AUTH-03)
        var unverified = CreateClientContext();
        await unverified.Auth.RegisterAsync(new RegisterUserRequest(
            "unverified-ll@example.com", Password, "Unverified Landlord", "Landlord", "0912345679", AcceptedTerms: true, TermsVersion: "1.0"));
        var unverifiedTokens = await unverified.Auth.VerifyEmailAsync(
            new VerifyEmailRequest("unverified-ll@example.com", _factory.EmailCapture.GetRequiredOtp("unverified-ll@example.com")));
        await unverified.Session.SaveSessionAsync(unverifiedTokens);
        using (var photoStream = new MemoryStream(RealImageFixtures.Jpeg(800, 600)))
        {
            await AssertApiErrorAsync(
                () => unverified.Listings.UploadPhotoAsync(photoStream, "photo.jpg", "image/jpeg", PhotoKind.Standard),
                HttpStatusCode.Forbidden,
                ProblemCodes.Forbidden);
        }

        await AssertApiErrorAsync(
            () => unverified.Listings.CreateListingAsync(BuildListingRequest("Phong tro chua duoc duyet", ["p1", "p2", "p3"])),
            HttpStatusCode.Forbidden,
            ProblemCodes.Forbidden);

        // Ownership / Anti-IDOR (BR-LST-07, BR-MED-03): Landlord B cannot access Landlord A's room or photo
        var owner = await CreateVerifiedLandlordClientAsync("owner-a@example.com");
        var other = await CreateVerifiedLandlordClientAsync("owner-b@example.com");
        var ownerPhotoIds = await UploadThreeStandardPhotosAsync(owner.Listings);
        var unattachedOwnerPhoto = await UploadJpegAsync(owner.Listings, "private.jpg", 800, 600);
        var ownerListing = await owner.Listings.CreateListingAsync(
            BuildListingRequest("Phong tro cua chu tro A", ownerPhotoIds));

        await AssertApiErrorAsync(
            () => other.Listings.GetMyListingAsync(ownerListing.Id),
            HttpStatusCode.NotFound,
            ProblemCodes.RoomNotFound);
        await AssertApiErrorAsync(
            () => other.Listings.UpdateListingAsync(
                ownerListing.Id,
                BuildListingRequest("Co tinh sua phong nguoi khac", ownerPhotoIds),
                expectedVersion: ownerListing.Version),
            HttpStatusCode.NotFound,
            ProblemCodes.RoomNotFound);
        await AssertApiErrorAsync(
            () => other.Listings.DeletePhotoAsync(unattachedOwnerPhoto.Id),
            HttpStatusCode.NotFound,
            ProblemCodes.NotFound);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ValidationConcurrencyAndStateErrors_ReturnStableErrorCodes()
    {
        var landlord = await CreateVerifiedLandlordClientAsync("errors-ll@example.com");

        // Non-image upload -> 415 UNSUPPORTED_MEDIA_TYPE (BR-MED-02)
        using (var fakeImage = new MemoryStream("not-a-jpeg-file"u8.ToArray()))
        {
            await AssertApiErrorAsync(
                () => landlord.Listings.UploadPhotoAsync(fakeImage, "fake.jpg", "image/jpeg", PhotoKind.Standard),
                HttpStatusCode.UnsupportedMediaType,
                ProblemCodes.UnsupportedMediaType);
        }

        // Panorama with wrong ratio (4:3 instead of 2:1) -> 400 VALIDATION_FAILED (BR-MED-02)
        using (var nonPanorama = new MemoryStream(RealImageFixtures.Jpeg(800, 600)))
        {
            await AssertApiErrorAsync(
                () => landlord.Listings.UploadPhotoAsync(nonPanorama, "bad-pano.jpg", "image/jpeg", PhotoKind.Panorama),
                HttpStatusCode.BadRequest,
                ProblemCodes.ValidationFailed);
        }

        var photoIds = await UploadThreeStandardPhotosAsync(landlord.Listings);

        // Fewer than 3 standard photos -> 400 VALIDATION_FAILED (BR-LST-01, BR-MED-01)
        await AssertApiErrorAsync(
            () => landlord.Listings.CreateListingAsync(BuildListingRequest("Phong thieu anh nen bi tu choi", photoIds[..2])),
            HttpStatusCode.BadRequest,
            ProblemCodes.ValidationFailed);

        var created = await landlord.Listings.CreateListingAsync(
            BuildListingRequest("Phong tro hop le de test loi", photoIds));

        // Deleting an attached photo -> 409 INVALID_STATE_TRANSITION (BR-MED-03)
        await AssertApiErrorAsync(
            () => landlord.Listings.DeletePhotoAsync(photoIds[0]),
            HttpStatusCode.Conflict,
            ProblemCodes.InvalidStateTransition);

        // Invalid transition (Available -> Available) -> 409 INVALID_STATE_TRANSITION (BR-LST-04)
        await AssertApiErrorAsync(
            () => landlord.Listings.MarkListingAvailableAsync(created.Id, created.Version),
            HttpStatusCode.Conflict,
            ProblemCodes.InvalidStateTransition);

        // Update once to bump version to 2, then reuse stale version 1 -> 412 ETAG_MISMATCH (ADR-012)
        var updated = await landlord.Listings.UpdateListingAsync(
            created.Id,
            BuildListingRequest("Phong tro hop le ban 2", photoIds),
            expectedVersion: created.Version);
        Assert.That(updated.Version, Is.EqualTo(2));

        await AssertApiErrorAsync(
            () => landlord.Listings.UpdateListingAsync(
                created.Id,
                BuildListingRequest("Phong tro dung phien ban cu", photoIds),
                expectedVersion: 1),
            HttpStatusCode.PreconditionFailed,
            ProblemCodes.EtagMismatch);

        // Invalid paging -> 400 VALIDATION_FAILED
        await AssertApiErrorAsync(
            () => landlord.Listings.ListMyListingsAsync(pageNumber: 0, pageSize: 20),
            HttpStatusCode.BadRequest,
            ProblemCodes.ValidationFailed);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ExpiredAccessToken_RefreshesAutomaticallyAndSucceedsForUploadAndUpdate()
    {
        var landlord = await CreateVerifiedLandlordClientAsync("refresh-ll@example.com");
        var photoIds = await UploadThreeStandardPhotosAsync(landlord.Listings);
        var created = await landlord.Listings.CreateListingAsync(
            BuildListingRequest("Phong tro kiem thu tu dong refresh token", photoIds));

        // 1. Replace access token with a real expired JWT while keeping the valid persisted refresh token.
        await ExpireStoredAccessTokenAsync(landlord.Session, landlord.UserId);
        var uploadedAfterRefresh = await UploadJpegAsync(landlord.Listings, "after-refresh.jpg", 800, 600);
        Assert.That(uploadedAfterRefresh.Id, Is.Not.Null.And.Not.Empty);

        // 2. Expire the newly rotated access token again and verify PUT with If-Match also replays cleanly.
        await ExpireStoredAccessTokenAsync(landlord.Session, landlord.UserId);
        var updatedAfterRefresh = await landlord.Listings.UpdateListingAsync(
            created.Id,
            BuildListingRequest("Phong tro sau khi refresh token lan 2", [.. photoIds, uploadedAfterRefresh.Id]),
            expectedVersion: created.Version);

        Assert.Multiple(() =>
        {
            Assert.That(updatedAfterRefresh.Version, Is.EqualTo(2));
            Assert.That(updatedAfterRefresh.Photos, Has.Count.EqualTo(4));
        });
    }

    // ----------------------------------------------------------------- helpers

    private ClientContext CreateClientContext()
    {
        var session = new InMemorySessionStore();
        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(session);
        services.ConfigureHttpClientDefaults(builder =>
            builder.ConfigurePrimaryHttpMessageHandler(() => _factory.WebApp.Server.CreateHandler()));
        services.AddClientAdapters(new ApiOptions { BaseUrl = EmulatorApiBase });

        var provider = services.BuildServiceProvider();
        _providers.Add(provider);

        return new ClientContext(
            session,
            provider.GetRequiredService<IAuthGateway>(),
            provider.GetRequiredService<IMyListingGateway>(),
            provider.GetRequiredService<IAdminGateway>());
    }

    private async Task<SignedInClientContext> CreateVerifiedLandlordClientAsync(string email)
    {
        var ctx = CreateClientContext();
        await ctx.Auth.RegisterAsync(new RegisterUserRequest(
            email, Password, "Nguyen Van Chu Tro", "Landlord", "0912345678", AcceptedTerms: true, TermsVersion: "1.0"));
        var verifiedTokens = await ctx.Auth.VerifyEmailAsync(new VerifyEmailRequest(email, _factory.EmailCapture.GetRequiredOtp(email)));
        var userId = verifiedTokens.User.Id;

        using (var db = _factory.OpenDatabaseConnection())
        await using (var cmd = db.Connection.CreateCommand())
        {
            cmd.CommandText = "UPDATE Users SET IsVerified = 1 WHERE Id = @id;";
            cmd.Parameters.AddWithValue("@id", userId);
            await cmd.ExecuteNonQueryAsync();
        }

        var signedIn = await ctx.Auth.LoginAsync(new LoginRequest(email, Password));
        await ctx.Session.SaveSessionAsync(signedIn);
        return new SignedInClientContext(userId, ctx.Session, ctx.Auth, ctx.Listings, ctx.Admin);
    }

    private async Task<ClientContext> CreateSignedInAdminClientAsync()
    {
        var ctx = CreateClientContext();
        var tokens = await ctx.Auth.LoginAsync(new LoginRequest(AdminEmail, AdminPassword));
        await ctx.Session.SaveSessionAsync(tokens);
        return ctx;
    }

    private async Task ExpireStoredAccessTokenAsync(InMemorySessionStore session, string userId)
    {
        var currentRefresh = await session.GetRefreshTokenAsync();
        var currentProfile = await session.GetCachedUserProfileAsync();
        Assert.That(currentRefresh, Is.Not.Null.And.Not.Empty);
        Assert.That(currentProfile, Is.Not.Null);

        var expiredJwt = _factory.Jwt.CreateExpiredToken(userId, role: "Landlord", isVerified: true);
        await session.SaveSessionAsync(new AuthTokensDto(
            expiredJwt,
            currentRefresh!,
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddDays(7),
            currentProfile!));
    }

    private async Task SetRoomStatusAsync(string roomId, ListingStatus status)
    {
        using var db = _factory.OpenDatabaseConnection();
        await using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = "UPDATE Rooms SET Status = @status WHERE Id = @id;";
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@id", roomId);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<string[]> UploadThreeStandardPhotosAsync(IMyListingGateway gateway)
    {
        var p1 = await UploadJpegAsync(gateway, "room-1.jpg", 800, 600);
        var p2 = await UploadJpegAsync(gateway, "room-2.jpg", 800, 600);
        var p3 = await UploadJpegAsync(gateway, "room-3.jpg", 800, 600);
        return [p1.Id, p2.Id, p3.Id];
    }

    private static async Task<PhotoUploadDto> UploadJpegAsync(IMyListingGateway gateway, string fileName, int width, int height)
    {
        using var stream = new MemoryStream(RealImageFixtures.Jpeg(width, height));
        return await gateway.UploadPhotoAsync(stream, fileName, "image/jpeg", PhotoKind.Standard);
    }

    private static async Task<PhotoUploadDto> UploadPngAsync(IMyListingGateway gateway, string fileName, int width, int height)
    {
        using var stream = new MemoryStream(RealImageFixtures.Png(width, height));
        return await gateway.UploadPhotoAsync(stream, fileName, "image/png", PhotoKind.Standard);
    }

    private static async Task<PhotoUploadDto> UploadPanoramaAsync(IMyListingGateway gateway, string fileName, int width)
    {
        using var stream = new MemoryStream(RealImageFixtures.PanoramaJpeg(width));
        return await gateway.UploadPhotoAsync(stream, fileName, "image/jpeg", PhotoKind.Panorama);
    }

    private static UpsertListingRequest BuildListingRequest(string title, IReadOnlyList<string> photoIds) => new(
        Title: title,
        Description: "Phong sach se, an ninh tot, gan cong truong ICTU.",
        RoomType: RoomType.BoardingRoom,
        MonthlyRentVnd: 2_200_000,
        DepositVnd: 2_200_000,
        AreaM2: 24.0,
        MaxOccupants: 2,
        Furnishing: Furnishing.Basic,
        AvailableFrom: new DateOnly(2026, 12, 15),
        Address: new AddressDto("12 Duong Z115", "Quyet Thang", "TP. Thai Nguyen"),
        Location: new GeoPointDto(21.5851, 105.8066),
        Utilities: new UtilitiesDto(3500, 100_000, WaterPriceUnit.PerPerson, 50_000, 0, null),
        Amenities: [Amenity.Wifi, Amenity.AirConditioner],
        SafetyFeatures: [SafetyFeature.Cctv, SafetyFeature.SecureEntrance],
        PhotoIds: photoIds,
        HouseRules: null);

    private static async Task AssertApiErrorAsync(
        AsyncTestDelegate action,
        HttpStatusCode expectedStatus,
        string expectedErrorCode)
    {
        await Assert.ThatAsync(
            action,
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(expectedStatus)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(expectedErrorCode));
    }

    private sealed record ClientContext(
        InMemorySessionStore Session,
        IAuthGateway Auth,
        IMyListingGateway Listings,
        IAdminGateway Admin);

    private sealed record SignedInClientContext(
        string UserId,
        InMemorySessionStore Session,
        IAuthGateway Auth,
        IMyListingGateway Listings,
        IAdminGateway Admin);
}
