using NSubstitute;
using RoomToRentRadar.Application.UseCases.Notifications;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Notifications;

[TestFixture]
public class NotificationUseCasesTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private IDeviceRegistrationRepository _deviceRepo = null!;
    private INotificationRepository _notificationRepo = null!;
    private IClock _clock = null!;

    [SetUp]
    public void SetUp()
    {
        _deviceRepo = Substitute.For<IDeviceRegistrationRepository>();
        _notificationRepo = Substitute.For<INotificationRepository>();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(FixedNow);
    }

    [Test]
    public async Task RegisterDevice_ValidGuidAndRequest_UpsertsRegistration()
    {
        var useCase = new RegisterDeviceUseCase(_deviceRepo, _clock);
        var installationId = Guid.NewGuid().ToString("D");

        await useCase.ExecuteAsync("user-1", installationId, new RegisterDeviceRequest("token-abc", DevicePlatform.Android));

        await _deviceRepo.Received(1).UpsertAsync(
            Arg.Is<DeviceRegistration>(d =>
                d.InstallationId == Guid.Parse(installationId) &&
                d.UserId == "user-1" &&
                d.PushToken == "token-abc" &&
                d.Platform == DevicePlatform.Android &&
                d.LastSeenAtUtc == FixedNow),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RegisterDevice_InvalidInstallationId_ThrowsDomainValidationException()
    {
        var useCase = new RegisterDeviceUseCase(_deviceRepo, _clock);

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync("user-1", "not-a-guid", new RegisterDeviceRequest("token", DevicePlatform.Android)),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync("user-1", Guid.Empty.ToString(), new RegisterDeviceRequest("token", DevicePlatform.Android)),
            Throws.TypeOf<DomainValidationException>());

        await _deviceRepo.DidNotReceiveWithAnyArgs().UpsertAsync(default!, default);
    }

    [Test]
    public async Task UnregisterDevice_ValidGuid_DeletesOwned()
    {
        var useCase = new UnregisterDeviceUseCase(_deviceRepo);
        var id = Guid.NewGuid();

        await useCase.ExecuteAsync("user-1", id.ToString("D"));

        await _deviceRepo.Received(1).DeleteOwnedAsync(id, "user-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UnregisterDevice_InvalidGuid_ThrowsDomainValidationException()
    {
        var useCase = new UnregisterDeviceUseCase(_deviceRepo);

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync("user-1", "bad-guid"),
            Throws.TypeOf<DomainValidationException>());
    }

    [Test]
    public async Task ListMyNotifications_MapsDtosAndUnreadCount()
    {
        var entity = Notification.Create(
            "n1",
            "user-1",
            NotificationType.NewListingMatch,
            "Title",
            "Body",
            NotificationTargetType.Room,
            "room-1",
            FixedNow);
        _notificationRepo.ListByUserIdAsync("user-1", 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedNotificationEntries([entity], TotalCount: 1, UnreadCount: 1));

        var useCase = new ListMyNotificationsUseCase(_notificationRepo);
        var page = await useCase.ExecuteAsync("user-1", 1, 20);

        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(1));
            Assert.That(page.UnreadCount, Is.EqualTo(1));
            Assert.That(page.Items, Has.Count.EqualTo(1));
            Assert.That(page.Items[0].Id, Is.EqualTo("n1"));
            Assert.That(page.Items[0].TargetId, Is.EqualTo("room-1"));
        });
    }

    [Test]
    public async Task MarkNotificationsRead_AllOrIds_ValidatesAndCallsRepository()
    {
        var useCase = new MarkNotificationsReadUseCase(_notificationRepo);

        await useCase.ExecuteAsync("user-1", new MarkNotificationsReadRequest(null, All: true));
        await _notificationRepo.Received(1).MarkReadAsync("user-1", null, true, Arg.Any<CancellationToken>());

        await useCase.ExecuteAsync("user-1", new MarkNotificationsReadRequest(["n1", "n2"], All: false));
        await _notificationRepo.Received(1).MarkReadAsync(
            "user-1",
            Arg.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { "n1", "n2" })),
            false,
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task MarkNotificationsRead_InvalidRequests_ThrowDomainValidationException()
    {
        var useCase = new MarkNotificationsReadUseCase(_notificationRepo);
        var tooMany = Enumerable.Range(1, 101).Select(i => $"n-{i}").ToArray();

        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync("user-1", new MarkNotificationsReadRequest(null, All: false)),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync("user-1", new MarkNotificationsReadRequest(Array.Empty<string>(), All: false)),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync("user-1", new MarkNotificationsReadRequest(["n1", " "], All: false)),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            async () => await useCase.ExecuteAsync("user-1", new MarkNotificationsReadRequest(tooMany, All: false)),
            Throws.TypeOf<DomainValidationException>());

        await _notificationRepo.DidNotReceiveWithAnyArgs().MarkReadAsync(default!, default, default, default);
    }
}
