using System.Net;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Services.Notifications.Core;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadarUnitTests.Notifications;

[TestFixture]
public class PushRegistrationCoordinatorTests
{
    private INotificationGateway _gateway = null!;
    private IPushTokenProvider _tokenProvider = null!;
    private ISessionStore _sessionStore = null!;
    private InMemoryPreferencesStore _preferences = null!;
    private INotificationPermissionService _permissionService = null!;
    private Guid _installId;

    [SetUp]
    public void SetUp()
    {
        _gateway = Substitute.For<INotificationGateway>();
        _tokenProvider = Substitute.For<IPushTokenProvider>();
        _sessionStore = Substitute.For<ISessionStore>();
        _preferences = new InMemoryPreferencesStore();
        _permissionService = Substitute.For<INotificationPermissionService>();

        _installId = Guid.NewGuid();
        _tokenProvider.GetOrCreateInstallationId().Returns(_installId);
        _tokenProvider.Platform.Returns(DevicePlatform.Android);
        _tokenProvider.GetTokenAsync(Arg.Any<CancellationToken>()).Returns("fcm-token-xyz");
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);
        _permissionService.IsGrantedAsync().Returns(true);
        _permissionService.RequestAsync().Returns(true);
    }

    [Test]
    public async Task SyncOnSignedInAsync_EnabledAndTokenAvailable_RegistersDevice()
    {
        var coordinator = BuildCoordinator();

        await coordinator.SyncOnSignedInAsync();

        await _gateway.Received(1).RegisterDeviceAsync(
            _installId,
            Arg.Is<RegisterDeviceRequest>(r => r.PushToken == "fcm-token-xyz" && r.Platform == DevicePlatform.Android),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SyncOnSignedInAsync_DisabledOrMissingTokenOrNetworkError_DoesNotThrow()
    {
        _preferences.SetString(PushRegistrationCoordinator.PushEnabledPreferenceKey, "false");
        var coordinator = BuildCoordinator();

        Assert.That(coordinator.IsPushEnabled, Is.False);
        await coordinator.SyncOnSignedInAsync();
        await _gateway.DidNotReceiveWithAnyArgs().RegisterDeviceAsync(default, default!, default);

        _preferences.SetString(PushRegistrationCoordinator.PushEnabledPreferenceKey, "true");
        _tokenProvider.GetTokenAsync(Arg.Any<CancellationToken>()).Returns((string?)null);
        await coordinator.SyncOnSignedInAsync();
        await _gateway.DidNotReceiveWithAnyArgs().RegisterDeviceAsync(default, default!, default);

        _tokenProvider.GetTokenAsync(Arg.Any<CancellationToken>()).Returns("fcm-token-xyz");
        _gateway.RegisterDeviceAsync(_installId, Arg.Any<RegisterDeviceRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("network down", (HttpStatusCode)0, "NETWORK_ERROR"));
        Assert.DoesNotThrowAsync(async () => await coordinator.SyncOnSignedInAsync());
    }

    [Test]
    public async Task SetPushEnabledAsync_DisableThenEnable_UnregistersAndRegistersDevice()
    {
        var coordinator = BuildCoordinator();

        var afterDisable = await coordinator.SetPushEnabledAsync(false);
        Assert.Multiple(() =>
        {
            Assert.That(afterDisable, Is.False);
            Assert.That(coordinator.IsPushEnabled, Is.False);
            Assert.That(_preferences.GetString(PushRegistrationCoordinator.PushEnabledPreferenceKey), Is.EqualTo("false"));
        });
        await _gateway.Received(1).UnregisterDeviceAsync(_installId, Arg.Any<CancellationToken>());

        _permissionService.IsGrantedAsync().Returns(false);
        _permissionService.RequestAsync().Returns(true);
        var afterEnable = await coordinator.SetPushEnabledAsync(true);
        Assert.Multiple(() =>
        {
            Assert.That(afterEnable, Is.True);
            Assert.That(coordinator.IsPushEnabled, Is.True);
        });
        await _permissionService.Received(1).RequestAsync();
        await _gateway.Received(1).RegisterDeviceAsync(
            _installId,
            Arg.Is<RegisterDeviceRequest>(r => r.PushToken == "fcm-token-xyz"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UnregisterOnSignOutAsync_WhenValidSession_CallsUnregisterDevice()
    {
        var coordinator = BuildCoordinator();

        await coordinator.UnregisterOnSignOutAsync();

        await _gateway.Received(1).UnregisterDeviceAsync(_installId, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SetPushEnabledAsync_WhenPermissionDenied_SetsLastPermissionDeniedTrue()
    {
        _permissionService.IsGrantedAsync().Returns(false);
        _permissionService.RequestAsync().Returns(false);
        var coordinator = BuildCoordinator();

        var effective = await coordinator.SetPushEnabledAsync(true);

        Assert.Multiple(() =>
        {
            Assert.That(effective, Is.True);
            Assert.That(coordinator.IsPushEnabled, Is.True);
            Assert.That(coordinator.LastPermissionDenied, Is.True);
        });

        _permissionService.IsGrantedAsync().Returns(true);
        await coordinator.SetPushEnabledAsync(true);
        Assert.That(coordinator.LastPermissionDenied, Is.False);
    }

    [Test]
    public async Task TokenRefreshed_WhenSignedInAndEnabled_RegistersNewToken()
    {
        var registered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _gateway.RegisterDeviceAsync(
                _installId,
                Arg.Is<RegisterDeviceRequest>(r => r.PushToken == "rotated-fcm-token"),
                Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                registered.TrySetResult(true);
                return Task.CompletedTask;
            });

        var coordinator = BuildCoordinator();
        _ = coordinator.IsPushEnabled;

        _tokenProvider.TokenRefreshed += Raise.Event<EventHandler<string>>(_tokenProvider, "rotated-fcm-token");
        await registered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        await _gateway.Received(1).RegisterDeviceAsync(
            _installId,
            Arg.Is<RegisterDeviceRequest>(r => r.PushToken == "rotated-fcm-token"),
            Arg.Any<CancellationToken>());
    }

    private PushRegistrationCoordinator BuildCoordinator() =>
        new(_gateway, _tokenProvider, _sessionStore, _preferences, _permissionService);
}
