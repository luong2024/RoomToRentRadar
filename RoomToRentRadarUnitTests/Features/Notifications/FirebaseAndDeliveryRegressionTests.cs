using System.Text;
using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.Notifications;
using RoomToRentRadar.Services.Notifications;

namespace RoomToRentRadarUnitTests.Features.Notifications;

[TestFixture]
public sealed class FirebaseAndDeliveryRegressionTests
{
    private const string MultiClientGoogleServicesJson = """
        {
          "project_info": {
            "project_number": "123456789012",
            "project_id": "roomtorentradar-prod",
            "storage_bucket": "roomtorentradar-prod.firebasestorage.app"
          },
          "client": [
            {
              "client_info": {
                "mobilesdk_app_id": "1:123456789012:android:1111111111111111",
                "android_client_info": {
                  "package_name": "com.other.stagingapp"
                }
              },
              "api_key": [
                { "current_key": "AIzaSyFirstClientKey" }
              ]
            },
            {
              "client_info": {
                "mobilesdk_app_id": "1:123456789012:android:2222222222222222",
                "android_client_info": {
                  "package_name": "com.companyname.roomtorentradar"
                }
              },
              "api_key": [
                { "current_key": "AIzaSySecondClientKey" }
              ]
            }
          ]
        }
        """;

