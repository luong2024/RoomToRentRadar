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
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// End-to-end HTTP pipeline tests for BR-AUTH-09 (T13.10 Rev 2 — deferred account creation):
/// register stores PendingEmailRegistration (no Users row) -> login returns 401 -> cooldown 429 ->
/// resend -> verify creates Users row (Version=1) & returns AuthTokensDto -> login succeeds.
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
    public async Task RegisterThenVerifyFlow_DoesNotCreateUserUntilOtpConfirmed()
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

        // No Users row exists before OTP verification
        using (var scope = _factory.Services.CreateScope())
        {
            var userRepo = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            Assert.That(await userRepo.ExistsByEmailAsync(email), Is.False);
        }

        // Login before verification returns 401 INVALID_CREDENTIALS (user does not exist yet)
        var loginBeforeVerify = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "StrongPass123"));
        Assert.That(loginBeforeVerify.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        using (var doc = JsonDocument.Parse(await loginBeforeVerify.Content.ReadAsStringAsync()))
        {
            Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.InvalidCredentials));
        }

        // Re-register or resend within 60s cooldown returns 429 VERIFICATION_COOLDOWN with Retry-After
        var tooEarlyResend = await _client.PostAsJsonAsync("/api/auth/resend-verification", new ResendEmailVerificationRequest(email));
        Assert.That(tooEarlyResend.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(tooEarlyResend.Headers.Contains("Retry-After"), Is.True);

        // Wrong OTP returns 400 INVALID_VERIFICATION_CODE and still creates no User (UC-20a E1)
        var initialOtp = _emailCapture.GetRequiredOtp(email);
        var guaranteedWrongCode = initialOtp == "000000" ? "111111" : "000000";
        var wrongOtp = await _client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(email, guaranteedWrongCode));
        Assert.That(wrongOtp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        using (var doc = JsonDocument.Parse(await wrongOtp.Content.ReadAsStringAsync()))
        {
            Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.InvalidVerificationCode));
        }

        // Resend after 61s issues a new OTP
        _clock.UtcNow = _clock.UtcNow.AddSeconds(61);
        var resendOk = await _client.PostAsJsonAsync("/api/auth/resend-verification", new ResendEmailVerificationRequest(email));
        Assert.That(resendOk.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Verify with latest OTP creates the User (Version=1) and returns 200 AuthTokensDto
        var otp = _emailCapture.GetRequiredOtp(email);
        var verifyResp = await _client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(email, otp));
        Assert.That(verifyResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var tokens = await verifyResp.Content.ReadFromJsonAsync<AuthTokensDto>();
        Assert.That(tokens, Is.Not.Null);
        Assert.That(tokens!.AccessToken, Is.Not.Empty);

        using (var scope = _factory.Services.CreateScope())
        {
            var userRepo = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            var created = await userRepo.GetByEmailAsync(email);
            Assert.That(created, Is.Not.Null);
            Assert.That(created!.Version, Is.EqualTo(1));
            Assert.That(created.EmailVerifiedAtUtc, Is.Not.Null);
        }

        // Subsequent login succeeds
        var loginOk = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "StrongPass123"));
        Assert.That(loginOk.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Register_SameEmailAfterCooldownBeforeVerify_OverwritesPendingWithout409()
    {
        var email = "retry.pending@ictu.edu.vn";
        var first = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(
            Email: email, Password: "StrongPass123", FullName: "First Try", Role: "Student",
            PhoneNumber: null, StudentCode: null, AcceptedTerms: true, TermsVersion: "1.0"));
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        _clock.UtcNow = _clock.UtcNow.AddSeconds(61);
        var second = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(
            Email: email, Password: "StrongPass123", FullName: "Second Try", Role: "Student",
            PhoneNumber: null, StudentCode: null, AcceptedTerms: true, TermsVersion: "1.0"));
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var verify = await _client.PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest(email, _emailCapture.GetRequiredOtp(email)));
        Assert.That(verify.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var tokens = await verify.Content.ReadFromJsonAsync<AuthTokensDto>();
        Assert.That(tokens!.User.FullName, Is.EqualTo("Second Try"));
    }

    [Test]
    public async Task Register_WhenSmtpFails_Returns503AndDoesNotConsumeCooldown()
    {
        var email = "smtp.fail@ictu.edu.vn";
        _emailCapture.FailNextSend = true;

        var first = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(
            Email: email, Password: "StrongPass123", FullName: "Nguyen Van B", Role: "Student",
            PhoneNumber: null, StudentCode: null, AcceptedTerms: true, TermsVersion: "1.0"));

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        using (var doc = JsonDocument.Parse(await first.Content.ReadAsStringAsync()))
        {
            Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.EmailDeliveryFailed));
        }

        // Immediate retry succeeds with 201 (not 409 or 429) because failed send persisted nothing.
        var retry = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(
            Email: email, Password: "StrongPass123", FullName: "Nguyen Van B", Role: "Student",
            PhoneNumber: null, StudentCode: null, AcceptedTerms: true, TermsVersion: "1.0"));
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

    [Test]
    public async Task Register_ExceedingAuthOtpIpRateLimit_Returns429RateLimited()
    {
        // NFR-05 / BR-AUTH-09: 15 requests/min/IP on auth-otp; 16th distinct email must be rejected with 429 RATE_LIMITED.
        for (var i = 1; i <= 15; i++)
        {
            var resp = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(
                Email: $"ratelimit.{i}@ictu.edu.vn",
                Password: "StrongPass123",
                FullName: $"Student {i}",
                Role: "Student",
                PhoneNumber: null,
                StudentCode: null,
                AcceptedTerms: true,
                TermsVersion: "1.0"));
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Created), $"Request #{i} should succeed.");
        }

        var throttled = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(
            Email: "ratelimit.16@ictu.edu.vn",
            Password: "StrongPass123",
            FullName: "Student 16",
            Role: "Student",
            PhoneNumber: null,
            StudentCode: null,
            AcceptedTerms: true,
            TermsVersion: "1.0"));

        Assert.That(throttled.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        using var doc = JsonDocument.Parse(await throttled.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.RateLimited));
    }
}
