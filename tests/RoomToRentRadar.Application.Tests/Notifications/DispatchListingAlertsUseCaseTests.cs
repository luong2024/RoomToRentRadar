using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Notifications;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.Tests.Notifications;

[TestFixture]
public class DispatchListingAlertsUseCaseTests
{
    private static readonly DateTimeOffset FixedNowUtc = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task ExecuteAsync_WhenDeviceActiveAndPushEnabled_ShouldSendAndMarkAlertRecordSent()
    {
        var userId = Guid.NewGuid();
        var savedSearchId = Guid.NewGuid();
        var room = CreateDisplayableRoom("room-101");
        var record = SavedSearchAlertRecord.CreatePending(savedSearchId, userId, room.Id, FixedNowUtc);

        var candidate = new AlertDispatchCandidateDto(
            record.Id, savedSearchId, "Near ICTU", userId, room.Id, room.Title, room.Price, room.Address, FixedNowUtc, 2);

        var evaluateUseCase = new FakeEvaluateUseCase(room.Id, [candidate]);
        var alertLogRepo = new FakeAlertLogRepo(record);
        var settingsRepo = new FakeSettingsRepo();
        var deviceRepo = new FakeDeviceRepo([PushDeviceRegistration.Create(userId, "token-android-1", PushPlatform.Android, "Pixel", FixedNowUtc)]);
        var sender = new FakePushSender(_ => PushDeliveryResult.Delivered("fcm-msg-1"));
        var useCase = new DispatchListingAlertsUseCase(
            evaluateUseCase,
            new FakeRoomReader(room),
            alertLogRepo,
            settingsRepo,
            deviceRepo,
            sender,
            new AlertNotificationPayloadBuilder(),
            new FixedTimeProvider(FixedNowUtc));

        var result = await useCase.ExecuteAsync(room);

        Assert.Multiple(() =>
        {
            Assert.That(result.SentCount, Is.EqualTo(1));
            Assert.That(result.SimulatedCount, Is.EqualTo(0));
            Assert.That(result.FailedCount, Is.EqualTo(0));
            Assert.That(sender.SentMessages, Has.Count.EqualTo(1));
            Assert.That(sender.SentMessages[0].Message.RoomId, Is.EqualTo("room-101"));
            Assert.That(record.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Sent));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenUserMutedGlobalPush_ShouldSkipSendingAndMarkFailed()
    {
        var userId = Guid.NewGuid();
        var savedSearchId = Guid.NewGuid();
        var room = CreateDisplayableRoom("room-102");
        var record = SavedSearchAlertRecord.CreatePending(savedSearchId, userId, room.Id, FixedNowUtc);
        var candidate = new AlertDispatchCandidateDto(
            record.Id, savedSearchId, "Budget", userId, room.Id, room.Title, room.Price, room.Address, FixedNowUtc, 2);

        var mutedSettings = UserNotificationSettings.CreateDefault(userId, FixedNowUtc);
        mutedSettings.SetPushEnabled(false, FixedNowUtc);

        var sender = new FakePushSender(_ => PushDeliveryResult.Delivered("msg"));
        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, [candidate]),
            new FakeRoomReader(room),
            new FakeAlertLogRepo(record),
            new FakeSettingsRepo(mutedSettings),
            new FakeDeviceRepo([PushDeviceRegistration.Create(userId, "token-1", PushPlatform.Android, null, FixedNowUtc)]),
            sender,
            new AlertNotificationPayloadBuilder(),
            new FixedTimeProvider(FixedNowUtc));

        var result = await useCase.ExecuteAsync(room);

        Assert.Multiple(() =>
        {
            Assert.That(result.SkippedMutedCount, Is.EqualTo(1));
            Assert.That(result.SentCount, Is.EqualTo(0));
            Assert.That(sender.SentMessages, Is.Empty);
            Assert.That(record.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Failed));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenSenderReportsInvalidToken_ShouldDeactivateStaleDevice()
    {
        var userId = Guid.NewGuid();
        var savedSearchId = Guid.NewGuid();
        var room = CreateDisplayableRoom("room-103");
        var record = SavedSearchAlertRecord.CreatePending(savedSearchId, userId, room.Id, FixedNowUtc);
        var candidate = new AlertDispatchCandidateDto(
            record.Id, savedSearchId, "Near Campus", userId, room.Id, room.Title, room.Price, room.Address, FixedNowUtc, 2);

        var device = PushDeviceRegistration.Create(userId, "stale-token", PushPlatform.Android, null, FixedNowUtc);
        var deviceRepo = new FakeDeviceRepo([device]);
        var sender = new FakePushSender(_ => PushDeliveryResult.Failed("UNREGISTERED", isInvalidToken: true));

        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, [candidate]),
            new FakeRoomReader(room),
            new FakeAlertLogRepo(record),
            new FakeSettingsRepo(),
            deviceRepo,
            sender,
            new AlertNotificationPayloadBuilder(),
            new FixedTimeProvider(FixedNowUtc));

        var result = await useCase.ExecuteAsync(room);

        Assert.Multiple(() =>
        {
            Assert.That(result.FailedCount, Is.EqualTo(1));
            Assert.That(device.IsActive, Is.False);
            Assert.That(record.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Failed));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenFallbackSenderSimulates_ShouldCountSimulatedAndMarkSent()
    {
        var userId = Guid.NewGuid();
        var savedSearchId = Guid.NewGuid();
        var room = CreateDisplayableRoom("room-104");
        var record = SavedSearchAlertRecord.CreatePending(savedSearchId, userId, room.Id, FixedNowUtc);
        var candidate = new AlertDispatchCandidateDto(
            record.Id, savedSearchId, "ICTU", userId, room.Id, room.Title, room.Price, room.Address, FixedNowUtc, 2);

        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, [candidate]),
            new FakeRoomReader(room),
            new FakeAlertLogRepo(record),
            new FakeSettingsRepo(),
            new FakeDeviceRepo([PushDeviceRegistration.Create(userId, "dev-token", PushPlatform.Windows, null, FixedNowUtc)]),
            new FakePushSender(_ => PushDeliveryResult.Simulated("sim-1")),
            new AlertNotificationPayloadBuilder(),
            new FixedTimeProvider(FixedNowUtc));

        var result = await useCase.ExecuteAsync(room);

        Assert.Multiple(() =>
        {
            Assert.That(result.SimulatedCount, Is.EqualTo(1));
            Assert.That(record.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Sent));
        });
    }

    private static Room CreateDisplayableRoom(string id) => new()
    {
        Id = id,
        Title = "Cozy Studio Near ICTU",
        Price = 1_800_000m,
        Area = 22,
        Address = "Z115 Street, Thai Nguyen",
        RoomType = "BoardingRoom",
        Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
        IsVerified = true,
        CreatedAt = FixedNowUtc.UtcDateTime,
        LastUpdatedDate = FixedNowUtc.UtcDateTime
    };

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeEvaluateUseCase(string roomId, IReadOnlyList<AlertDispatchCandidateDto> candidates) : IEvaluateListingAlertsUseCase
    {
        public Task<EvaluateListingAlertsResultDto> ExecuteAsync(Room room, CancellationToken cancellationToken = default) =>
            Task.FromResult(new EvaluateListingAlertsResultDto(roomId, candidates.Count, candidates));

        public Task<EvaluateListingAlertsResultDto> ExecuteByRoomIdAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(new EvaluateListingAlertsResultDto(id, candidates.Count, candidates));
    }

    private sealed class FakeRoomReader(Room room) : IRoomReader
    {
        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult<Room?>(id == room.Id ? room : null);
    }

    private sealed class FakeAlertLogRepo(SavedSearchAlertRecord record) : ISavedSearchAlertLogRepository
    {
        public Task<bool> ExistsAsync(Guid savedSearchId, string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult(record.SavedSearchId == savedSearchId && record.RoomId == roomId);

        public Task<SavedSearchAlertRecord?> GetByIdAsync(Guid savedSearchId, string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SavedSearchAlertRecord?>(record.SavedSearchId == savedSearchId && record.RoomId == roomId ? record : null);

        public Task<bool> TryCreatePendingAsync(SavedSearchAlertRecord r, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> TryReserveAsync(SavedSearchAlertRecord r, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> TryMarkQuotaConsumedAsync(SavedSearchAlertRecord r, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task DeleteRecordAsync(Guid savedSearchId, string alertRecordId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<SavedSearchAlertRecord>> GetBySavedSearchIdAsync(Guid savedSearchId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SavedSearchAlertRecord>>([record]);
        public Task UpdateStatusAsync(SavedSearchAlertRecord r, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeleteBySavedSearchIdAsync(Guid savedSearchId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeSettingsRepo(UserNotificationSettings? settings = null) : IUserNotificationSettingsRepository
    {
        private UserNotificationSettings? _settings = settings;
        public Task<UserNotificationSettings?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_settings is not null && _settings.UserId == userId ? _settings : null);
        public Task<UserNotificationSettings> UpsertAsync(UserNotificationSettings s, CancellationToken cancellationToken = default)
        {
            _settings = s;
            return Task.FromResult(s);
        }
    }

    private sealed class FakeDeviceRepo(List<PushDeviceRegistration> devices) : IPushDeviceRepository
    {
        public Task<IReadOnlyList<PushDeviceRegistration>> GetByUserIdAsync(Guid userId, bool activeOnly = true, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PushDeviceRegistration>>(
                devices.Where(d => d.UserId == userId && (!activeOnly || d.IsActive)).ToList());

        public Task<PushDeviceRegistration?> GetByTokenAsync(Guid userId, string token, CancellationToken cancellationToken = default) =>
            Task.FromResult(devices.FirstOrDefault(d => d.UserId == userId && d.Token == token));

        public Task<PushDeviceRegistration> UpsertAsync(PushDeviceRegistration registration, CancellationToken cancellationToken = default)
        {
            devices.RemoveAll(d => d.Id == registration.Id);
            devices.Add(registration);
            return Task.FromResult(registration);
        }

        public Task<bool> DeactivateByTokenAsync(Guid userId, string token, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
        {
            var found = devices.FirstOrDefault(d => d.UserId == userId && d.Token == token);
            if (found is null) return Task.FromResult(false);
            found.Deactivate(nowUtc);
            return Task.FromResult(true);
        }
    }

    private sealed class FakePushSender(Func<PushDeviceRegistration, PushDeliveryResult> handler) : IPushNotificationSender
    {
        public List<(PushDeviceRegistration Device, PushNotificationMessage Message)> SentMessages { get; } = [];

        public Task<PushDeliveryResult> SendAsync(
            PushDeviceRegistration device,
            PushNotificationMessage message,
            CancellationToken cancellationToken = default)
        {
            SentMessages.Add((device, message));
            return Task.FromResult(handler(device));
        }
    }
}
