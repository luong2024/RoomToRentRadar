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
}
