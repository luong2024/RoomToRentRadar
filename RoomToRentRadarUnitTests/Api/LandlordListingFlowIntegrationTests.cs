using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadarUnitTests.Application;
using RoomToRentRadarUnitTests.Fixtures.Images;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// QA / US08 end-to-end through the real HTTP pipeline and real adapters (Application use cases,
/// SQLite repositories, local-disk media store): upload photos → create listing → list → detail →
/// If-Match update. Proves the DI wiring that unit tests with substitutes cannot.
/// </summary>
[TestFixture]
public class LandlordListingFlowIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";
    private const string Password = "StrongPass123";

    private string _mediaRoot = null!;
    private TestEmailSenderCapture _emailCapture = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _mediaRoot = Path.Combine(Path.GetTempPath(), "rtrr-listing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_mediaRoot);
        _emailCapture = new TestEmailSenderCapture();

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
            webHost.UseSetting("Sqlite:SeedDemoRooms", "false");
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", "RoomToRentRadar.Api");
            webHost.UseSetting("Jwt:Audience", "RoomToRentRadar.Client");
            webHost.UseSetting("Media:RootPath", _mediaRoot);
            webHost.UseSetting("Media:PublicBaseUrl", "http://localhost:5000");
            webHost.UseSetting("Media:PhotoCleanupEnabled", "false");
            webHost.ConfigureServices(services => TestEmailSenderCapture.Register(services, _emailCapture));
        });
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();

        if (Directory.Exists(_mediaRoot))
        {
            Directory.Delete(_mediaRoot, recursive: true);
        }
    }

    [Test]
    public async Task ListingFlow_UploadCreateListDetailUpdate_WorksEndToEnd()
    {
        var token = await RegisterVerifiedLandlordAsync("flow-landlord@example.com");
        var photoIds = new List<string>();
        for (var index = 0; index < 3; index++)
        {
            photoIds.Add(await UploadPhotoAsync(token, RealImageFixtures.Jpeg(1280, 720)));
        }

        var createResponse = await SendAsync(HttpMethod.Post, "/api/landlord/rooms", token, ListingPayload(photoIds));
        Assert.That(createResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var eTag = createResponse.Headers.ETag?.Tag;
        using var created = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
        var createdRoot = created.RootElement;
        var roomId = createdRoot.GetProperty("id").GetString();

        Assert.Multiple(() =>
        {
            Assert.That(eTag, Is.EqualTo("\"1\""), "ADR-012: ETag = \"<version>\".");
            Assert.That(createdRoot.GetProperty("status").GetString(), Is.EqualTo("Available"),
                "US08 AC2: verified landlords publish directly.");
            Assert.That(createdRoot.GetProperty("version").GetInt32(), Is.EqualTo(1));
            Assert.That(createdRoot.GetProperty("isVerified").GetBoolean(), Is.True, "BR-LST-06.");
            Assert.That(createdRoot.GetProperty("isSafetyVerified").GetBoolean(), Is.False, "BR-LST-08.");
            Assert.That(createdRoot.GetProperty("publishedAtUtc").ValueKind, Is.Not.EqualTo(JsonValueKind.Null),
                "BR-LST-06 / BR-ALR-02: publish time is set on create.");
            Assert.That(createdRoot.GetProperty("photos").GetArrayLength(), Is.EqualTo(3));
            Assert.That(createdRoot.GetProperty("houseRules").GetProperty("versionNumber").GetInt32(), Is.EqualTo(1));
            Assert.That(createdRoot.GetProperty("listing").GetProperty("amenities").GetArrayLength(), Is.EqualTo(2));
        });
        AssertListingGallery(createdRoot, photoIds);
        Assert.That(createResponse.Headers.Location?.ToString(), Is.EqualTo($"/api/landlord/rooms/{roomId}"),
            "ADR-012: 201 Created carries the resource Location.");

        // C13: a directly published Available listing is visible in the public feed immediately.
        await AssertPubliclyVisibleAsync(roomId!);

        var listResponse = await SendAsync(HttpMethod.Get, "/api/landlord/rooms", token);
        Assert.That(listResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var list = JsonDocument.Parse(await listResponse.Content.ReadAsStringAsync());
        var listRoot = list.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(listRoot.GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            Assert.That(listRoot.GetProperty("countsByStatus").GetProperty("Available").GetInt32(), Is.EqualTo(1));
            Assert.That(listRoot.GetProperty("countsByStatus").GetProperty("PendingReview").GetInt32(), Is.Zero);
            Assert.That(listRoot.GetProperty("items")[0].GetProperty("coverThumbUrl").GetString(),
                Does.StartWith("http://localhost:5000/media/rooms/"));
        });

        var detailResponse = await SendAsync(HttpMethod.Get, $"/api/landlord/rooms/{roomId}", token);
        Assert.That(detailResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var reversed = photoIds.AsEnumerable().Reverse().ToList();
        var updateResponse = await SendAsync(
            HttpMethod.Put, $"/api/landlord/rooms/{roomId}", token, ListingPayload(reversed), ifMatch: eTag);
        Assert.That(updateResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var updated = JsonDocument.Parse(await updateResponse.Content.ReadAsStringAsync());
        var updatedRoot = updated.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(updateResponse.Headers.ETag?.Tag, Is.EqualTo("\"2\""));
            Assert.That(updatedRoot.GetProperty("version").GetInt32(), Is.EqualTo(2));
            Assert.That(updatedRoot.GetProperty("status").GetString(), Is.EqualTo("Available"),
                "BR-LST-05: edits apply immediately and keep the listing live.");
            Assert.That(updatedRoot.GetProperty("needsReReview").GetBoolean(), Is.False,
                "Đổi thứ tự ảnh không phải thay đổi material (BR-LST-05).");
            Assert.That(
                updatedRoot.GetProperty("listing").GetProperty("photoIds").EnumerateArray().Select(item => item.GetString()),
                Is.EqualTo(reversed));
        });
        AssertListingGallery(updatedRoot, reversed);

        var missingIfMatch = await SendAsync(HttpMethod.Put, $"/api/landlord/rooms/{roomId}", token, ListingPayload(reversed));
        await AssertProblemAsync(missingIfMatch, HttpStatusCode.PreconditionRequired, "IF_MATCH_REQUIRED");

        var staleIfMatch = await SendAsync(
            HttpMethod.Put, $"/api/landlord/rooms/{roomId}", token, ListingPayload(reversed), ifMatch: "\"1\"");
        await AssertProblemAsync(staleIfMatch, HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH");
    }

    [Test]
    public async Task ListingFlow_CatalogAddress_RoundTripsCanonicalNamesAndRejectsUnsupportedProvince()
    {
        // BR-ADDR-03: supplied catalog ids are validated and display names are replaced by the server.
        var token = await RegisterVerifiedLandlordAsync("catalog-address@example.com");
        var photoIds = await UploadThreePhotosAsync(token);

        var createResponse = await SendAsync(
            HttpMethod.Post,
            "/api/landlord/rooms",
            token,
            ListingPayload(
                photoIds,
                provinceId: "19",
                wardId: "05455",
                hamletId: "05455-STR-Z115",
                streetName: "Z115"));
        Assert.That(createResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created),
            await createResponse.Content.ReadAsStringAsync());

        var createEtag = createResponse.Headers.ETag?.Tag;
        using var created = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
        var createdRoot = created.RootElement;
        var roomId = createdRoot.GetProperty("id").GetString();

        AssertQuyetThangCatalogAddress(createdRoot);

        var detailResponse = await SendAsync(HttpMethod.Get, $"/api/landlord/rooms/{roomId}", token);
        Assert.That(detailResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var detail = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync());
        AssertQuyetThangCatalogAddress(detail.RootElement);

        // Moving to another ward clears the optional hamlet/street and bumps the optimistic version.
        var updateResponse = await SendAsync(
            HttpMethod.Put,
            $"/api/landlord/rooms/{roomId}",
            token,
            ListingPayload(photoIds, provinceId: "19", wardId: "05443"),
            ifMatch: createEtag);
        Assert.That(updateResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK),
            await updateResponse.Content.ReadAsStringAsync());
        using var updated = JsonDocument.Parse(await updateResponse.Content.ReadAsStringAsync());
        var updatedRoot = updated.RootElement;
        var updatedAddress = updatedRoot.GetProperty("listing").GetProperty("address");
        Assert.Multiple(() =>
        {
            Assert.That(updateResponse.Headers.ETag?.Tag, Is.EqualTo("\"2\""));
            Assert.That(updatedRoot.GetProperty("version").GetInt32(), Is.EqualTo(2));
            Assert.That(updatedAddress.GetProperty("wardId").GetString(), Is.EqualTo("05443"));
            Assert.That(updatedAddress.GetProperty("wardName").GetString(), Is.EqualTo("Phường Phan Đình Phùng"));
            Assert.That(updatedAddress.GetProperty("hamletId").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(updatedAddress.GetProperty("hamletName").ValueKind, Is.EqualTo(JsonValueKind.Null));
        });

        // BR-ADDR-02: a province that exists but does not support listings is rejected.
        var unsupportedPhotoIds = await UploadThreePhotosAsync(token);
        var unsupported = await SendAsync(
            HttpMethod.Post,
            "/api/landlord/rooms",
            token,
            ListingPayload(unsupportedPhotoIds, provinceId: "01", wardId: "00001"));
        await AssertProblemAsync(unsupported, HttpStatusCode.BadRequest, "UNSUPPORTED_LISTING_PROVINCE");

        // BR-ADDR-03: a catalog province is not enough on its own; the ward is mandatory.
        var incompletePhotoIds = await UploadThreePhotosAsync(token);
        var incomplete = await SendAsync(
            HttpMethod.Post,
            "/api/landlord/rooms",
            token,
            ListingPayload(incompletePhotoIds, provinceId: "19"));
        await AssertProblemAsync(incomplete, HttpStatusCode.BadRequest, "INVALID_ADDRESS_SELECTION");
    }

    [Test]
    public async Task CreateListing_CatalogWardOutsideCity_StoresProvinceNameAsDistrict()
    {
        // H1: the AddressDto default district and a fake client district must not leak into catalog mode.
        var token = await RegisterVerifiedLandlordAsync("catalog-district@example.com");
        var photoIds = await UploadThreePhotosAsync(token);

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/landlord/rooms",
            token,
            ListingPayload(photoIds, provinceId: "19", wardId: "01843", district: "Quận 1, TP.HCM"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created),
            await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var address = body.RootElement.GetProperty("listing").GetProperty("address");
        Assert.Multiple(() =>
        {
            Assert.That(address.GetProperty("wardName").GetString(), Is.EqualTo("Phường Bắc Kạn"));
            Assert.That(address.GetProperty("district").GetString(), Is.EqualTo("Tỉnh Thái Nguyên"),
                "BR-ADDR-03: catalog mode stores the province name, never the client district.");
        });
    }

    [Test]
    public async Task UpdateListing_LegacyPayloadWithUnchangedAddress_PreservesCatalogIds()
    {
        // H2: the current MAUI app (no T08.9) edits without catalog ids; the backfilled ids must stay.
        var token = await RegisterVerifiedLandlordAsync("legacy-edit@example.com");
        var photoIds = await UploadThreePhotosAsync(token);

        var createResponse = await SendAsync(
            HttpMethod.Post,
            "/api/landlord/rooms",
            token,
            ListingPayload(photoIds, provinceId: "19", wardId: "05455"));
        Assert.That(createResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created),
            await createResponse.Content.ReadAsStringAsync());
        var createEtag = createResponse.Headers.ETag?.Tag;
        using var created = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
        var roomId = created.RootElement.GetProperty("id").GetString();

        // Old app: no catalog ids, Ward/District echoed from the detail it loaded.
        var updateResponse = await SendAsync(
            HttpMethod.Put,
            $"/api/landlord/rooms/{roomId}",
            token,
            ListingPayload(photoIds, ward: "Phường Quyết Thắng", district: "Tỉnh Thái Nguyên"),
            ifMatch: createEtag);
        Assert.That(updateResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK),
            await updateResponse.Content.ReadAsStringAsync());

        using var updated = JsonDocument.Parse(await updateResponse.Content.ReadAsStringAsync());
        var address = updated.RootElement.GetProperty("listing").GetProperty("address");
        Assert.Multiple(() =>
        {
            Assert.That(updated.RootElement.GetProperty("version").GetInt32(), Is.EqualTo(2));
            Assert.That(address.GetProperty("provinceId").GetString(), Is.EqualTo("19"),
                "BR-ADDR-04: a legacy-only edit must not wipe the backfilled catalog ids.");
            Assert.That(address.GetProperty("wardId").GetString(), Is.EqualTo("05455"));
            Assert.That(address.GetProperty("wardName").GetString(), Is.EqualTo("Phường Quyết Thắng"));
        });
    }

    [Test]
    public async Task CreateListing_WhitespaceOnlyStreetName_Returns400InvalidAddress()
    {
        // M1: the resolver must pass the whitespace street through so Room rejects it (BR-ADDR-03).
        var token = await RegisterVerifiedLandlordAsync("blank-street@example.com");
        var photoIds = await UploadThreePhotosAsync(token);

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/landlord/rooms",
            token,
            ListingPayload(photoIds, provinceId: "19", wardId: "05455", streetName: "   "));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "INVALID_ADDRESS");
    }

    [Test]
    public async Task CreateListing_WithTwoPhotos_Returns400ValidationFailed()
    {
        var token = await RegisterVerifiedLandlordAsync("two-photos@example.com");
        var photoIds = new[]
        {
            await UploadPhotoAsync(token, RealImageFixtures.Jpeg()),
            await UploadPhotoAsync(token, RealImageFixtures.Jpeg())
        };

        var response = await SendAsync(HttpMethod.Post, "/api/landlord/rooms", token, ListingPayload(photoIds));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Test]
    public async Task UploadPhoto_TextFile_Returns415UnsupportedMediaType()
    {
        var token = await RegisterVerifiedLandlordAsync("text-upload@example.com");

        var response = await UploadPhotoResponseAsync(token, "not-an-image"u8.ToArray(), "fake.jpg");

        await AssertProblemAsync(response, HttpStatusCode.UnsupportedMediaType, "UNSUPPORTED_MEDIA_TYPE");
    }

    [Test]
    public async Task UploadPhoto_PngHugeDeclaredChunkLength_Returns415UnsupportedMediaType()
    {
        // BR-MED-02: a hostile PNG whose first chunk declares ~2 GiB must fail closed with 415,
        // not overflow the bounds arithmetic (integer-overflow denial of service).
        var token = await RegisterVerifiedLandlordAsync("png-huge-chunk@example.com");
        byte[] bytes =
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x7F, 0xFF, 0xFF, 0xF3,
            (byte)'I', (byte)'D', (byte)'A', (byte)'T',
        ];

        var response = await UploadPhotoResponseAsync(token, bytes, "huge-chunk.png");

        await AssertProblemAsync(response, HttpStatusCode.UnsupportedMediaType, "UNSUPPORTED_MEDIA_TYPE");
    }

    [Test]
    public async Task UploadPhoto_PngWithBadCrc_Returns415UnsupportedMediaType()
    {
        // BR-MED-02: the full PNG chunk chain must parse, CRC-32 included; a corrupted IHDR checksum
        // fails closed with 415 and stores nothing (no file written).
        var token = await RegisterVerifiedLandlordAsync("png-bad-crc@example.com");

        var response = await UploadPhotoResponseAsync(token, ImageFixtures.PngWithBadCrc(), "bad-crc.png");

        await AssertProblemAsync(response, HttpStatusCode.UnsupportedMediaType, "UNSUPPORTED_MEDIA_TYPE");
        Assert.That(
            Directory.EnumerateFileSystemEntries(_mediaRoot, "*", SearchOption.AllDirectories),
            Is.Empty,
            "A rejected upload must not write any media file.");
    }

    [Test]
    public async Task UploadPhoto_ValidPng_Returns201()
    {
        // BR-MED-02: the format comes from magic bytes, so a real PNG is accepted with its own
        // dimensions; the stored original keeps .png while both renditions are JPEG (T03.3).
        var token = await RegisterVerifiedLandlordAsync("png-upload@example.com");

        var response = await UploadPhotoResponseAsync(token, RealImageFixtures.Png(200, 100), "photo.png");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created),
            await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;
        var thumbUrl = root.GetProperty("thumbUrl").GetString()!;
        var mediumUrl = root.GetProperty("mediumUrl").GetString()!;
        var originalUrl = thumbUrl.Replace("/thumb.jpg", "/original.png", StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("width").GetInt32(), Is.EqualTo(200));
            Assert.That(root.GetProperty("height").GetInt32(), Is.EqualTo(100));
            Assert.That(thumbUrl, Does.EndWith("/thumb.jpg"));
            Assert.That(mediumUrl, Does.EndWith("/medium.jpg"));
            Assert.That(originalUrl, Does.EndWith("/original.png"));
        });

        var original = await AssertServedAsync(originalUrl, "image/png");
        Assert.That(original.Take(8), Is.EqualTo(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            "Original giữ định dạng PNG khi phục vụ.");
    }

    [Test]
    public async Task UploadPhoto_ValidPanorama_Returns201()
    {
        // BR-MED-02: a 2:1 JPEG is a valid panorama and keeps kind + dimensions in the response.
        var token = await RegisterVerifiedLandlordAsync("panorama-upload@example.com");

        var response = await UploadPhotoResponseAsync(
            token, RealImageFixtures.PanoramaJpeg(2000), "panorama.jpg", kind: "Panorama");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created),
            await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("kind").GetString(), Is.EqualTo("Panorama"));
            Assert.That(root.GetProperty("width").GetInt32(), Is.EqualTo(2000));
            Assert.That(root.GetProperty("height").GetInt32(), Is.EqualTo(1000));
        });
    }

    [Test]
    public async Task UploadPhoto_WithoutKindField_Returns400ValidationFailed()
    {
        // openapi uploadPhoto: requestBody required [file, kind]; BR-MED-02 lists a missing kind as
        // 400 VALIDATION_FAILED. Before the fix this silently stored the photo as Standard.
        var token = await RegisterVerifiedLandlordAsync("missing-kind@example.com");

        var response = await UploadPhotoResponseAsync(token, AppTestData.Jpeg(), "photo.jpg", kind: null);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Test]
    public async Task UploadPhoto_UnknownKindName_Returns400ValidationFailed()
    {
        var token = await RegisterVerifiedLandlordAsync("unknown-kind@example.com");

        var response = await UploadPhotoResponseAsync(token, AppTestData.Jpeg(), "photo.jpg", kind: "NotAPhotoKind");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Test]
    public async Task UploadPhoto_AboveTenMegabytes_Returns413FileTooLarge()
    {
        // BR-MED-02: <= 10,485,760 bytes; the 11 MB transport headroom lets one byte over the rule
        // reach the use case so the client receives 413 FILE_TOO_LARGE instead of a bare Kestrel error.
        var token = await RegisterVerifiedLandlordAsync("too-large@example.com");
        var oversize = new byte[10 * 1024 * 1024 + 1];
        AppTestData.Jpeg().CopyTo(oversize, 0);

        var response = await UploadPhotoResponseAsync(token, oversize, "huge.jpg");

        await AssertProblemAsync(response, HttpStatusCode.RequestEntityTooLarge, "FILE_TOO_LARGE");
    }

    [Test]
    public async Task UploadPhoto_AboveTransportLimit_Returns413FileTooLarge()
    {
        // Medium M2: a body above the 11 MB [RequestSizeLimit] is rejected by the host before the use
        // case runs; it must still be problem+json 413 FILE_TOO_LARGE (ADR-012 §3, openapi PayloadTooLarge).
        var token = await RegisterVerifiedLandlordAsync("above-transport-limit@example.com");
        var oversize = new byte[11 * 1024 * 1024 + 1];
        AppTestData.Jpeg().CopyTo(oversize, 0);

        var response = await UploadPhotoResponseAsync(token, oversize, "huge-11mb.jpg");

        await AssertProblemAsync(response, HttpStatusCode.RequestEntityTooLarge, "FILE_TOO_LARGE");
    }

    [Test]
    public async Task UploadPhoto_AsStudent_Returns403Forbidden()
    {
        var (studentToken, _) = await RegisterAsync("student-upload@example.com", "Student");

        var response = await UploadPhotoResponseAsync(studentToken, AppTestData.Jpeg(), "photo.jpg");

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    [Test]
    public async Task UploadPhoto_WithoutToken_Returns401()
    {
        // ADR-012 / system-architecture §7.2: the bare 401 from the JWT challenge becomes
        // problem+json UNAUTHORIZED through UseStatusCodePages.
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(AppTestData.Jpeg());
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        content.Add(file, "file", "photo.jpg");
        content.Add(new StringContent("Standard"), "kind");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/landlord/photos") { Content = content };
        var response = await _client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "UNAUTHORIZED");
    }

    [Test]
    public async Task CreateListing_AsUnverifiedLandlord_Returns403Forbidden()
    {
        // BR-AUTH-03: an unverified landlord may sign in but cannot publish (VerifiedLandlordPolicy).
        var (token, _) = await RegisterAsync("unverified-landlord@example.com", "Landlord");

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/landlord/rooms",
            token,
            ListingPayload(["photo-1", "photo-2", "photo-3"]));

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    [Test]
    public async Task ListMyListings_AsUnverifiedLandlord_Returns200()
    {
        // LandlordPolicy (list/get/edit/unpublish/mark) only needs the Landlord role, unlike publish.
        var (token, _) = await RegisterAsync("unverified-lister@example.com", "Landlord");

        var response = await SendAsync(HttpMethod.Get, "/api/landlord/rooms", token);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task GetMyListing_OfAnotherLandlord_Returns404RoomNotFound()
    {
        // GUARDRAILS 1.5.6 / BR-LST-07 (anti-IDOR): another owner's listing must look like it does not exist.
        var ownerToken = await RegisterVerifiedLandlordAsync("owner-404@example.com");
        var photoIds = new List<string>();
        for (var index = 0; index < 3; index++)
        {
            photoIds.Add(await UploadPhotoAsync(ownerToken, RealImageFixtures.Jpeg()));
        }

        var createResponse = await SendAsync(HttpMethod.Post, "/api/landlord/rooms", ownerToken, ListingPayload(photoIds));
        Assert.That(createResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var created = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
        var roomId = created.RootElement.GetProperty("id").GetString();

        var otherLandlordToken = await RegisterVerifiedLandlordAsync("intruder-404@example.com");
        var response = await SendAsync(HttpMethod.Get, $"/api/landlord/rooms/{roomId}", otherLandlordToken);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
    }

    [Test]
    public async Task DeletePhoto_WhenAttached_Returns409InvalidStateTransition()
    {
        var token = await RegisterVerifiedLandlordAsync("delete-attached@example.com");
        var photoIds = new List<string>();
        for (var index = 0; index < 3; index++)
        {
            photoIds.Add(await UploadPhotoAsync(token, RealImageFixtures.Jpeg()));
        }

        var createResponse = await SendAsync(HttpMethod.Post, "/api/landlord/rooms", token, ListingPayload(photoIds));
        Assert.That(createResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var deleteResponse = await SendAsync(HttpMethod.Delete, $"/api/landlord/photos/{photoIds[0]}", token);

        await AssertProblemAsync(deleteResponse, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
    }

    [Test]
    public async Task ListingEndpoints_AsStudent_Return403Forbidden()
    {
        var (studentToken, _) = await RegisterAsync("student-flow@example.com", "Student");

        var response = await SendAsync(HttpMethod.Get, "/api/landlord/rooms", studentToken);

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    [Test]
    public async Task UploadPhoto_TruncatedJpeg_Returns415UnsupportedMediaType()
    {
        // BR-MED-02: a file whose marker chain does not reach EOI is structurally invalid -> 415, not stored.
        var token = await RegisterVerifiedLandlordAsync("truncated-upload@example.com");

        var response = await UploadPhotoResponseAsync(token, ImageFixtures.JpegTruncated(), "truncated.jpg");

        await AssertProblemAsync(response, HttpStatusCode.UnsupportedMediaType, "UNSUPPORTED_MEDIA_TYPE");
    }

    [Test]
    public async Task UploadPhoto_PanoramaBadRatio_Returns400ValidationFailed()
    {
        // BR-MED-02: a panorama must be 2:1 (+/-2%); a structurally valid 1000x1000 JPEG is not.
        var token = await RegisterVerifiedLandlordAsync("panorama-ratio@example.com");

        var response = await UploadPhotoResponseAsync(
            token, ImageFixtures.Jpeg(1000, 1000), "panorama.jpg", kind: "Panorama");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Test]
    public async Task UploadPhoto_PixelCapExceeded_Returns400ValidationFailed()
    {
        // BR-MED-02: 16,384 px per side. A structurally valid JPEG that only declares 16,385 px in its SOF
        // is rejected by the cap check before any large buffer is allocated (the fixture itself stays small).
        var token = await RegisterVerifiedLandlordAsync("pixel-cap@example.com");

        var response = await UploadPhotoResponseAsync(token, ImageFixtures.Jpeg(16385, 100), "too-wide.jpg");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Test]
    public async Task UploadPhoto_StripsMetadata_AndServedMediaHasNoMetadata()
    {
        // BR-MED-04: private metadata is stripped fail-closed and /media serves all three cleaned
        // files (original + medium + thumb) as distinct URLs.
        var token = await RegisterVerifiedLandlordAsync("metadata-strip@example.com");
        var fixtures = new[]
        {
            ImageFixtures.JpegWithExif(),
            ImageFixtures.JpegWithXmp(),
            ImageFixtures.JpegWithIptc(),
            ImageFixtures.JpegWithComment()
        };

        foreach (var bytes in fixtures)
        {
            var upload = await UploadPhotoResponseAsync(token, bytes, "with-metadata.jpg");
            Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
            using var body = JsonDocument.Parse(await upload.Content.ReadAsStringAsync());
            var thumbUrl = body.RootElement.GetProperty("thumbUrl").GetString()!;
            var mediumUrl = body.RootElement.GetProperty("mediumUrl").GetString()!;
            var originalUrl = thumbUrl.Replace("/thumb.jpg", "/original.jpg", StringComparison.Ordinal);

            Assert.Multiple(() =>
            {
                Assert.That(thumbUrl, Does.EndWith("/thumb.jpg"));
                Assert.That(mediumUrl, Does.EndWith("/medium.jpg"));
                Assert.That(originalUrl, Does.EndWith("/original.jpg"));
                Assert.That(thumbUrl, Is.Not.EqualTo(mediumUrl), "T03.3: thumb và medium là hai file riêng.");
            });

            foreach (var servedUrl in new[] { thumbUrl, mediumUrl, originalUrl })
            {
                var served = await AssertServedAsync(servedUrl, "image/jpeg");
                Assert.Multiple(() =>
                {
                    Assert.That(ContainsAscii(served, "Exif"), Is.False, $"APP1 EXIF must be stripped from {servedUrl}.");
                    Assert.That(ContainsAscii(served, "GPS"), Is.False, $"GPS text must be stripped from {servedUrl}.");
                    Assert.That(ContainsAscii(served, "Photoshop"), Is.False, $"APP13 IPTC/Photoshop must be stripped from {servedUrl}.");
                    Assert.That(ContainsAscii(served, "xmpmeta"), Is.False, $"XMP must be stripped from {servedUrl}.");
                    Assert.That(ContainsAscii(served, "GPSLatitude"), Is.False, $"Injected EXIF text must be stripped from {servedUrl}.");
                });
            }
        }
    }

    [Test]
    public async Task DeletePhoto_OwnUnattached_Returns204AndRemovesMedia()
    {
        // BR-MED-03: deleting an unattached own photo removes the row and all three physical files.
        var token = await RegisterVerifiedLandlordAsync("delete-own@example.com");
        var (photoId, thumbUrl) = await UploadPhotoWithUrlAsync(token, RealImageFixtures.Jpeg());
        var mediaUrls = new[]
        {
            thumbUrl,
            thumbUrl.Replace("/thumb.jpg", "/medium.jpg", StringComparison.Ordinal),
            thumbUrl.Replace("/thumb.jpg", "/original.jpg", StringComparison.Ordinal)
        };

        var deleteResponse = await SendAsync(HttpMethod.Delete, $"/api/landlord/photos/{photoId}", token);
        Assert.That(deleteResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        foreach (var mediaUrl in mediaUrls)
        {
            var mediaResponse = await _client.GetAsync(ToRelativeMediaPath(mediaUrl));
            Assert.That(mediaResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), mediaUrl);
        }
    }

    [Test]
    public async Task DeletePhoto_OfAnotherLandlord_Returns404NotFound()
    {
        // GUARDRAILS 1.5.6 / BR-MED-03 (anti-IDOR): another uploader's photo looks exactly like a missing one.
        var ownerToken = await RegisterVerifiedLandlordAsync("photo-owner@example.com");
        var (photoId, _) = await UploadPhotoWithUrlAsync(ownerToken, RealImageFixtures.Jpeg());

        var intruderToken = await RegisterVerifiedLandlordAsync("photo-intruder@example.com");
        var response = await SendAsync(HttpMethod.Delete, $"/api/landlord/photos/{photoId}", intruderToken);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "NOT_FOUND");
    }

    // ----------------------------------------------------------------- helpers

    private async Task<string> RegisterVerifiedLandlordAsync(string email)
    {
        var (_, userId) = await RegisterAsync(email, "Landlord");

        // Real verification path: the Admin approval is represented by flipping Users.IsVerified, then
        // logging in again so the JWT carries is_verified=true (VerifiedLandlordPolicy).
        var dbContext = _factory.Services.GetRequiredService<SqliteDbContext>();
        var connection = dbContext.CreateOpenConnection();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE Users SET IsVerified = 1 WHERE Id = @id;";
            command.Parameters.AddWithValue("@id", userId);
            await command.ExecuteNonQueryAsync();
        }

        var login = await _client.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var body = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("accessToken").GetString()!;
    }

    private async Task<(string Token, string UserId)> RegisterAsync(string email, string role)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterUserRequest(email, Password, "Nguyen Van Kiem Thu", role, PhoneNumber: "0912345678", AcceptedTerms: true, TermsVersion: "1.0"));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created),
            await response.Content.ReadAsStringAsync());
        var verifyResp = await _client.PostAsJsonAsync(
            "/api/auth/verify-email",
            new VerifyEmailRequest(email, _emailCapture.GetRequiredOtp(email)));
        Assert.That(verifyResp.StatusCode, Is.EqualTo(HttpStatusCode.OK),
            await verifyResp.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await verifyResp.Content.ReadAsStringAsync());
        return (
            body.RootElement.GetProperty("accessToken").GetString()!,
            body.RootElement.GetProperty("user").GetProperty("id").GetString()!);
    }

    private async Task<string> GetUserIdAsync(string email)
    {
        var dbContext = _factory.Services.GetRequiredService<SqliteDbContext>();
        var connection = dbContext.CreateOpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id FROM Users WHERE NormalizedEmail = @email;";
        command.Parameters.AddWithValue("@email", email.ToUpperInvariant());
        return (string)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>
    /// C13 / BR-LST-06: a direct-published <c>Available</c> listing appears in the public feed and its
    /// public detail page immediately, without any Admin approval step.
    /// </summary>
    private async Task AssertPubliclyVisibleAsync(string roomId)
    {
        var searchResponse = await _client.GetAsync("/api/rooms?campusId=ICTU&pageSize=50");
        Assert.That(searchResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK),
            await searchResponse.Content.ReadAsStringAsync());
        using (var search = JsonDocument.Parse(await searchResponse.Content.ReadAsStringAsync()))
        {
            var ids = search.RootElement.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("id").GetString())
                .ToList();
            Assert.That(ids, Does.Contain(roomId),
                "C13: a direct-published Available listing must appear in the public search.");
        }

        var detailResponse = await _client.GetAsync($"/api/rooms/{roomId}");
        Assert.That(detailResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK),
            await detailResponse.Content.ReadAsStringAsync());
        using var detail = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync());
        Assert.That(detail.RootElement.GetProperty("status").GetString(), Is.EqualTo("Available"));
    }

    private async Task<string> UploadPhotoAsync(string token, byte[] bytes)
    {
        var response = await UploadPhotoResponseAsync(token, bytes, "photo.jpg");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created),
            await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("id").GetString()!;
    }

    private async Task<List<string>> UploadThreePhotosAsync(string token)
    {
        var photoIds = new List<string>();
        for (var index = 0; index < 3; index++)
        {
            photoIds.Add(await UploadPhotoAsync(token, RealImageFixtures.Jpeg()));
        }

        return photoIds;
    }

    private async Task<(string Id, string MediaUrl)> UploadPhotoWithUrlAsync(string token, byte[] bytes)
    {
        var response = await UploadPhotoResponseAsync(token, bytes, "photo.jpg");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created),
            await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (
            body.RootElement.GetProperty("id").GetString()!,
            body.RootElement.GetProperty("thumbUrl").GetString()!);
    }

    /// <summary>Tests hit the in-memory client, so strip the public base URL and keep the <c>/media/...</c> path.</summary>
    private static string ToRelativeMediaPath(string mediaUrl)
    {
        const string publicBaseUrl = "http://localhost:5000";
        Assert.That(mediaUrl, Does.StartWith(publicBaseUrl + "/media/"), mediaUrl);
        return mediaUrl[publicBaseUrl.Length..];
    }

    /// <summary>Downloads one /media URL and asserts the ADR-008 static-file contract (200, MIME, immutable cache).</summary>
    private async Task<byte[]> AssertServedAsync(string mediaUrl, string expectedMediaType)
    {
        var response = await _client.GetAsync(ToRelativeMediaPath(mediaUrl));
        var served = await response.Content.ReadAsByteArrayAsync();
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), mediaUrl);
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo(expectedMediaType), mediaUrl);
            Assert.That(response.Headers.CacheControl?.ToString(), Does.Contain("immutable"), mediaUrl);
            Assert.That(served, Is.Not.Empty, mediaUrl);
        });

        return served;
    }

    private static bool ContainsAscii(byte[] data, string text) =>
        data.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    /// <summary>openapi <c>MyListingDetailDto.photos[]</c>: ordered by sortOrder, 0 = cover (BR-MED-05).</summary>
    private static void AssertListingGallery(JsonElement detailRoot, IReadOnlyList<string> expectedOrderedPhotoIds)
    {
        var photos = detailRoot.GetProperty("photos").EnumerateArray().ToList();
        Assert.That(photos, Has.Count.EqualTo(expectedOrderedPhotoIds.Count));

        for (var index = 0; index < photos.Count; index++)
        {
            var photo = photos[index];
            var expectedId = expectedOrderedPhotoIds[index];
            var expectedSortOrder = index;
            Assert.Multiple(() =>
            {
                Assert.That(photo.GetProperty("id").GetString(), Is.EqualTo(expectedId));
                Assert.That(photo.GetProperty("kind").GetString(), Is.EqualTo("Standard"));
                Assert.That(photo.GetProperty("thumbUrl").GetString(), Does.StartWith("http://localhost:5000/media/rooms/"));
                Assert.That(photo.GetProperty("mediumUrl").GetString(), Does.StartWith("http://localhost:5000/media/rooms/"));
                Assert.That(photo.GetProperty("originalUrl").GetString(), Does.StartWith("http://localhost:5000/media/rooms/"));
                Assert.That(photo.GetProperty("sortOrder").GetInt32(), Is.EqualTo(expectedSortOrder));
            });
        }

        Assert.That(photos[0].GetProperty("sortOrder").GetInt32(), Is.EqualTo(0),
            "BR-MED-05: the first photo (sortOrder 0) is the cover.");
    }

    private async Task<HttpResponseMessage> UploadPhotoResponseAsync(
        string token,
        byte[] bytes,
        string fileName,
        string? kind = "Standard")
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        content.Add(file, "file", fileName);
        if (kind is not null)
        {
            content.Add(new StringContent(kind), "kind");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/landlord/photos") { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string url,
        string token,
        object? body = null,
        string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await _client.SendAsync(request);
    }

    private static object ListingPayload(
        IReadOnlyList<string> photoIds,
        string? provinceId = null,
        string? wardId = null,
        string? hamletId = null,
        string? streetName = null,
        string ward = "Tân Thịnh",
        string district = "TP. Thái Nguyên") => new
    {
        title = "Phòng trọ sinh viên gần ICTU",
        description = "Phòng sạch, gần trường.",
        roomType = "BoardingRoom",
        monthlyRentVnd = 1_800_000,
        depositVnd = 1_800_000,
        areaM2 = 20.0,
        maxOccupants = 2,
        furnishing = "Basic",
        availableFrom = "2026-12-01",
        address = new
        {
            addressLine = "Tân Thịnh",
            ward,
            district,
            provinceId,
            wardId,
            hamletId,
            streetName
        },
        location = new { latitude = 21.5851, longitude = 105.8066 },
        utilities = new
        {
            electricityPriceVndPerKwh = 3_800,
            waterPriceVnd = 70_000,
            waterPriceUnit = "PerPerson",
            internetFeeVnd = 120_000,
            parkingFeeVnd = 60_000,
            otherFeesNote = (string?)null
        },
        amenities = new[] { "Wifi", "Bed" },
        safetyFeatures = new[] { "Cctv" },
        photoIds,
        houseRules = new
        {
            quietHoursStart = "22:00",
            quietHoursEnd = "06:00",
            curfewTime = "23:30",
            guestPolicy = "DaytimeOnly",
            guestPolicyNote = "Khách báo trước.",
            cookingPolicy = "SharedKitchenOnly",
            parkingAvailable = true,
            parkingRules = "Xe máy xếp hàng.",
            petsAllowed = false,
            smokingAllowed = false,
            otherRules = "Không tổ chức tiệc."
        }
    };

    /// <summary>Asserts the canonical Quyết Thắng catalog address mapped into <c>MyListingDetailDto.listing.address</c>.</summary>
    private static void AssertQuyetThangCatalogAddress(JsonElement listingRoot)
    {
        var address = listingRoot.GetProperty("listing").GetProperty("address");
        Assert.Multiple(() =>
        {
            Assert.That(address.GetProperty("provinceId").GetString(), Is.EqualTo("19"));
            Assert.That(address.GetProperty("provinceName").GetString(), Is.EqualTo("Tỉnh Thái Nguyên"));
            Assert.That(address.GetProperty("wardId").GetString(), Is.EqualTo("05455"));
            Assert.That(address.GetProperty("wardName").GetString(), Is.EqualTo("Phường Quyết Thắng"));
            Assert.That(address.GetProperty("hamletId").GetString(), Is.EqualTo("05455-STR-Z115"));
            Assert.That(address.GetProperty("hamletName").GetString(), Is.EqualTo("Đường Z115"));
            Assert.That(address.GetProperty("streetName").GetString(), Is.EqualTo("Z115"));
            Assert.That(address.GetProperty("ward").GetString(), Is.EqualTo("Phường Quyết Thắng"),
                "BR-ADDR-03: the legacy ward is replaced by the canonical catalog name.");
            Assert.That(address.GetProperty("district").GetString(), Is.EqualTo("Tỉnh Thái Nguyên"),
                "BR-ADDR-03: catalog mode ignores the client district and stores the province name.");
        });
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        var payload = await response.Content.ReadAsStringAsync();
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(expectedStatus), payload);
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        });

        using var problem = JsonDocument.Parse(payload);
        Assert.That(problem.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(expectedCode), payload);
    }
}
