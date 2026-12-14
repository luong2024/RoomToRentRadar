using System.Globalization;
using System.Net;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Client.Adapters.Session;
using RoomToRentRadar.Ports.Contracts.Requests.Profile;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;

namespace RoomToRentRadarUnitTests.ClientAdapters;

/// <summary>US15 — BR-I18N-01, BR-I18N-02, UC-25.</summary>
[TestFixture]
public class LanguageServiceTests
{
    private InMemoryPreferencesStore _preferences = null!;
    private ISessionStore _sessionStore = null!;
    private IAuthGateway _authGateway = null!;
    private IProfileGateway _profileGateway = null!;
    private ICultureApplier _cultureApplier = null!;
    private CultureInfo _deviceCulture = null!;
    private int _changedCount;

    [SetUp]
    public void SetUp()
    {
        _preferences = new InMemoryPreferencesStore();
        _sessionStore = Substitute.For<ISessionStore>();
        _authGateway = Substitute.For<IAuthGateway>();
        _profileGateway = Substitute.For<IProfileGateway>();
        _cultureApplier = Substitute.For<ICultureApplier>();
        _deviceCulture = CultureInfo.GetCultureInfo("en-US");
        _changedCount = 0;
    }

    private LanguageService CreateService()
    {
        var service = new LanguageService(
            _preferences,
            _sessionStore,
            _authGateway,
            _profileGateway,
            _cultureApplier,
            () => _deviceCulture);
        service.LanguageChanged += (_, _) => _changedCount++;
        return service;
    }

