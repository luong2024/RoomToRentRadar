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
using RoomToRentRadarUnitTests.Fixtures.Images;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// IMG-20 / T03.3: <c>POST /api/landlord/photos</c> through the real HTTP pipeline (SkiaSharp processor,
/// local-disk store) must create three distinct physical files, and every URL returned by
/// <c>PhotoUploadDto</c> — thumb, medium and the derived original — must download a decodable file with
/// the right MIME type, the immutable cache header and no EXIF/GPS leakage.
/// </summary>
[TestFixture]
public class PhotoUploadIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";
    private const string Password = "StrongPass123";
    private const string PublicBaseUrl = "http://localhost:5000";

    private string _mediaRoot = null!;
    private TestEmailSenderCapture _emailCapture = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _mediaRoot = Path.Combine(Path.GetTempPath(), "rtrr-photo-upload-" + Guid.NewGuid().ToString("N"));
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
            webHost.UseSetting("Media:PublicBaseUrl", PublicBaseUrl);
            webHost.UseSetting("Media:PhotoCleanupEnabled", "false");
            webHost.UseSetting("Media:Reconciliation:Enabled", "false");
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
    public async Task UploadPhoto_ValidJpeg_ServesThumbMediumAndOriginal()
    {
        var token = await RegisterVerifiedLandlordAsync("rendition-jpeg@example.com");

        var upload = await UploadPhotoResponseAsync(token, RealImageFixtures.Jpeg(1600, 900), "photo.jpg");
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());

        using var body = JsonDocument.Parse(await upload.Content.ReadAsStringAsync());
        var root = body.RootElement;
        var id = root.GetProperty("id").GetString();
        var thumbUrl = root.GetProperty("thumbUrl").GetString()!;
        var mediumUrl = root.GetProperty("mediumUrl").GetString()!;
        var originalUrl = mediumUrl.Replace("/medium.jpg", "/original.jpg", StringComparison.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(id, Is.Not.Null.And.Not.Empty);
            Assert.That(root.GetProperty("width").GetInt32(), Is.EqualTo(1600));
            Assert.That(root.GetProperty("height").GetInt32(), Is.EqualTo(900));
            Assert.That(thumbUrl, Does.EndWith("/thumb.jpg"));
            Assert.That(mediumUrl, Does.EndWith("/medium.jpg"));
            Assert.That(originalUrl, Does.EndWith("/original.jpg"));
            Assert.That(thumbUrl, Is.Not.EqualTo(mediumUrl), "thumb và medium phải là hai file khác nhau.");
            Assert.That(mediumUrl, Is.Not.EqualTo(originalUrl), "medium và original phải là hai file khác nhau.");
        });

        var thumbBytes = await AssertServedAsync(thumbUrl, "image/jpeg");
        var mediumBytes = await AssertServedAsync(mediumUrl, "image/jpeg");
        var originalBytes = await AssertServedAsync(originalUrl, "image/jpeg");

        var (thumbWidth, thumbHeight) = RealImageFixtures.Dimensions(thumbBytes);
        var (mediumWidth, mediumHeight) = RealImageFixtures.Dimensions(mediumBytes);
        var (originalWidth, originalHeight) = RealImageFixtures.Dimensions(originalBytes);
        Assert.Multiple(() =>
        {
            Assert.That(thumbWidth, Is.EqualTo(400), "IMG-20: thumb dài tối đa 400 px.");
            Assert.That(thumbHeight, Is.EqualTo(225));
            Assert.That(mediumWidth, Is.EqualTo(1280), "IMG-20: medium dài tối đa 1280 px.");
            Assert.That(mediumHeight, Is.EqualTo(720));
            Assert.That(originalWidth, Is.EqualTo(1600));
            Assert.That(originalHeight, Is.EqualTo(900));
            Assert.That(ContainsAscii(originalBytes, "Exif"), Is.False, "Original đã strip EXIF.");
            Assert.That(ContainsAscii(originalBytes, "GPS"), Is.False, "Original không còn GPS.");
        });
    }

    [Test]
    public async Task UploadPhoto_TransparentPng_ServesPngOriginalAndJpegRenditions()
    {
        var token = await RegisterVerifiedLandlordAsync("rendition-png@example.com");

        var upload = await UploadPhotoResponseAsync(
            token, RealImageFixtures.Png(800, 600, withTransparentArea: true), "photo.png");
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());

        using var body = JsonDocument.Parse(await upload.Content.ReadAsStringAsync());
        var root = body.RootElement;
        var thumbUrl = root.GetProperty("thumbUrl").GetString()!;
        var mediumUrl = root.GetProperty("mediumUrl").GetString()!;
        var originalUrl = thumbUrl.Replace("/thumb.jpg", "/original.png", StringComparison.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("width").GetInt32(), Is.EqualTo(800));
            Assert.That(root.GetProperty("height").GetInt32(), Is.EqualTo(600));
            Assert.That(thumbUrl, Does.EndWith("/thumb.jpg"));
            Assert.That(mediumUrl, Does.EndWith("/medium.jpg"));
            Assert.That(originalUrl, Does.EndWith("/original.png"),
                "Original giữ định dạng PNG; chỉ medium/thumb mới là JPEG.");
        });

        var originalBytes = await AssertServedAsync(originalUrl, "image/png");
        var thumbBytes = await AssertServedAsync(thumbUrl, "image/jpeg");
        var mediumBytes = await AssertServedAsync(mediumUrl, "image/jpeg");

        var (originalWidth, originalHeight) = RealImageFixtures.Dimensions(originalBytes);
        var (thumbWidth, thumbHeight) = RealImageFixtures.Dimensions(thumbBytes);
        var (mediumWidth, mediumHeight) = RealImageFixtures.Dimensions(mediumBytes);
        Assert.Multiple(() =>
        {
            Assert.That(originalWidth, Is.EqualTo(800));
            Assert.That(originalHeight, Is.EqualTo(600));
            Assert.That(thumbWidth, Is.EqualTo(400));
            Assert.That(thumbHeight, Is.EqualTo(300));
            Assert.That(mediumWidth, Is.EqualTo(800), "Ảnh nhỏ hơn 1280 px không bị phóng to.");
            Assert.That(mediumHeight, Is.EqualTo(600));
            Assert.That(originalBytes.Take(8), Is.EqualTo(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
                "Bytes PNG magic của original.");
        });
    }

    // ----------------------------------------------------------------- helpers

    private async Task<string> RegisterVerifiedLandlordAsync(string email)
    {
        var (_, userId) = await RegisterAsync(email, "Landlord");

        // Real verification path: flip Users.IsVerified like the Admin approval, then log in again so
        // the JWT carries is_verified=true (VerifiedLandlordPolicy).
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

    /// <summary>Downloads one public /media URL and asserts 200 + MIME + immutable cache; returns the bytes.</summary>
    private async Task<byte[]> AssertServedAsync(string mediaUrl, string expectedMediaType)
    {
        Assert.That(mediaUrl, Does.StartWith(PublicBaseUrl + "/media/"), mediaUrl);

        var response = await _client.GetAsync(mediaUrl[PublicBaseUrl.Length..]);
        var served = await response.Content.ReadAsByteArrayAsync();
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), mediaUrl);
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo(expectedMediaType), mediaUrl);
            Assert.That(response.Headers.CacheControl?.ToString(), Does.Contain("public"), mediaUrl);
            Assert.That(response.Headers.CacheControl?.ToString(), Does.Contain("max-age=31536000"), mediaUrl);
            Assert.That(response.Headers.CacheControl?.ToString(), Does.Contain("immutable"), mediaUrl);
            Assert.That(served, Is.Not.Empty, mediaUrl);
        });

        return served;
    }

    private static bool ContainsAscii(byte[] data, string text) =>
        data.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;
}
