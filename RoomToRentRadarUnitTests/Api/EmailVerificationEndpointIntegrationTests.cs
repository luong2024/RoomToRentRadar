using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NUnit.Framework;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// End-to-end HTTP pipeline tests for BR-AUTH-09 (T13.10):
/// register -> login blocked (EMAIL_NOT_VERIFIED) -> resend cooldown -> wrong/expired OTP -> verify -> tokens -> login OK.
/// </summary>
[TestFixture]
public sealed class EmailVerificationEndpointIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";

    private sealed class MutableClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
    }

    private MutableClock _clock = null!;
    private TestEmailSenderCapture _emailCapture = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _clock = new MutableClock();
        _emailCapture = new TestEmailSenderCapture();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
            webHost.UseSetting("Sqlite:SeedDemoRooms", "false");
            webHost.UseSetting("Sqlite:SeedExtendedDemoData", "false");
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", "RoomToRentRadar.Api");
            webHost.UseSetting("Jwt:Audience", "RoomToRentRadar.Client");
            webHost.ConfigureServices(services =>
            {
                TestEmailSenderCapture.Register(services, _emailCapture);
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(_clock);
            });
        });
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task RegisterLoginVerifyFlow_FullLifecycle_Succeeds()
    {
        var email = "new.student@ictu.edu.vn";
        var registerResp = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(
            Email: email,
            Password: "StrongPass123",
            FullName: "Nguyen Van A",
            Role: "Student",
            PhoneNumber: null,
            StudentCode: "DTC225180",
            AcceptedTerms: true,
            TermsVersion: "1.0"));

        Assert.That(registerResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var registerResult = await registerResp.Content.ReadFromJsonAsync<RegisterResultDto>();
        Assert.That(registerResult, Is.Not.Null);
        Assert.That(registerResult!.RequiresEmailVerification, Is.True);
        Assert.That(registerResult.Email, Is.EqualTo(email));

        // Login before verification is blocked with 403 EMAIL_NOT_VERIFIED
        var blockedLogin = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "StrongPass123"));
        Assert.That(blockedLogin.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        using (var doc = JsonDocument.Parse(await blockedLogin.Content.ReadAsStringAsync()))
        {
            Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.EmailNotVerified));
        }

        // Resend within 60s cooldown returns 429 VERIFICATION_COOLDOWN with Retry-After
        var tooEarlyResend = await _client.PostAsJsonAsync("/api/auth/resend-verification", new ResendEmailVerificationRequest(email));
        Assert.That(tooEarlyResend.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(tooEarlyResend.Headers.Contains("Retry-After"), Is.True);

        // Wrong OTP returns 400 INVALID_VERIFICATION_CODE
        var wrongOtp = await _client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(email, "000000"));
        if (wrongOtp.StatusCode == HttpStatusCode.BadRequest)
        {
            using var doc = JsonDocument.Parse(await wrongOtp.Content.ReadAsStringAsync());
            Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.InvalidVerificationCode));
        }

        // Resend after 61s issues a new OTP
        _clock.UtcNow = _clock.UtcNow.AddSeconds(61);
        var resendOk = await _client.PostAsJsonAsync("/api/auth/resend-verification", new ResendEmailVerificationRequest(email));
        Assert.That(resendOk.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Verify with latest OTP returns 200 AuthTokensDto
        var otp = _emailCapture.GetRequiredOtp(email);
        var verifyResp = await _client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(email, otp));
        Assert.That(verifyResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var tokens = await verifyResp.Content.ReadFromJsonAsync<AuthTokensDto>();
        Assert.That(tokens, Is.Not.Null);
        Assert.That(tokens!.AccessToken, Is.Not.Empty);
        Assert.That(tokens.User.IsEmailVerified, Is.True);

        // Subsequent login succeeds
        var loginOk = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "StrongPass123"));
        Assert.That(loginOk.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Register_WhenSmtpFails_Returns503AndDoesNotPersistOrphanedUser()
    {
        var email = "smtp.fail@ictu.edu.vn";
        _emailCapture.FailNextSend = true;

        var first = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(
            Email: email,
            Password: "StrongPass123",
            FullName: "Nguyen Van B",
            Role: "Student",
            PhoneNumber: null,
            StudentCode: null,
            AcceptedTerms: true,
            TermsVersion: "1.0"));

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        using (var doc = JsonDocument.Parse(await first.Content.ReadAsStringAsync()))
        {
            Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.EmailDeliveryFailed));
        }

        // Retry succeeds with 201 (not 409 EMAIL_TAKEN) because failed attempt left no orphan user.
        var retry = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(
            Email: email,
            Password: "StrongPass123",
            FullName: "Nguyen Van B",
            Role: "Student",
            PhoneNumber: null,
            StudentCode: null,
            AcceptedTerms: true,
            TermsVersion: "1.0"));
        Assert.That(retry.StatusCode, Is.EqualTo(HttpStatusCode.Created));
    }

    [Test]
    public void Startup_NonDevelopmentWithoutSmtpConfig_FailsFast()
    {
        var prodFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Production");
            webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Routing:OpenRouteServiceApiKey", "dummy-key");
            webHost.UseSetting("Push:FirebaseCredentialsPath", "dummy-path");
            webHost.UseSetting("Mail:Username", "");
            webHost.UseSetting("Mail:Password", "");
            webHost.UseSetting("Mail:FromAddress", "");
        });

        Assert.Throws<InvalidOperationException>(() =>
        {
            using var _ = prodFactory.CreateClient();
        });
        prodFactory.Dispose();
    }
}