    private void SignIn() =>
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);

    private void ProfileHasLanguage(string? preferredLanguage) =>
        _authGateway.GetCurrentUserProfileAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(
            new UserProfileDto(
                "u1", "student@ictu.edu.vn", "Student", "Student", "Local", null, null, true,
                DateTime.UtcNow, SelectedCampusId: "ICTU", PreferredLanguage: preferredLanguage ?? string.Empty));

    private string? StoredLanguage => _preferences.GetString(LanguageService.LanguageKey);
    private bool IsExplicit => _preferences.GetString(LanguageService.ExplicitKey) == "1";
    private bool IsPending => _preferences.GetString(LanguageService.PendingUploadKey) == "1";

    // L01: BR-I18N-01 first launch on vi-VN device
    [Test]
    public void ApplyStartupLanguage_NoStoredValueAndVietnameseDevice_AppliesViWithoutPersisting()
    {
        _deviceCulture = CultureInfo.GetCultureInfo("vi-VN");
        var service = CreateService();

        service.ApplyStartupLanguage();

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("vi"));
            Assert.That(StoredLanguage, Is.Null);
            Assert.That(service.HasExplicitChoice, Is.False);
        });
        _cultureApplier.Received(1).Apply("vi");
    }

    // L02: BR-I18N-01 first launch on en-GB device
    [Test]
    public void ApplyStartupLanguage_NoStoredValueAndEnglishGbDevice_AppliesEn()
    {
        _deviceCulture = CultureInfo.GetCultureInfo("en-GB");
        var service = CreateService();

        service.ApplyStartupLanguage();

        Assert.That(service.CurrentLanguage, Is.EqualTo("en"));
        _cultureApplier.Received(1).Apply("en");
    }

    // L03: BR-I18N-01 first launch on fr-FR device falls back to en and still calls Apply("en")
    [Test]
    public void ApplyStartupLanguage_NoStoredValueAndFrenchDevice_AppliesEnExplicitly()
    {
        _deviceCulture = CultureInfo.GetCultureInfo("fr-FR");
        var service = CreateService();

        service.ApplyStartupLanguage();

        Assert.That(service.CurrentLanguage, Is.EqualTo("en"));
        _cultureApplier.Received(1).Apply("en");
    }

    // L04: US15 AC4 persisted language survives restart even when device is en-US
    [Test]
    public void ApplyStartupLanguage_StoredVietnameseOnEnglishDevice_AppliesStoredVi()
    {
        _deviceCulture = CultureInfo.GetCultureInfo("en-US");
        _preferences.SetString(LanguageService.LanguageKey, "vi");
        var service = CreateService();

        service.ApplyStartupLanguage();

        Assert.That(service.CurrentLanguage, Is.EqualTo("vi"));
        _cultureApplier.Received(1).Apply("vi");
    }

    // L05: corrupted AppLanguage value falls back to device language without throwing
    [Test]
    public void ApplyStartupLanguage_CorruptedStoredValue_IgnoresGarbageAndUsesDeviceCulture()
    {
        _deviceCulture = CultureInfo.GetCultureInfo("vi-VN");
        _preferences.SetString(LanguageService.LanguageKey, "xx");
        var service = CreateService();

        Assert.DoesNotThrow(() => service.ApplyStartupLanguage());
        Assert.That(service.CurrentLanguage, Is.EqualTo("vi"));
        _cultureApplier.Received(1).Apply("vi");
    }

    // L06: ChangeLanguage stores all three keys, applies culture, raises LanguageChanged once
    [Test]
    public void ChangeLanguage_DifferentLanguage_PersistsKeysAppliesAndRaisesOnce()
    {
        var service = CreateService();

        service.ChangeLanguage("vi");

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("vi"));
            Assert.That(StoredLanguage, Is.EqualTo("vi"));
            Assert.That(IsExplicit, Is.True);
            Assert.That(IsPending, Is.True);
            Assert.That(service.HasExplicitChoice, Is.True);
            Assert.That(_changedCount, Is.EqualTo(1));
        });
        _cultureApplier.Received(1).Apply("vi");
    }

    // L07: ChangeLanguage to same language marks explicit choice without raising LanguageChanged
    [Test]
    public void ChangeLanguage_SameLanguage_MarksExplicitWithoutRaisingEvent()
    {
        var service = CreateService();

        service.ChangeLanguage("en");

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("en"));
            Assert.That(service.HasExplicitChoice, Is.True);
            Assert.That(IsExplicit, Is.True);
            Assert.That(IsPending, Is.True);
            Assert.That(_changedCount, Is.Zero);
        });
        _cultureApplier.Received(1).Apply("en");
    }

    // L08a: unsupported codes throw ArgumentException and leave state untouched
    [TestCase("fr")]
    [TestCase("")]
    [TestCase(null)]
    [TestCase("xx-YY")]
    public void ChangeLanguage_UnsupportedCode_ThrowsAndLeavesStateUnchanged(string? invalidCode)
    {
        var service = CreateService();

        Assert.Throws<ArgumentException>(() => service.ChangeLanguage(invalidCode!));

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("en"));
            Assert.That(StoredLanguage, Is.Null);
            Assert.That(IsExplicit, Is.False);
            Assert.That(IsPending, Is.False);
            Assert.That(_changedCount, Is.Zero);
        });
        _cultureApplier.DidNotReceive().Apply(Arg.Any<string>());
    }

    // L08b: regional and uppercase variants normalize to en/vi
    [TestCase("vi-VN", "vi")]
    [TestCase("VI", "vi")]
    [TestCase("en-US", "en")]
    public void ChangeLanguage_VariantCode_NormalizesAndApplies(string input, string expected)
    {
        var service = CreateService();

        service.ChangeLanguage(input);

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo(expected));
            Assert.That(StoredLanguage, Is.EqualTo(expected));
        });
        _cultureApplier.Received(1).Apply(expected);
    }

    // L09: signed-out sync does not call gateways and preserves pending flag
    [Test]
    public async Task SynchronizeAsync_SignedOut_CallsNoGatewaysAndKeepsPending()
    {
        var service = CreateService();
        service.ChangeLanguage("vi");

        await service.SynchronizeAsync();

        await _authGateway.DidNotReceive().GetCurrentUserProfileAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await _profileGateway.DidNotReceive().UpdateMyProfileAsync(Arg.Any<UpdateMyProfileRequest>(), Arg.Any<CancellationToken>());
        Assert.That(IsPending, Is.True);
    }

    // L10: BR-I18N-02 explicit choice uploads to profile and clears pending flag
    [Test]
    public async Task SynchronizeAsync_SignedInExplicitDifferentProfile_UploadsLanguageOnlyAndClearsPending()
    {
        SignIn();
        ProfileHasLanguage("en");
        var service = CreateService();
        service.ChangeLanguage("vi");

        await service.SynchronizeAsync();

        await _profileGateway.Received(1).UpdateMyProfileAsync(
            new UpdateMyProfileRequest(null, null, null, "vi"),
            Arg.Any<CancellationToken>());
        Assert.That(IsPending, Is.False);
    }

    // L11: explicit choice matching profile and not pending skips upload
    [Test]
    public async Task SynchronizeAsync_SignedInExplicitMatchingProfileNotPending_DoesNotUpload()
    {
        SignIn();
        ProfileHasLanguage("vi");
        _preferences.SetString(LanguageService.LanguageKey, "vi");
        _preferences.SetString(LanguageService.ExplicitKey, "1");
        var service = CreateService();

        await service.SynchronizeAsync();

        await _profileGateway.DidNotReceive().UpdateMyProfileAsync(
            Arg.Any<UpdateMyProfileRequest>(), Arg.Any<CancellationToken>());
    }

    // L12: BR-I18N-02 explicit device choice still uploads even when pending flag is absent
    [Test]
    public async Task SynchronizeAsync_SignedInExplicitDifferentProfileWithoutPending_UploadsDeviceChoice()
    {
        SignIn();
        ProfileHasLanguage("vi");
        _preferences.SetString(LanguageService.LanguageKey, "en");
        _preferences.SetString(LanguageService.ExplicitKey, "1");
        var service = CreateService();

        await service.SynchronizeAsync();

        await _profileGateway.Received(1).UpdateMyProfileAsync(
            new UpdateMyProfileRequest(null, null, null, "en"),
            Arg.Any<CancellationToken>());
    }

    // L13: BR-I18N-02 no explicit choice adopts profile language without setting Explicit or uploading
    [Test]
    public async Task SynchronizeAsync_NoExplicitChoiceAndDifferentProfile_AdoptsProfileWithoutSettingExplicit()
    {
        SignIn();
        ProfileHasLanguage("vi");
        var service = CreateService();

        await service.SynchronizeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("vi"));
            Assert.That(StoredLanguage, Is.EqualTo("vi"));
            Assert.That(service.HasExplicitChoice, Is.False);
            Assert.That(IsExplicit, Is.False);
            Assert.That(_changedCount, Is.EqualTo(1));
        });
        _cultureApplier.Received(1).Apply("vi");
        await _profileGateway.DidNotReceive().UpdateMyProfileAsync(
            Arg.Any<UpdateMyProfileRequest>(), Arg.Any<CancellationToken>());
    }

    // L14: no explicit choice and profile matches device -> no change, no event
    [Test]
    public async Task SynchronizeAsync_NoExplicitChoiceAndMatchingProfile_DoesNothing()
    {
        SignIn();
        ProfileHasLanguage("en");
        var service = CreateService();

        await service.SynchronizeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("en"));
            Assert.That(_changedCount, Is.Zero);
        });
        _cultureApplier.DidNotReceive().Apply(Arg.Any<string>());
    }

    // L15: no explicit choice and empty/invalid profile language -> no change
    [TestCase("")]
    [TestCase("fr")]
    [TestCase(null)]
    public async Task SynchronizeAsync_NoExplicitChoiceAndInvalidProfileLanguage_DoesNothing(string? remoteLanguage)
    {
        SignIn();
        ProfileHasLanguage(remoteLanguage);
        var service = CreateService();

        await service.SynchronizeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("en"));
            Assert.That(_changedCount, Is.Zero);
        });
        _cultureApplier.DidNotReceive().Apply(Arg.Any<string>());
    }

    // L16: UC-25 E1 upload failure does not throw, keeps pending, retries next sync
    [Test]
    public async Task SynchronizeAsync_UploadThrows500_KeepsPendingAndRetriesNextSync()
    {
        SignIn();
        ProfileHasLanguage("en");
        var shouldFail = true;
        _profileGateway.UpdateMyProfileAsync(Arg.Any<UpdateMyProfileRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => shouldFail
                ? Task.FromException<UserProfileDto>(new ApiException("server error", HttpStatusCode.InternalServerError, "INTERNAL_ERROR"))
                : Task.FromResult<UserProfileDto>(null!));

        var service = CreateService();
        service.ChangeLanguage("vi");

        await service.SynchronizeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("vi"));
            Assert.That(IsPending, Is.True);
        });

        shouldFail = false;
        await service.SynchronizeAsync();

        Assert.That(IsPending, Is.False);
        await _profileGateway.Received(2).UpdateMyProfileAsync(
            new UpdateMyProfileRequest(null, null, null, "vi"),
            Arg.Any<CancellationToken>());
    }

    // L17: profile read network failure does not throw and preserves pending flag
    [Test]
    public async Task SynchronizeAsync_ProfileReadThrows_SwallowsAndKeepsPending()
    {
        SignIn();
        _authGateway.GetCurrentUserProfileAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("offline", 0, ApiErrorCodes.NetworkError));

        var service = CreateService();
        service.ChangeLanguage("vi");

        await service.SynchronizeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("vi"));
            Assert.That(IsPending, Is.True);
        });
    }

    // L18: last choice wins when user switches mid-upload
    [Test]
    public async Task SynchronizeAsync_LanguageChangedDuringUpload_KeepsPendingAndNextSyncUploadsNewChoice()
    {
        SignIn();
        ProfileHasLanguage("en");
        var uploadGate = new TaskCompletionSource<UserProfileDto>();
        var callIndex = 0;
        _profileGateway.UpdateMyProfileAsync(Arg.Any<UpdateMyProfileRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                callIndex++;
                return callIndex == 1 ? uploadGate.Task : Task.FromResult<UserProfileDto>(null!);
            });

        var service = CreateService();
        service.ChangeLanguage("vi");

        var firstSync = service.SynchronizeAsync();
        await _profileGateway.Received(1).UpdateMyProfileAsync(
            new UpdateMyProfileRequest(null, null, null, "vi"),
            Arg.Any<CancellationToken>());

        // User changes back to en while vi upload is still in flight.
        service.ChangeLanguage("en");
        uploadGate.SetResult(null!);
        await firstSync;

        Assert.That(IsPending, Is.True, "Pending flag must stay set because device language changed during upload.");

        // Server now has vi from the first upload; next sync must upload en.
        ProfileHasLanguage("vi");
        await service.SynchronizeAsync();

        await _profileGateway.Received(1).UpdateMyProfileAsync(
            new UpdateMyProfileRequest(null, null, null, "en"),
            Arg.Any<CancellationToken>());
        Assert.That(IsPending, Is.False);
    }

    // L19: concurrent SynchronizeAsync calls serialize via SemaphoreSlim and upload only once
    [Test]
    public async Task SynchronizeAsync_TwoConcurrentCalls_UploadsOnlyOnce()
    {
        SignIn();
        var remote = "en";
        var profileGate = new TaskCompletionSource<UserProfileDto>();
        var readCount = 0;
        _authGateway.GetCurrentUserProfileAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                if (Interlocked.Increment(ref readCount) == 1)
                {
                    return profileGate.Task;
                }

                return Task.FromResult(new UserProfileDto(
                    "u1", "student@ictu.edu.vn", "Student", "Student", "Local", null, null, true,
                    DateTime.UtcNow, SelectedCampusId: "ICTU", PreferredLanguage: remote));
            });

        _profileGateway.UpdateMyProfileAsync(Arg.Any<UpdateMyProfileRequest>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                remote = ci.Arg<UpdateMyProfileRequest>().PreferredLanguage ?? remote;
                return Task.FromResult<UserProfileDto>(null!);
            });

        var service = CreateService();
        service.ChangeLanguage("vi");

        var t1 = service.SynchronizeAsync();
        var t2 = service.SynchronizeAsync();

        profileGate.SetResult(new UserProfileDto(
            "u1", "student@ictu.edu.vn", "Student", "Student", "Local", null, null, true,
            DateTime.UtcNow, SelectedCampusId: "ICTU", PreferredLanguage: "en"));

        await Task.WhenAll(t1, t2);

        await _profileGateway.Received(1).UpdateMyProfileAsync(
            new UpdateMyProfileRequest(null, null, null, "vi"),
            Arg.Any<CancellationToken>());
    }

    // L20: Account A adopts vi (not explicit), then Account B with en signs in -> B adopts en without uploading vi
    [Test]
    public async Task SynchronizeAsync_AccountAAdoptsViThenAccountBSignsIn_AccountBAdoptsEnWithoutUpload()
    {
        SignIn();
        ProfileHasLanguage("vi");
        var service = CreateService();

        await service.SynchronizeAsync();
        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("vi"));
            Assert.That(service.HasExplicitChoice, Is.False);
        });

        ProfileHasLanguage("en");
        await service.SynchronizeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("en"));
            Assert.That(service.HasExplicitChoice, Is.False);
        });
        await _profileGateway.DidNotReceive().UpdateMyProfileAsync(
            Arg.Any<UpdateMyProfileRequest>(), Arg.Any<CancellationToken>());
    }

    // L21: BR-I18N-02 explicit device vi uploads to Account B with profile en
    [Test]
    public async Task SynchronizeAsync_ExplicitDeviceViAndAccountBWithEn_UploadsViToAccountB()
    {
        SignIn();
        ProfileHasLanguage("en");
        var service = CreateService();
        service.ChangeLanguage("vi");

        await service.SynchronizeAsync();

        await _profileGateway.Received(1).UpdateMyProfileAsync(
            new UpdateMyProfileRequest(null, null, null, "vi"),
            Arg.Any<CancellationToken>());
        Assert.That(service.CurrentLanguage, Is.EqualTo("vi"));
    }

    // L22: cancelled token throws OperationCanceledException and preserves pending flag
    [Test]
    public async Task SynchronizeAsync_CancelledToken_ThrowsOperationCanceledAndKeepsPending()
    {
        SignIn();
        var service = CreateService();
        service.ChangeLanguage("vi");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThatAsync(
            async () => await service.SynchronizeAsync(cts.Token),
            Throws.InstanceOf<OperationCanceledException>());
        Assert.That(IsPending, Is.True);
    }

    // L23: HasValidTokenAsync throws -> does not throw and keeps state unchanged
    [Test]
    public async Task SynchronizeAsync_SessionStoreThrows_SwallowsAndLeavesStateUnchanged()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("keystore unavailable"));
        var service = CreateService();
        service.ChangeLanguage("vi");

        await service.SynchronizeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.CurrentLanguage, Is.EqualTo("vi"));
            Assert.That(IsPending, Is.True);
        });
        await _authGateway.DidNotReceive().GetCurrentUserProfileAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }
}
