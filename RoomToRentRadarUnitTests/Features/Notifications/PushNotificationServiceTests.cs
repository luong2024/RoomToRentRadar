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
}