    [Test]
    public void TryInitialize_MultipleClientsWithNoMatchingPackageName_ReturnsFalseAndDoesNotInitialize()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(MultiClientGoogleServicesJson));
        var initializedCount = 0;

        var initialized = FirebaseClientConfigParser.TryInitialize(
            stream,
            "com.companyname.unregisteredapp",
            _ => initializedCount++);

        Assert.Multiple(() =>
        {
            Assert.That(initialized, Is.False);
            Assert.That(initializedCount, Is.EqualTo(0));
        });
    }

    [Test]
    public void TryInitialize_WhenPackageNameDiffersByCase_ReturnsFalse()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(MultiClientGoogleServicesJson));
        var initializedCount = 0;

        var initialized = FirebaseClientConfigParser.TryInitialize(
            stream,
            "com.companyname.RoomToRentRadar",
            _ => initializedCount++);

        Assert.Multiple(() =>
        {
            Assert.That(initialized, Is.False);
            Assert.That(initializedCount, Is.EqualTo(0));
        });
    }

    [Test]
    public void TryInitialize_MultipleClientsWhenNonFirstClientMatches_SelectsExactMatchingClient()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(MultiClientGoogleServicesJson));
        FirebaseClientOptionsData? captured = null;

        var initialized = FirebaseClientConfigParser.TryInitialize(
            stream,
            "com.companyname.roomtorentradar",
            options => captured = options);

        Assert.Multiple(() =>
        {
            Assert.That(initialized, Is.True);
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.ProjectId, Is.EqualTo("roomtorentradar-prod"));
            Assert.That(captured.ApplicationId, Is.EqualTo("1:123456789012:android:2222222222222222"));
            Assert.That(captured.ApiKey, Is.EqualTo("AIzaSySecondClientKey"));
            Assert.That(captured.GcmSenderId, Is.EqualTo("123456789012"));
            Assert.That(captured.StorageBucket, Is.EqualTo("roomtorentradar-prod.firebasestorage.app"));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void TryInitialize_WhenPackageNameMissingOrWhitespace_ReturnsFalse(string? packageName)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(MultiClientGoogleServicesJson));
        var initializedCount = 0;

        var initialized = FirebaseClientConfigParser.TryInitialize(
            stream,
            packageName,
            _ => initializedCount++);

        Assert.Multiple(() =>
        {
            Assert.That(initialized, Is.False);
            Assert.That(initializedCount, Is.EqualTo(0));
        });
    }

    [Test]
    public void TryInitialize_WhenJsonMalformedOrStreamNull_ReturnsFalse()
    {
        var initializedCount = 0;
        using var malformed = new MemoryStream(Encoding.UTF8.GetBytes("{ invalid json"));

        var fromNull = FirebaseClientConfigParser.TryInitialize(
            null,
            "com.companyname.roomtorentradar",
            _ => initializedCount++);
        var fromMalformed = FirebaseClientConfigParser.TryInitialize(
            malformed,
            "com.companyname.roomtorentradar",
            _ => initializedCount++);

        Assert.Multiple(() =>
        {
            Assert.That(fromNull, Is.False);
            Assert.That(fromMalformed, Is.False);
            Assert.That(initializedCount, Is.EqualTo(0));
        });
    }

    [Test]
    public void TryDeliver_WhenPermissionGrantedThenRevoked_PostsBeforeRevocationAndSuppressesAfterRevocation()
    {
        var isPermissionGranted = true;
        var postedNotifications = new List<ResolvedSystemNotification>();
        var revokedCallbackCount = 0;

        var firstPayload = new IncomingPushMessagePayload(
            NotificationTitle: "New room near ICTU",
            NotificationBody: "1.8M VND • Z115 St",
            Data: new Dictionary<string, string> { ["roomId"] = "room-101" });

        var firstDelivered = PushNotificationDeliveryCoordinator.TryDeliver(
            firstPayload,
            isPostPermissionGranted: () => isPermissionGranted,
            postNotification: postedNotifications.Add,
            onPermissionRevoked: () => revokedCallbackCount++);

        // Simulate user revoking POST_NOTIFICATIONS in Android Settings.
        isPermissionGranted = false;

        var secondPayload = new IncomingPushMessagePayload(
            NotificationTitle: "Another matching room",
            NotificationBody: "1.6M VND • Quyet Thang",
            Data: new Dictionary<string, string> { ["roomId"] = "room-202" });

        var secondDelivered = PushNotificationDeliveryCoordinator.TryDeliver(
            secondPayload,
            isPostPermissionGranted: () => isPermissionGranted,
            postNotification: postedNotifications.Add,
            onPermissionRevoked: () => revokedCallbackCount++);

        Assert.Multiple(() =>
        {
            Assert.That(firstDelivered, Is.True);
            Assert.That(secondDelivered, Is.False);
            Assert.That(postedNotifications, Has.Count.EqualTo(1));
            Assert.That(postedNotifications[0].Title, Is.EqualTo("New room near ICTU"));
            Assert.That(postedNotifications[0].Body, Is.EqualTo("1.8M VND • Z115 St"));
            Assert.That(postedNotifications[0].RoomId, Is.EqualTo("room-101"));
            Assert.That(revokedCallbackCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task TryDeliver_AfterPermissionRevoked_DeactivatesRegisteredDeviceViaRevocationCallback()
    {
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
        permService.SetupGet(x => x.CurrentPlatform).Returns(PushPlatformModel.Android);
        permService.SetupGet(x => x.DeviceDisplayName).Returns("Pixel 9");
        permService.Setup(x => x.GetPermissionStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => permissionStatus);
        tokenProvider.Setup(x => x.GetRegistrationTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PushTokenResult.Real("fcm-live-token"));

        var pushService = new PushNotificationService(
            prefsClient.Object, permService.Object, tokenProvider.Object, storage.Object, authState.Object);

        await pushService.EnsurePermissionAndRegisterAsync();

        // Permission is later revoked before an incoming push arrives.
        permissionStatus = NotificationPermissionStatus.Denied;
        var postedCount = 0;
        Task? cleanupTask = null;

        var delivered = PushNotificationDeliveryCoordinator.TryDeliver(
            new IncomingPushMessagePayload("New room", "Tap to view", new Dictionary<string, string> { ["roomId"] = "room-9" }),
            isPostPermissionGranted: () => permissionStatus == NotificationPermissionStatus.Granted,
            postNotification: _ => postedCount++,
            onPermissionRevoked: () => cleanupTask = pushService.RegisterIfPermissionGrantedAsync());

        if (cleanupTask is not null)
        {
            await cleanupTask;
        }

        Assert.Multiple(() =>
        {
            Assert.That(delivered, Is.False);
            Assert.That(postedCount, Is.EqualTo(0));
            Assert.That(store.ContainsKey(PushNotificationService.DevicePushTokenStorageKey), Is.False);
        });
        prefsClient.Verify(x => x.UnregisterDeviceAsync("fcm-live-token", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public void ResolveContent_WhenNotificationFieldsMissing_FallsBackToDataAndDefaults()
    {
        var fromData = PushNotificationDeliveryCoordinator.ResolveContent(
            new IncomingPushMessagePayload(
                null,
                " ",
                new Dictionary<string, string>
                {
                    ["title"] = "Data Title",
                    ["body"] = "Data Body",
                    ["roomId"] = "room-77"
                }));

        var fromDefaults = PushNotificationDeliveryCoordinator.ResolveContent(
            new IncomingPushMessagePayload(null, null, null));

        Assert.Multiple(() =>
        {
            Assert.That(fromData.Title, Is.EqualTo("Data Title"));
            Assert.That(fromData.Body, Is.EqualTo("Data Body"));
            Assert.That(fromData.RoomId, Is.EqualTo("room-77"));
            Assert.That(fromDefaults.Title, Is.EqualTo(PushNotificationDeliveryCoordinator.DefaultTitle));
            Assert.That(fromDefaults.Body, Is.EqualTo(PushNotificationDeliveryCoordinator.DefaultBody));
            Assert.That(fromDefaults.RoomId, Is.Null);
        });
    }
}
