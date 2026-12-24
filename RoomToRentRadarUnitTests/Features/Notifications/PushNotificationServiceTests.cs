using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.Notifications;
using RoomToRentRadar.Services.Notifications;

namespace RoomToRentRadarUnitTests.Features.Notifications;

[TestFixture]
public sealed class PushNotificationServiceTests
{
    [Test]
    public async Task EnsurePermissionAndRegisterAsync_WhenTokenUnavailable_DoesNotRegisterFakeDevice()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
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
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task EnsurePermissionAndRegisterAsync_WhenTokenIsSimulated_DoesNotRegisterAsRealFcmDevice()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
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
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task EnsurePermissionAndRegisterAsync_WhenRealNativeTokenAvailable_RegistersAndPersistsToken()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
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
            x => x.RegisterDeviceAsync("fcm-real-token-xyz", PushPlatformModel.Android, "Pixel 8", It.IsAny<CancellationToken>()),
            Times.Once);
        storage.Verify(x => x.SetAsync("push_notification_device_token", "fcm-real-token-xyz"), Times.Once);
    }

    [Test]
    public async Task UnregisterCurrentDeviceAsync_WhenTokenStored_UnregistersOnBackendAndClearsLocalStorage()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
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
            x => x.RegisterDeviceAsync("fcm-rotated-token-999", PushPlatformModel.Android, "LG X6", It.IsAny<CancellationToken>()),
            Times.Once);
        storage.Verify(x => x.SetAsync(PushNotificationService.DevicePushTokenStorageKey, "fcm-rotated-token-999"), Times.Once);
    }

    [Test]
    public async Task SyncRefreshedTokenAsync_WhenPermissionDenied_DoesNotRegisterOrPersistToken()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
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
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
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
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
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
            x => x.RegisterDeviceAsync("fcm-rotated-after-revoke", It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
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
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        Assert.That(store.ContainsKey(PushNotificationService.DevicePushTokenStorageKey), Is.False);
    }

    [Test]
    public async Task RegisterIfPermissionGrantedAsync_WhenDenied_DoesNotPromptOrRegister()
    {
        var prefsClient = new Mock<INotificationPreferencesClient>();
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
            x => x.RegisterDeviceAsync(It.IsAny<string>(), It.IsAny<PushPlatformModel>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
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
        prefsClient.Verify(x => x.RegisterDeviceAsync("fcm-token-B", PushPlatformModel.Android, "Pixel", It.IsAny<CancellationToken>()), Times.Once);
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
}
