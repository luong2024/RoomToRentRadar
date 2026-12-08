using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Infrastructure.Adapters.Mocks;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Api;

[TestFixture]
public class GoogleAuthEndpointIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Test]
    public async Task PostGoogle_NewUserTwoStepFlow_Step1ReturnsRequiresRegistration_Step2CreatesStudentAndSignsIn()
    {
        using var host = CreateDevHost();
        const string mockToken = "mock-google:newstudent@gmail.com:Nguyen Van A::sub-new-stu-1";

        // Step 1: check without Role -> 200 requiresRegistration = true
        var step1Response = await host.Client.PostAsJsonAsync("/api/auth/google", new GoogleLoginRequest(mockToken));
        Assert.That(step1Response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var step1Body = await step1Response.Content.ReadFromJsonAsync<GoogleLoginResultDto>(JsonOptions);
        Assert.Multiple(() =>
        {
            Assert.That(step1Body, Is.Not.Null);
            Assert.That(step1Body!.RequiresRegistration, Is.True);
            Assert.That(step1Body.Tokens, Is.Null);
            Assert.That(step1Body.PendingRegistration!.Email, Is.EqualTo("newstudent@gmail.com"));
            Assert.That(step1Body.PendingRegistration.FullName, Is.EqualTo("Nguyen Van A"));
        });

        // Step 2 without Terms acceptance -> 400 VALIDATION_FAILED (BR-AUTH-08, T13.7)
        var missingTermsResponse = await host.Client.PostAsJsonAsync(
            "/api/auth/google",
            new GoogleLoginRequest(mockToken, Role: "Student", FullName: "Nguyen Van A"));
        Assert.That(missingTermsResponse.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        using (var errDoc = JsonDocument.Parse(await missingTermsResponse.Content.ReadAsStringAsync()))
        {
            Assert.That(errDoc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo("VALIDATION_FAILED"));
        }

        // Step 2: complete registration as Student with Terms acceptance -> 201 Created + tokens
        var step2Response = await host.Client.PostAsJsonAsync(
            "/api/auth/google",
            new GoogleLoginRequest(mockToken, Role: "Student", FullName: "Nguyen Van A", AcceptedTerms: true, TermsVersion: "1.0"));
        Assert.That(step2Response.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var step2Body = await step2Response.Content.ReadFromJsonAsync<GoogleLoginResultDto>(JsonOptions);
        Assert.Multiple(() =>
        {
            Assert.That(step2Body!.RequiresRegistration, Is.False);
            Assert.That(step2Body.Tokens, Is.Not.Null);
            Assert.That(step2Body.Tokens!.User.Role, Is.EqualTo("Student"));
            Assert.That(step2Body.Tokens.User.AuthProvider, Is.EqualTo("Google"));
            Assert.That(step2Body.Tokens.User.IsVerified, Is.True);
            Assert.That(step2Body.Tokens.User.TermsAcceptedAtUtc, Is.Not.Null);
            Assert.That(step2Body.Tokens.User.TermsVersion, Is.EqualTo("1.0"));
        });

        // Subsequent sign-in -> 200 OK direct login (1-click)
        var repeatResponse = await host.Client.PostAsJsonAsync("/api/auth/google", new GoogleLoginRequest(mockToken));
        Assert.That(repeatResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Existing user retrying with Role populated still receives 200 OK (not 201 Created) and omits internal flags
        var repeatWithRoleResponse = await host.Client.PostAsJsonAsync(
            "/api/auth/google",
            new GoogleLoginRequest(mockToken, Role: "Student"));
        Assert.That(repeatWithRoleResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var repeatRawJson = await repeatWithRoleResponse.Content.ReadAsStringAsync();
        Assert.That(repeatRawJson, Does.Not.Contain("isNewlyRegistered").IgnoreCase);

        var repeatBody = await repeatResponse.Content.ReadFromJsonAsync<GoogleLoginResultDto>(JsonOptions);
        Assert.Multiple(() =>
        {
            Assert.That(repeatBody!.RequiresRegistration, Is.False);
            Assert.That(repeatBody.Tokens, Is.Not.Null);
        });
    }

    [Test]
    public async Task PostGoogle_Step2Landlord_RequiresPhoneAndStartsUnverified()
    {
        using var host = CreateDevHost();
        const string mockToken = "mock-google:newlandlord@gmail.com:Co Hoa::sub-new-ll-1";

        // Missing phone -> 400 VALIDATION_FAILED
        var badResponse = await host.Client.PostAsJsonAsync(
            "/api/auth/google",
            new GoogleLoginRequest(mockToken, Role: "Landlord", AcceptedTerms: true, TermsVersion: "1.0"));
        Assert.That(badResponse.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // Valid Vietnamese phone + Terms acceptance -> 201 Created, IsVerified = false
        var okResponse = await host.Client.PostAsJsonAsync(
            "/api/auth/google",
            new GoogleLoginRequest(mockToken, Role: "Landlord", PhoneNumber: "0912345678", AcceptedTerms: true, TermsVersion: "1.0"));
        Assert.That(okResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var body = await okResponse.Content.ReadFromJsonAsync<GoogleLoginResultDto>(JsonOptions);
        Assert.Multiple(() =>
        {
            Assert.That(body!.Tokens!.User.Role, Is.EqualTo("Landlord"));
            Assert.That(body.Tokens.User.PhoneNumber, Is.EqualTo("0912345678"));
            Assert.That(body.Tokens.User.IsVerified, Is.False);
        });
    }

    [Test]
    public async Task PostGoogle_AdminRoleOrSeededAdminEmail_Returns403ForbiddenRole()
    {
        using var host = CreateDevHost();

        // Attempt Step 2 with Role = Admin -> 403 FORBIDDEN_ROLE
        var adminRoleResponse = await host.Client.PostAsJsonAsync(
            "/api/auth/google",
            new GoogleLoginRequest("mock-google:attacker@gmail.com:Attacker::sub-atk", Role: "Admin"));
        Assert.That(adminRoleResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        using var adminRoleDoc = JsonDocument.Parse(await adminRoleResponse.Content.ReadAsStringAsync());
        Assert.That(adminRoleDoc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo("FORBIDDEN_ROLE"));

        // Existing seeded Admin email -> 403 FORBIDDEN_ROLE
        var seededAdminResponse = await host.Client.PostAsJsonAsync(
            "/api/auth/google",
            new GoogleLoginRequest("mock-google:admin@roomtorentradar.local:Admin::sub-seed-admin"));
        Assert.That(seededAdminResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public void Startup_ProductionWithMockGoogleVerifierEnabled_ThrowsInvalidOperationException()
    {
        // GUARDRAILS 1.5.4: Mock Google verifier is strictly prohibited outside Development.
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
            {
                webHost.UseEnvironment("Production");
                webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
                webHost.UseSetting("Jwt:SigningKey", "super-secret-production-signing-key-32-chars!!");
                webHost.UseSetting("Routing:OpenRouteServiceApiKey", "test-key");
                webHost.UseSetting("Push:FirebaseCredentialsPath", "test-firebase.json");
                webHost.UseSetting("GoogleAuth:UseMockVerifier", "true");
            });
            _ = factory.CreateClient();
        });
    }

    private static TestApiFactory CreateDevHost() => new(new TestApiHostOptions
    {
        Environment = "Development",
        ConfigureWebHost = webHost => webHost.ConfigureTestServices(services =>
        {
            // Isolate tests from any developer's local appsettings.Development.local.json overrides.
            services.Replace(ServiceDescriptor.Singleton<IGoogleIdTokenVerifierPort, MockGoogleIdTokenVerifierAdapter>());
        })
    });
}
