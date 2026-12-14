using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Client.Adapters.Session;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Profile;
using RoomToRentRadarUnitTests.Api;

namespace RoomToRentRadarUnitTests.ClientAdapters;

/// <summary>US15 — BR-I18N-02 end-to-end language sync against the real in-memory API.</summary>
[TestFixture]
public class LanguageServiceEndToEndTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";
    private const string Email = "e2e-lang@ictu.edu.vn";
    private const string Password = "StrongPass123";

    private TestEmailSenderCapture _emailCapture = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private InMemorySessionStore _sessionStore = null!;
    private InMemoryPreferencesStore _preferences = null!;
    private ServiceProvider _provider = null!;
    private IAuthGateway _authGateway = null!;
    private IProfileGateway _profileGateway = null!;
    private ICultureApplier _cultureApplier = null!;
    private int _patchProfileCalls;

    [SetUp]
    public void SetUp()
    {
        _emailCapture = new TestEmailSenderCapture();
        _factory = CreateFactory(_emailCapture);
        _sessionStore = new InMemorySessionStore();
        _preferences = new InMemoryPreferencesStore();
        _cultureApplier = Substitute.For<ICultureApplier>();
        _patchProfileCalls = 0;

        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(_sessionStore);
        services.ConfigureHttpClientDefaults(builder =>
            builder.ConfigurePrimaryHttpMessageHandler(() =>
                new ProfilePatchCountingHandler(_factory.Server.CreateHandler(), () => Interlocked.Increment(ref _patchProfileCalls))));
        services.AddClientAdapters(new ApiOptions { BaseUrl = new Uri("http://localhost") });
        _provider = services.BuildServiceProvider();
        _authGateway = _provider.GetRequiredService<IAuthGateway>();
        _profileGateway = _provider.GetRequiredService<IProfileGateway>();
    }

    [TearDown]
    public void TearDown()
    {
        _provider.Dispose();
        _factory.Dispose();
    }

    // E2E01: sign in -> ChangeLanguage("vi") -> SynchronizeAsync -> GET /api/auth/me returns preferredLanguage = "vi"
    [Test]
    [CancelAfter(30000)]
    public async Task ChangeLanguage_ThenSynchronize_PersistsPreferredLanguageOnServer()
    {
        await RegisterAndLoginAsync();
        var service = new LanguageService(
            _preferences, _sessionStore, _authGateway, _profileGateway, _cultureApplier,
            () => CultureInfo.GetCultureInfo("en-US"));

        service.ChangeLanguage("vi");
        await service.SynchronizeAsync();

        var profile = await _authGateway.GetCurrentUserProfileAsync();
        Assert.Multiple(() =>
        {
            Assert.That(profile.PreferredLanguage, Is.EqualTo("vi"));
            Assert.That(_patchProfileCalls, Is.EqualTo(1));
            Assert.That(_preferences.GetString(LanguageService.PendingUploadKey), Is.Null);
        });
    }

    // E2E02: sign in new account (default en) on vi-VN device without explicit choice -> adopts en, no PATCH sent
    [Test]
    [CancelAfter(30000)]
    public async Task SynchronizeAsync_NoExplicitChoiceOnVietnameseDevice_AdoptsDefaultEnWithoutPatch()
    {
        await RegisterAndLoginAsync();
        var service = new LanguageService(
            _preferences, _sessionStore, _authGateway, _profileGateway, _cultureApplier,
            () => CultureInfo.GetCultureInfo("vi-VN"));
        service.ApplyStartupLanguage();
        Assert.That(service.CurrentLanguage, Is.EqualTo("vi"));

        await service.SynchronizeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("en"));
            Assert.That(service.HasExplicitChoice, Is.False);
            Assert.That(_patchProfileCalls, Is.Zero);
        });
        _cultureApplier.Received(1).Apply("en");
    }

    // E2E03: sending an unsupported language code directly through gateway returns 400 VALIDATION_FAILED
    [Test]
    [CancelAfter(30000)]
    public async Task UpdateMyProfileAsync_UnsupportedLanguageCode_Returns400ValidationFailed()
    {
        await RegisterAndLoginAsync();

        await Assert.ThatAsync(
            async () => await _profileGateway.UpdateMyProfileAsync(new UpdateMyProfileRequest(null, null, null, "fr")),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.BadRequest)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo("VALIDATION_FAILED"));
    }

    private async Task RegisterAndLoginAsync()
    {
        await _authGateway.RegisterAsync(new RegisterUserRequest(Email, Password, "E2E Lang", "Student", AcceptedTerms: true, TermsVersion: "1.0"));
        var tokens = await _authGateway.VerifyEmailAsync(new VerifyEmailRequest(Email, _emailCapture.GetRequiredOtp(Email)));
        await _sessionStore.SaveSessionAsync(tokens);
    }

    private static WebApplicationFactory<Program> CreateFactory(TestEmailSenderCapture emailCapture) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
            webHost.UseSetting("Sqlite:SeedDemoRooms", "false");
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", "RoomToRentRadar.Api");
            webHost.UseSetting("Jwt:Audience", "RoomToRentRadar.Client");
            webHost.ConfigureServices(services => TestEmailSenderCapture.Register(services, emailCapture));
        });

    private sealed class ProfilePatchCountingHandler : DelegatingHandler
    {
        private readonly Action _onPatch;

        public ProfilePatchCountingHandler(HttpMessageHandler innerHandler, Action onPatch)
            : base(innerHandler)
        {
            _onPatch = onPatch;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Patch &&
                string.Equals(request.RequestUri?.AbsolutePath, "/api/me/profile", StringComparison.OrdinalIgnoreCase))
            {
                _onPatch();
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
