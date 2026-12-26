using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.Notifications;
using RoomToRentRadar.Services.Notifications;

namespace RoomToRentRadarUnitTests.Features.Notifications;

[TestFixture]
public sealed class PushNotificationServiceTests
{
    [TestCase(null)]
    [TestCase(-1L)]
    [TestCase(0L)]
    [TestCase(4L)]
    public async Task NotificationPreferencesClient_RegisterDeviceAsync_RequiresFetchedOwnershipVersion(long? version)
    {
        var api = new Mock<RoomToRentRadar.Infrastructure.Api.IApiClient>();
        api.Setup(x => x.GetAsync<PushDeviceOwnershipVersionModel>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(version.HasValue ? new PushDeviceOwnershipVersionModel(version.Value) : null);
        var client = new NotificationPreferencesClient(api.Object, Mock.Of<RoomToRentRadar.Infrastructure.Api.IDeleteApiClient>());

        if (version is null or < 0)
        {
            Assert.ThrowsAsync<ArgumentException>(() => client.RegisterDeviceAsync("client-token", PushPlatformModel.Android));
            api.Verify(x => x.PostAsync<RegisterPushDeviceRequestModel, PushDeviceRegistrationModel>(
                It.IsAny<string>(), It.IsAny<RegisterPushDeviceRequestModel>(), It.IsAny<CancellationToken>()), Times.Never);
        }
        else
        {
            await client.RegisterDeviceAsync("client-token", PushPlatformModel.Android);
            api.Verify(x => x.PostAsync<RegisterPushDeviceRequestModel, PushDeviceRegistrationModel>(
                "api/v1/notifications/devices",
                It.Is<RegisterPushDeviceRequestModel>(x => x.ExpectedOwnershipVersion == version && x.Token == "client-token"),
                It.IsAny<CancellationToken>()), Times.Once);
        }
    }

    [TestCase(null)]
    [TestCase(-1L)]
    public async Task RegisterIfPermissionGrantedAsync_WhenOwnershipVersionUnavailableOrInvalid_DoesNotPostOrPersistToken(long? version)
    {
        var preferences = new Mock<INotificationPreferencesClient>();
        preferences.Setup(x => x.GetDeviceOwnershipVersionAsync("unfenced-token", It.IsAny<CancellationToken>())).ReturnsAsync(version);
        var permission = new Mock<IPlatformNotificationPermissionService>();
        permission.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(NotificationPermissionStatus.Granted);
        var native = new Mock<INativePushTokenProvider>();
        native.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>())).ReturnsAsync(PushTokenResult.Real("unfenced-token"));
        var auth = new Mock<IAuthSessionState>();
        auth.SetupGet(x => x.IsAuthenticated).Returns(true);
        var storage = new Mock<ISecureStorageService>();
        using var service = new PushNotificationService(preferences.Object, permission.Object, native.Object, storage.Object, auth.Object);

        await service.RegisterIfPermissionGrantedAsync();

        preferences.Verify(x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        preferences.Verify(x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()), Times.Never);
        storage.Verify(x => x.SetAsync(PushNotificationService.DevicePushTokenStorageKey, It.IsAny<string>()), Times.Never);
    }

    [Test]
    public async Task SessionLoss_WhenNextAccountSignsIn_WaitsForOldTokenDeletionBeforeRegistering()
    {
        var owner = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            Guid.NewGuid(), "owner@ictu.edu.vn", "Student", "Local", true);
        RoomToRentRadar.Core.Models.Authentication.AuthUser? currentUser = owner;
        var store = new Dictionary<string, string?> { [PushNotificationService.DevicePushTokenStorageKey] = "old-token" };
        var storage = new Mock<ISecureStorageService>();
        storage.Setup(x => x.GetAsync(It.IsAny<string>())).ReturnsAsync((string key) => store.GetValueOrDefault(key));
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string value) => store[key] = value).Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>())).Callback((string key) => store.Remove(key));
        var auth = new Mock<IAuthSessionState>();
        auth.SetupGet(x => x.CurrentUser).Returns(() => currentUser);
        auth.SetupGet(x => x.IsAuthenticated).Returns(() => currentUser is not null);
        var deletionStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDeletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var native = new Mock<INativePushTokenProvider>();
        native.Setup(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            deletionStarted.SetResult();
            return releaseDeletion.Task;
        });
        native.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>())).ReturnsAsync(PushTokenResult.Real("new-token"));
        var permission = new Mock<IPlatformNotificationPermissionService>();
        permission.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(NotificationPermissionStatus.Granted);
        var preferences = new Mock<INotificationPreferencesClient>();
        preferences.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        using var service = new PushNotificationService(preferences.Object, permission.Object, native.Object, storage.Object, auth.Object);

        currentUser = null;
        auth.Raise(x => x.CurrentUserChanged += null, auth.Object, currentUser!);
        await deletionStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        currentUser = owner with { Id = Guid.NewGuid() };
        auth.Raise(x => x.CurrentUserChanged += null, auth.Object, currentUser);
        var registration = service.RegisterIfPermissionGrantedAsync();
        try
        {
            native.Verify(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
        finally
        {
            releaseDeletion.TrySetResult();
        }
        await registration.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.That(store[PushNotificationService.DevicePushTokenStorageKey], Is.EqualTo("new-token"));
        Assert.That(store[PushNotificationService.PendingUnregisterUserIdStorageKey], Is.EqualTo(owner.Id.ToString("D")));
        preferences.Verify(x => x.UnregisterDeviceAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        native.Verify(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SessionLoss_WithRegisteredToken_PreservesOwnerAndRotatesNativeToken(bool deleteFails)
    {
        var owner = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            Guid.NewGuid(), "owner@ictu.edu.vn", "Student", "Local", true);
        RoomToRentRadar.Core.Models.Authentication.AuthUser? currentUser = owner;
        var store = new Dictionary<string, string?>
        {
            [PushNotificationService.DevicePushTokenStorageKey] = "expired-session-token"
        };
        var storage = new Mock<ISecureStorageService>();
        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.GetValueOrDefault(key));
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string value) => store[key] = value).Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>())).Callback((string key) => store.Remove(key));
        var auth = new Mock<IAuthSessionState>();
        auth.SetupGet(x => x.CurrentUser).Returns(() => currentUser);
        auth.SetupGet(x => x.IsAuthenticated).Returns(() => currentUser is not null);
        var native = new Mock<INativePushTokenProvider>();
        native.Setup(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .Returns(() => deleteFails ? Task.FromException(new HttpRequestException("Offline")) : Task.CompletedTask);
        var preferences = new Mock<INotificationPreferencesClient>();
        preferences.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        using var service = new PushNotificationService(preferences.Object,
            Mock.Of<IPlatformNotificationPermissionService>(), native.Object, storage.Object, auth.Object);

        currentUser = null;
        auth.Raise(x => x.CurrentUserChanged += null, auth.Object, currentUser!);
        // Storage and native mocks complete synchronously, including the failure fallback.
        native.Verify(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.Multiple(() =>
        {
            Assert.That(store.ContainsKey(PushNotificationService.DevicePushTokenStorageKey), Is.False);
            Assert.That(store[PushNotificationService.PendingUnregisterTokenStorageKey], Is.EqualTo("expired-session-token"));
            Assert.That(store[PushNotificationService.PendingUnregisterUserIdStorageKey], Is.EqualTo(owner.Id.ToString("D")));
            Assert.That(store.ContainsKey(PushNotificationService.PendingNativeTokenDeleteStorageKey), Is.EqualTo(deleteFails));
        });

        deleteFails = false;
        currentUser = owner with { Id = Guid.NewGuid() };
        await service.FlushPendingUnregisterAsync();
        preferences.Verify(x => x.UnregisterDeviceAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(store[PushNotificationService.PendingUnregisterUserIdStorageKey], Is.EqualTo(owner.Id.ToString("D")));
        currentUser = owner;
        await service.FlushPendingUnregisterAsync();
        preferences.Verify(x => x.UnregisterDeviceAsync("expired-session-token", It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(store.ContainsKey(PushNotificationService.PendingUnregisterTokenStorageKey), Is.False);
        Assert.That(store.ContainsKey(PushNotificationService.PendingNativeTokenDeleteStorageKey), Is.False);
    }

    [Test]
    public async Task EnsurePermissionAndRegisterAsync_WhenTokenUnavailable_DoesNotRegisterFakeDevice()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);
        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PushTokenResult.Unavailable());

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        var status = await service.EnsurePermissionAndRegisterAsync();

        Assert.That(status, Is.EqualTo(NotificationPermissionStatus.Granted));
        prefsClient.Verify(
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task EnsurePermissionAndRegisterAsync_WhenTokenIsSimulated_DoesNotRegisterAsRealFcmDevice()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);
        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PushTokenResult.Simulated("sim-token-1"));

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        await service.EnsurePermissionAndRegisterAsync();

        prefsClient.Verify(
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task EnsurePermissionAndRegisterAsync_WhenRealNativeTokenAvailable_RegistersAndPersistsToken()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);
        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("Pixel 8");
        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PushTokenResult.Real("fcm-real-token-xyz"));

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        await service.EnsurePermissionAndRegisterAsync();

        prefsClient.Verify(
            x => x.RegisterDeviceAsync("fcm-real-token-xyz", PushPlatformModel.Android, "Pixel 8", It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Once);
        storage.Verify(x => x.SetAsync("push_notification_device_token", "fcm-real-token-xyz"), Times.Once);
    }

    [Test]
    public async Task UnregisterCurrentDeviceAsync_WhenTokenStored_UnregistersOnBackendAndClearsLocalStorage()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync("push_notification_device_token"))
            .ReturnsAsync("fcm-real-token-xyz");

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        await service.UnregisterCurrentDeviceAsync();

        prefsClient.Verify(x => x.UnregisterDeviceAsync("fcm-real-token-xyz", It.IsAny<CancellationToken>()), Times.Once);
        storage.Verify(x => x.Remove("push_notification_device_token"), Times.Once);
    }

    [Test]
    public async Task UnregisterCurrentDeviceAsync_WhenOfflineFails_PreservesPendingUnregisterTokenAndFlushesLater()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();
        authState.SetupGet(x => x.IsAuthenticated).Returns(true);

        storage.Setup(x => x.GetAsync(PushNotificationService.DevicePushTokenStorageKey))
            .ReturnsAsync("fcm-offline-token");
        prefsClient.Setup(x => x.UnregisterDeviceAsync("fcm-offline-token", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Offline"));

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        Assert.ThrowsAsync<HttpRequestException>(() => service.UnregisterCurrentDeviceAsync());

        storage.Verify(x => x.SetAsync(PushNotificationService.PendingUnregisterTokenStorageKey, "fcm-offline-token"), Times.Once);
        tokenProvider.Verify(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()), Times.Once);

        // Once network returns, FlushPendingUnregisterAsync retries and clears the pending key.
        storage.Setup(x => x.GetAsync(PushNotificationService.PendingUnregisterTokenStorageKey))
            .ReturnsAsync("fcm-offline-token");
        prefsClient.Setup(x => x.UnregisterDeviceAsync("fcm-offline-token", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        await service.FlushPendingUnregisterAsync();

        storage.Verify(x => x.Remove(PushNotificationService.PendingUnregisterTokenStorageKey), Times.Once);
    }

    [Test]
    public async Task SyncRefreshedTokenAsync_WhenAuthenticated_RegistersRotatedToken()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);
        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("LG X6");
        authState.SetupGet(x => x.IsAuthenticated).Returns(true);

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        await service.SyncRefreshedTokenAsync("fcm-rotated-token-999");

        prefsClient.Verify(
            x => x.RegisterDeviceAsync("fcm-rotated-token-999", PushPlatformModel.Android, "LG X6", It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Once);
        storage.Verify(x => x.SetAsync(PushNotificationService.DevicePushTokenStorageKey, "fcm-rotated-token-999"), Times.Once);
    }

    [Test]
    public async Task SyncRefreshedTokenAsync_WhenPermissionDenied_DoesNotRegisterOrPersistToken()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Denied);

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        await service.SyncRefreshedTokenAsync("fcm-denied-rotated-token");

        permService.Verify(x => x.RequestPermissionAsync(It.IsAny<CancellationToken>()), Times.Never);
        prefsClient.Verify(
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        storage.Verify(
            x => x.SetAsync(PushNotificationService.DevicePushTokenStorageKey, It.IsAny<string>()),
            Times.Never);
    }

    [TestCase(NotificationPermissionStatus.Unknown)]
    [TestCase(NotificationPermissionStatus.Unsupported)]
    public async Task SyncRefreshedTokenAsync_WhenPermissionNotGranted_DoesNotRegisterToken(
        NotificationPermissionStatus status)
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(status);

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        await service.SyncRefreshedTokenAsync("fcm-ungranted-token");

        prefsClient.Verify(
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        storage.Verify(
            x => x.SetAsync(PushNotificationService.DevicePushTokenStorageKey, It.IsAny<string>()),
            Times.Never);
    }

    [Test]
    public async Task SyncRefreshedTokenAsync_WhenPermissionRevokedAfterRegistration_UnregistersStoredTokenWithoutRegisteringNewToken()
    {
        var userId = Guid.NewGuid();
        var currentUser = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            userId, "student@ictu.edu.vn", "Student", "Local", true);
        var store = new Dictionary<string, string?>();
        var permissionStatus = NotificationPermissionStatus.Granted;

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string val) => store[key] = val)
            .Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));

        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        authState.SetupGet(x => x.CurrentUser).Returns(currentUser);
        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("Pixel 9");
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => permissionStatus);
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PushTokenResult.Real("fcm-initial-token"));

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        await service.EnsurePermissionAndRegisterAsync();
        Assert.That(store[PushNotificationService.DevicePushTokenStorageKey], Is.EqualTo("fcm-initial-token"));

        // User revokes POST_NOTIFICATIONS in Android Settings, then FCM rotates the token.
        permissionStatus = NotificationPermissionStatus.Denied;
        await service.SyncRefreshedTokenAsync("fcm-rotated-after-revoke");

        prefsClient.Verify(
            x => x.RegisterDeviceAsync("fcm-rotated-after-revoke", It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        prefsClient.Verify(
            x => x.UnregisterDeviceAsync("fcm-initial-token", It.IsAny<CancellationToken>()),
            Times.Once);
        tokenProvider.Verify(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(store.ContainsKey(PushNotificationService.DevicePushTokenStorageKey), Is.False);
    }

    [Test]
    public async Task RegisterIfPermissionGrantedAsync_WhenPermissionRevokedAfterRegistration_UnregistersStoredToken()
    {
        var store = new Dictionary<string, string?>
        {
            [PushNotificationService.DevicePushTokenStorageKey] = "fcm-active-token"
        };

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));
        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Denied);

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        await service.RegisterIfPermissionGrantedAsync();

        prefsClient.Verify(
            x => x.UnregisterDeviceAsync("fcm-active-token", It.IsAny<CancellationToken>()),
            Times.Once);
        prefsClient.Verify(
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.That(store.ContainsKey(PushNotificationService.DevicePushTokenStorageKey), Is.False);
    }

    [Test]
    public async Task RegisterIfPermissionGrantedAsync_WhenDenied_DoesNotPromptOrRegister()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Denied);

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        await service.RegisterIfPermissionGrantedAsync();

        permService.Verify(x => x.RequestPermissionAsync(It.IsAny<CancellationToken>()), Times.Never);
        prefsClient.Verify(
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task OfflineLogoutThenDifferentAccountLogin_ShouldNotFalseUnregisterOldAccountOrDiscardPendingToken()
    {
        var userAId = Guid.NewGuid();
        var userBId = Guid.NewGuid();
        var currentUser = new RoomToRentRadar.Core.Models.Authentication.AuthUser(userAId, "a@ictu.edu.vn", "Student", "Local", true);

        var store = new Dictionary<string, string?>
        {
            [PushNotificationService.DevicePushTokenStorageKey] = "fcm-token-A"
        };

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string val) => store[key] = val)
            .Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));

        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        authState.SetupGet(x => x.CurrentUser).Returns(() => currentUser);
        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("Pixel");
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);

        // 1. Account A logs out offline: backend unregister fails AND native token delete fails
        prefsClient.Setup(x => x.UnregisterDeviceAsync("fcm-token-A", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Offline"));
        tokenProvider.Setup(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Play Services offline"));

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        Assert.ThrowsAsync<HttpRequestException>(() => service.UnregisterCurrentDeviceAsync());

        Assert.Multiple(() =>
        {
            Assert.That(store[PushNotificationService.PendingUnregisterTokenStorageKey], Is.EqualTo("fcm-token-A"));
            Assert.That(store[PushNotificationService.PendingUnregisterUserIdStorageKey], Is.EqualTo(userAId.ToString("D")));
            Assert.That(store[PushNotificationService.PendingNativeTokenDeleteStorageKey], Is.EqualTo("1"));
        });

        // 2. Account B logs in online: native token delete succeeds & rotates token to fcm-token-B
        currentUser = new RoomToRentRadar.Core.Models.Authentication.AuthUser(userBId, "b@ictu.edu.vn", "Student", "Local", true);
        prefsClient.Setup(x => x.UnregisterDeviceAsync("fcm-token-A", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        tokenProvider.Setup(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PushTokenResult.Real("fcm-token-B"));

        await service.RegisterIfPermissionGrantedAsync();

        // Account B MUST NOT have called UnregisterDeviceAsync for Account A's token and MUST NOT have discarded A's pending state
        prefsClient.Verify(x => x.UnregisterDeviceAsync("fcm-token-A", It.IsAny<CancellationToken>()), Times.Once); // only the failed attempt during A's logout
        prefsClient.Verify(x => x.RegisterDeviceAsync("fcm-token-B", PushPlatformModel.Android, "Pixel", It.IsAny<long?>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Multiple(() =>
        {
            Assert.That(store.ContainsKey(PushNotificationService.PendingNativeTokenDeleteStorageKey), Is.False);
            Assert.That(store[PushNotificationService.PendingUnregisterTokenStorageKey], Is.EqualTo("fcm-token-A"));
            Assert.That(store[PushNotificationService.PendingUnregisterUserIdStorageKey], Is.EqualTo(userAId.ToString("D")));
        });

        // 3. When Account A signs back in, FlushPendingUnregisterAsync cleanly unregisters fcm-token-A
        currentUser = new RoomToRentRadar.Core.Models.Authentication.AuthUser(userAId, "a@ictu.edu.vn", "Student", "Local", true);
        await service.FlushPendingUnregisterAsync();

        prefsClient.Verify(x => x.UnregisterDeviceAsync("fcm-token-A", It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.That(store.ContainsKey(PushNotificationService.PendingUnregisterTokenStorageKey), Is.False);
    }

    [Test]
    public void NativeTokenDeleteTaskCompletion_WhenFirebaseTaskFails_FaultsTaskInsteadOfCompletingSuccessfully()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rootError = new IOException("SERVICE_NOT_AVAILABLE");

        NativeTokenDeleteTaskCompletion.Complete(
            tcs,
            isSuccessful: false,
            isCanceled: false,
            error: rootError,
            errorMessage: rootError.Message);

        var ex = Assert.ThrowsAsync<InvalidOperationException>(async () => await tcs.Task);
        Assert.Multiple(() =>
        {
            Assert.That(tcs.Task.IsFaulted, Is.True);
            Assert.That(ex!.Message, Does.Contain("SERVICE_NOT_AVAILABLE"));
            Assert.That(ex.InnerException, Is.SameAs(rootError));
        });
    }

    [Test]
    public void NativeTokenDeleteTaskCompletion_WhenFirebaseTaskCanceled_CancelsTask()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        NativeTokenDeleteTaskCompletion.Complete(
            tcs,
            isSuccessful: false,
            isCanceled: true);

        Assert.That(tcs.Task.IsCanceled, Is.True);
    }

    [Test]
    public async Task NativeTokenDeleteTaskCompletion_WhenFirebaseTaskSucceeds_CompletesTask()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        NativeTokenDeleteTaskCompletion.Complete(
            tcs,
            isSuccessful: true,
            isCanceled: false);

        await tcs.Task;
        Assert.That(tcs.Task.IsCompletedSuccessfully, Is.True);
    }

    [Test]
    public async Task OfflineLogout_WhenFirebaseDeleteFails_KeepsPendingFlagAcrossFailedAppReopenAndClearsOnlyAfterSuccessfulRetryOnStartup()
    {
        var userAId = Guid.NewGuid();
        var currentUser = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            userAId, "a@ictu.edu.vn", "Student", "Local", true);
        var isAuthenticated = true;

        var store = new Dictionary<string, string?>
        {
            [PushNotificationService.DevicePushTokenStorageKey] = "fcm-token-offline-A"
        };

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string val) => store[key] = val)
            .Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));

        authState.SetupGet(x => x.IsAuthenticated).Returns(() => isAuthenticated);
        authState.SetupGet(x => x.CurrentUser).Returns(() => isAuthenticated ? currentUser : null);

        // 1. Account A logs out while offline: both backend unregister and Firebase DeleteToken fail.
        prefsClient.Setup(x => x.UnregisterDeviceAsync("fcm-token-offline-A", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Network unavailable"));
        tokenProvider.Setup(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SERVICE_NOT_AVAILABLE"));

        var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        Assert.ThrowsAsync<HttpRequestException>(() => service.UnregisterCurrentDeviceAsync());

        // User is now logged out.
        isAuthenticated = false;
        Assert.Multiple(() =>
        {
            Assert.That(store[PushNotificationService.PendingNativeTokenDeleteStorageKey], Is.EqualTo("1"));
            Assert.That(store[PushNotificationService.PendingUnregisterTokenStorageKey], Is.EqualTo("fcm-token-offline-A"));
            Assert.That(store[PushNotificationService.PendingUnregisterUserIdStorageKey], Is.EqualTo(userAId.ToString("D")));
        });

        // 2. User reopens app while STILL offline and logged out: retry runs, fails again, and MUST keep the pending flag.
        await service.ReconcilePendingLifecycleAsync();

        tokenProvider.Verify(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.That(store[PushNotificationService.PendingNativeTokenDeleteStorageKey], Is.EqualTo("1"),
            "Pending native delete flag must remain set until Firebase confirms deletion succeeded.");

        // 3. Network returns and user reopens app (still logged out): retry succeeds and clears the pending native delete flag.
        tokenProvider.Setup(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        await service.ReconcilePendingLifecycleAsync();

        tokenProvider.Verify(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        Assert.Multiple(() =>
        {
            Assert.That(store.ContainsKey(PushNotificationService.PendingNativeTokenDeleteStorageKey), Is.False);
            Assert.That(store[PushNotificationService.PendingUnregisterTokenStorageKey], Is.EqualTo("fcm-token-offline-A"));
        });
    }

    [Test]
    public async Task RegisterIfPermissionGrantedAsync_WhenBlockedMidFlightAndLogoutOccursBeforeCompletion_UnregistersAndNeverPersistsLoggedOutToken()
    {
        var userAId = Guid.NewGuid();
        var userA = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            userAId, "a@ictu.edu.vn", "Student", "Local", true);
        var isAuthenticated = true;
        var sessionEpoch = 1L;
        var store = new Dictionary<string, string?>();

        var registerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRegister = new TaskCompletionSource<PushDeviceRegistrationModel?>(TaskCreationOptions.RunContinuationsAsynchronously);

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string val) => store[key] = val)
            .Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));

        authState.SetupGet(x => x.IsAuthenticated).Returns(() => isAuthenticated);
        authState.SetupGet(x => x.CurrentUser).Returns(() => isAuthenticated ? userA : null);
        authState.SetupGet(x => x.SessionEpoch).Returns(() => sessionEpoch);

        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("Pixel 9");
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PushTokenResult.Real("fcm-inflight-token"));

        // Block RegisterDeviceAsync mid-flight and intentionally ignore CancellationToken to simulate
        // a response already returning from the backend when logout starts.
        prefsClient.Setup(x => x.RegisterDeviceAsync("fcm-inflight-token", PushPlatformModel.Android, "Pixel 9", It.IsAny<long?>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                registerStarted.TrySetResult();
                return releaseRegister.Task;
            });

        using var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        var registerTask = service.RegisterIfPermissionGrantedAsync();
        await registerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // User initiates logout (AppShell calls UnregisterCurrentDeviceAsync while session is still authenticated).
        var logoutTask = service.UnregisterCurrentDeviceAsync();

        // Let the blocked in-flight registration response complete now.
        releaseRegister.SetResult(new PushDeviceRegistrationModel(
            "dev-1", PushPlatformModel.Android, "Pixel 9", true, DateTimeOffset.UtcNow));

        await Task.WhenAll(registerTask, logoutTask).WaitAsync(TimeSpan.FromSeconds(5));

        // Session teardown finishes.
        isAuthenticated = false;
        sessionEpoch++;
        authState.Raise(x => x.CurrentUserChanged += null, authState.Object, (RoomToRentRadar.Core.Models.Authentication.AuthUser?)null!);

        prefsClient.Verify(x => x.UnregisterDeviceAsync("fcm-inflight-token", It.IsAny<CancellationToken>()), Times.Once);
        tokenProvider.Verify(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(store.ContainsKey(PushNotificationService.DevicePushTokenStorageKey), Is.False,
            "Late registration completion must never persist a token after logout.");
    }

    [Test]
    public async Task RegisterIfPermissionGrantedAsync_WhenSessionLogsOutDirectlyWhileRequestInFlight_DeletesNativeTokenRecordsPendingUnregisterAndNeverPersistsToken()
    {
        var userAId = Guid.NewGuid();
        var userA = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            userAId, "a@ictu.edu.vn", "Student", "Local", true);
        var isAuthenticated = true;
        var sessionEpoch = 1L;
        var store = new Dictionary<string, string?>();

        var registerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRegister = new TaskCompletionSource<PushDeviceRegistrationModel?>(TaskCreationOptions.RunContinuationsAsynchronously);

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string val) => store[key] = val)
            .Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));

        authState.SetupGet(x => x.IsAuthenticated).Returns(() => isAuthenticated);
        authState.SetupGet(x => x.CurrentUser).Returns(() => isAuthenticated ? userA : null);
        authState.SetupGet(x => x.SessionEpoch).Returns(() => sessionEpoch);

        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("Pixel 9");
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PushTokenResult.Real("fcm-late-after-session-loss"));

        prefsClient.Setup(x => x.RegisterDeviceAsync("fcm-late-after-session-loss", PushPlatformModel.Android, "Pixel 9", It.IsAny<long?>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                registerStarted.TrySetResult();
                return releaseRegister.Task;
            });

        using var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        var registerTask = service.RegisterIfPermissionGrantedAsync();
        await registerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Direct session teardown (e.g. token expiration / LogoutAsync) while registration request is still in flight.
        isAuthenticated = false;
        sessionEpoch++;
        authState.Raise(x => x.CurrentUserChanged += null, authState.Object, (RoomToRentRadar.Core.Models.Authentication.AuthUser?)null!);

        releaseRegister.SetResult(new PushDeviceRegistrationModel(
            "dev-2", PushPlatformModel.Android, "Pixel 9", true, DateTimeOffset.UtcNow));

        await registerTask.WaitAsync(TimeSpan.FromSeconds(5));

        tokenProvider.Verify(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.Multiple(() =>
        {
            Assert.That(store.ContainsKey(PushNotificationService.DevicePushTokenStorageKey), Is.False);
            Assert.That(store[PushNotificationService.PendingUnregisterTokenStorageKey], Is.EqualTo("fcm-late-after-session-loss"));
            Assert.That(store[PushNotificationService.PendingUnregisterUserIdStorageKey], Is.EqualTo(userAId.ToString("D")));
        });
    }

    [Test]
    public async Task PendingNativeDeleteRetryFailsDuringRegister_ThenSucceedsOnReconcile_SkipsDoomedTokenAndRegistersFreshToken()
    {
        var userId = Guid.NewGuid();
        var user = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            userId, "student@ictu.edu.vn", "Student", "Local", true);
        var store = new Dictionary<string, string?>
        {
            [PushNotificationService.PendingNativeTokenDeleteStorageKey] = "1"
        };

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string val) => store[key] = val)
            .Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));

        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        authState.SetupGet(x => x.CurrentUser).Returns(user);
        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("Pixel 9");
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);

        // 1. Pending native delete retry FAILS during registration attempt.
        tokenProvider.Setup(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SERVICE_NOT_AVAILABLE"));
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PushTokenResult.Real("fcm-old-doomed-token"));

        using var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        await service.RegisterIfPermissionGrantedAsync();

        prefsClient.Verify(
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.Multiple(() =>
        {
            Assert.That(store[PushNotificationService.PendingNativeTokenDeleteStorageKey], Is.EqualTo("1"));
            Assert.That(store.ContainsKey(PushNotificationService.DevicePushTokenStorageKey), Is.False);
        });

        // 2. Play Services recovers -> ReconcilePendingLifecycleAsync deletes the old native token
        //    and immediately fetches + registers a fresh post-delete token for the authenticated session.
        tokenProvider.Setup(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PushTokenResult.Real("fcm-fresh-post-delete"));

        await service.ReconcilePendingLifecycleAsync();

        prefsClient.Verify(
            x => x.RegisterDeviceAsync("fcm-fresh-post-delete", PushPlatformModel.Android, "Pixel 9", It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Once);
        Assert.Multiple(() =>
        {
            Assert.That(store.ContainsKey(PushNotificationService.PendingNativeTokenDeleteStorageKey), Is.False);
            Assert.That(store[PushNotificationService.DevicePushTokenStorageKey], Is.EqualTo("fcm-fresh-post-delete"));
        });
    }

    [Test]
    public async Task ConcurrentLifecycleCallbacks_ReconcileRegisterAndRefresh_AreStrictlySerializedAndLeaveFreshTokenRegistered()
    {
        var userId = Guid.NewGuid();
        var user = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            userId, "student@ictu.edu.vn", "Student", "Local", true);
        var store = new Dictionary<string, string?>
        {
            [PushNotificationService.PendingNativeTokenDeleteStorageKey] = "1"
        };

        var activeOperations = 0;
        var maxConcurrentOperations = 0;
        var eventOrder = new List<string>();
        var orderLock = new object();

        void EnterOp(string name)
        {
            var current = Interlocked.Increment(ref activeOperations);
            int prevMax;
            do
            {
                prevMax = Volatile.Read(ref maxConcurrentOperations);
                if (current <= prevMax)
                {
                    break;
                }
            }
            while (Interlocked.CompareExchange(ref maxConcurrentOperations, current, prevMax) != prevMax);

            lock (orderLock)
            {
                eventOrder.Add(name);
            }
        }

        void ExitOp() => Interlocked.Decrement(ref activeOperations);

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string val) => store[key] = val)
            .Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));

        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        authState.SetupGet(x => x.CurrentUser).Returns(user);
        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("Pixel 9");
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);

        tokenProvider.Setup(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                EnterOp("delete");
                try { await Task.Delay(25); }
                finally { ExitOp(); }
            });
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                EnterOp("get");
                try
                {
                    await Task.Delay(15);
                    return PushTokenResult.Real("fcm-serialized-fresh-token");
                }
                finally { ExitOp(); }
            });
        prefsClient.Setup(x => x.RegisterDeviceAsync(It.IsAny<string>(), PushPlatformModel.Android, "Pixel 9", It.IsAny<long?>(), It.IsAny<CancellationToken>()))
            .Returns(async (string token, PushPlatformModel _, string? _, long? _, CancellationToken _) =>
            {
                EnterOp($"register:{token}");
                try
                {
                    await Task.Delay(15);
                    return new PushDeviceRegistrationModel("dev-s", PushPlatformModel.Android, "Pixel 9", true, DateTimeOffset.UtcNow);
                }
                finally { ExitOp(); }
            });

        using var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        // Fire concurrent lifecycle callbacks (App.OnWindowForegrounded + AppShell sign-in + FCM OnNewToken).
        await Task.WhenAll(
            service.ReconcilePendingLifecycleAsync(),
            service.RegisterIfPermissionGrantedAsync(),
            service.SyncRefreshedTokenAsync("fcm-serialized-fresh-token"));

        Assert.Multiple(() =>
        {
            Assert.That(maxConcurrentOperations, Is.EqualTo(1), "Delete/get/register operations must be strictly serialized.");
            Assert.That(eventOrder.First(), Is.EqualTo("delete"), "Pending native token deletion must complete before any get/register.");
            Assert.That(store.ContainsKey(PushNotificationService.PendingNativeTokenDeleteStorageKey), Is.False);
            Assert.That(store[PushNotificationService.DevicePushTokenStorageKey], Is.EqualTo("fcm-serialized-fresh-token"));
        });
        tokenProvider.Verify(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()), Times.Once);
        prefsClient.Verify(
            x => x.RegisterDeviceAsync("fcm-serialized-fresh-token", PushPlatformModel.Android, "Pixel 9", It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.AtLeastOnce);
    }

    [Test]
    public async Task UnregisterCurrentDeviceAsync_WhenNativeGetTokenNeverCompletes_CancelsAndFinishesWithinBoundedTime()
    {
        var userId = Guid.NewGuid();
        var user = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            userId, "student@ictu.edu.vn", "Student", "Local", true);
        var store = new Dictionary<string, string?>();

        var getTokenStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var neverCompletingGetToken = new TaskCompletionSource<PushTokenResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string val) => store[key] = val)
            .Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));

        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        authState.SetupGet(x => x.CurrentUser).Returns(user);
        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("Pixel 9");
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);

        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken _) =>
            {
                getTokenStarted.TrySetResult();
                return neverCompletingGetToken.Task;
            });

        using var service = new PushNotificationService(
            prefsClient.Object,
            permService.Object,
            tokenProvider.Object,
            storage.Object,
            authState.Object,
            nativeTokenOperationTimeout: TimeSpan.FromSeconds(5));

        var registerTask = service.RegisterIfPermissionGrantedAsync();
        await getTokenStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // Logout must immediately cancel the hung GetToken() wait and complete well below the 5s timeout.
        var logoutTask = service.UnregisterCurrentDeviceAsync();
        await Task.WhenAll(registerTask, logoutTask).WaitAsync(TimeSpan.FromSeconds(2));

        prefsClient.Verify(
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.That(store.ContainsKey(PushNotificationService.DevicePushTokenStorageKey), Is.False);
    }

    [Test]
    public async Task UnregisterCurrentDeviceAsync_WhenNativeDeleteTokenNeverCompletes_TimesOutPersistsPendingDeleteAndFinishes()
    {
        var userId = Guid.NewGuid();
        var user = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            userId, "student@ictu.edu.vn", "Student", "Local", true);
        var store = new Dictionary<string, string?>
        {
            [PushNotificationService.DevicePushTokenStorageKey] = "fcm-active-token"
        };

        var neverCompletingDelete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string val) => store[key] = val)
            .Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));

        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        authState.SetupGet(x => x.CurrentUser).Returns(user);

        tokenProvider.Setup(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken _) => neverCompletingDelete.Task);

        using var service = new PushNotificationService(
            prefsClient.Object,
            permService.Object,
            tokenProvider.Object,
            storage.Object,
            authState.Object,
            nativeTokenOperationTimeout: TimeSpan.FromMilliseconds(120));

        await service.UnregisterCurrentDeviceAsync().WaitAsync(TimeSpan.FromSeconds(2));

        prefsClient.Verify(x => x.UnregisterDeviceAsync("fcm-active-token", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Multiple(() =>
        {
            Assert.That(store.ContainsKey(PushNotificationService.DevicePushTokenStorageKey), Is.False);
            Assert.That(store[PushNotificationService.PendingNativeTokenDeleteStorageKey], Is.EqualTo("1"),
                "Timed-out native token deletion must persist PendingNativeTokenDeleteStorageKey for retry.");
        });
    }

    [Test]
    public async Task ReconcilePendingLifecycleAsync_WhenPendingDeleteRetrySucceedsAfterTimeout_FetchesAndRegistersNewTokenOnce()
    {
        var userId = Guid.NewGuid();
        var user = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            userId, "student@ictu.edu.vn", "Student", "Local", true);
        var store = new Dictionary<string, string?>
        {
            [PushNotificationService.PendingNativeTokenDeleteStorageKey] = "1"
        };

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string val) => store[key] = val)
            .Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));

        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        authState.SetupGet(x => x.CurrentUser).Returns(user);
        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("Pixel 9");
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);

        tokenProvider.Setup(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PushTokenResult.Real("fcm-post-timeout-fresh"));

        using var service = new PushNotificationService(
            prefsClient.Object,
            permService.Object,
            tokenProvider.Object,
            storage.Object,
            authState.Object,
            nativeTokenOperationTimeout: TimeSpan.FromMilliseconds(250));

        await service.ReconcilePendingLifecycleAsync();

        tokenProvider.Verify(x => x.DeleteRegistrationTokenAsync(It.IsAny<CancellationToken>()), Times.Once);
        tokenProvider.Verify(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()), Times.Once);
        prefsClient.Verify(
            x => x.RegisterDeviceAsync("fcm-post-timeout-fresh", PushPlatformModel.Android, "Pixel 9", It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Once);
        Assert.Multiple(() =>
        {
            Assert.That(store.ContainsKey(PushNotificationService.PendingNativeTokenDeleteStorageKey), Is.False);
            Assert.That(store[PushNotificationService.DevicePushTokenStorageKey], Is.EqualTo("fcm-post-timeout-fresh"));
        });
    }

    [Test]
    public async Task RegisterIfPermissionGrantedAsync_WhenNativeGetTokenCompletesLateAfterLogout_DoesNotStoreOrRegisterForOldSession()
    {
        var userId = Guid.NewGuid();
        var user = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            userId, "student@ictu.edu.vn", "Student", "Local", true);
        var isAuthenticated = true;
        var sessionEpoch = 1L;
        var store = new Dictionary<string, string?>();

        var getTokenStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lateNativeToken = new TaskCompletionSource<PushTokenResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string val) => store[key] = val)
            .Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));

        authState.SetupGet(x => x.IsAuthenticated).Returns(() => isAuthenticated);
        authState.SetupGet(x => x.CurrentUser).Returns(() => isAuthenticated ? user : null);
        authState.SetupGet(x => x.SessionEpoch).Returns(() => sessionEpoch);

        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("Pixel 9");
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);

        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken _) =>
            {
                getTokenStarted.TrySetResult();
                return lateNativeToken.Task;
            });

        using var service = new PushNotificationService(
            prefsClient.Object,
            permService.Object,
            tokenProvider.Object,
            storage.Object,
            authState.Object,
            nativeTokenOperationTimeout: TimeSpan.FromSeconds(5));

        var registerTask = service.RegisterIfPermissionGrantedAsync();
        await getTokenStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // Logout completes while native GetToken() callback is still pending.
        await service.UnregisterCurrentDeviceAsync().WaitAsync(TimeSpan.FromSeconds(2));
        isAuthenticated = false;
        sessionEpoch++;
        authState.Raise(x => x.CurrentUserChanged += null, authState.Object, (RoomToRentRadar.Core.Models.Authentication.AuthUser?)null!);

        // Native Firebase callback finally fires late after logout.
        lateNativeToken.TrySetResult(PushTokenResult.Real("fcm-late-old-session-token"));
        await registerTask.WaitAsync(TimeSpan.FromSeconds(2));

        prefsClient.Verify(
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        prefsClient.Verify(
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<long?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.That(store.ContainsKey(PushNotificationService.DevicePushTokenStorageKey), Is.False,
            "A late native token callback after logout must never persist or register for the old session.");
    }

    [Test]
    public async Task RegisterIfPermissionGrantedAsync_FetchesOwnershipVersionAndPassesItToRegisterDevice()
    {
        var userId = Guid.NewGuid();
        var user = new RoomToRentRadar.Core.Models.Authentication.AuthUser(
            userId, "student@ictu.edu.vn", "Student", "Local", true);
        var store = new Dictionary<string, string?>();

        var prefsClient = new Mock<INotificationPreferencesClient>();
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(0L);
        var permService = new Mock<IPlatformNotificationPermissionService>();
        var tokenProvider = new Mock<INativePushTokenProvider>();
        var storage = new Mock<ISecureStorageService>();
        var authState = new Mock<IAuthSessionState>();

        storage.Setup(x => x.GetAsync(It.IsAny<string>()))
            .ReturnsAsync((string key) => store.TryGetValue(key, out var val) ? val : null);
        storage.Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string key, string val) => store[key] = val)
            .Returns(Task.CompletedTask);
        storage.Setup(x => x.Remove(It.IsAny<string>()))
            .Callback((string key) => store.Remove(key));

        authState.SetupGet(x => x.IsAuthenticated).Returns(true);
        authState.SetupGet(x => x.CurrentUser).Returns(user);
        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("Pixel 9");
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NotificationPermissionStatus.Granted);
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PushTokenResult.Real("fcm-versioned-token"));
        prefsClient.Setup(x => x.GetDeviceOwnershipVersionAsync("fcm-versioned-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(3L);

        using var service = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        await service.RegisterIfPermissionGrantedAsync();

        prefsClient.Verify(
            x => x.GetDeviceOwnershipVersionAsync("fcm-versioned-token", It.IsAny<CancellationToken>()),
            Times.Once);
        prefsClient.Verify(
            x => x.RegisterDeviceAsync("fcm-versioned-token", PushPlatformModel.Android, "Pixel 9", 3L, It.IsAny<CancellationToken>()),
            Times.Once);
        Assert.That(store[PushNotificationService.DevicePushTokenStorageKey], Is.EqualTo("fcm-versioned-token"));
    }
}
