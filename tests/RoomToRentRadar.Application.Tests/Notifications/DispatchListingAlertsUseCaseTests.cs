using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Notifications;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.Tests.Notifications;

[TestFixture]
public class DispatchListingAlertsUseCaseTests
{
    private static readonly DateTimeOffset FixedNowUtc = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task ExecuteAsync_WhenDeviceActiveAndPushEnabled_ShouldSendAndMarkAlertRecordSent()
    {
        var userId = Guid.NewGuid();
        var savedSearch = CreateSavedSearch(userId, "Near ICTU");
        var room = CreateDisplayableRoom("room-101");
        var record = SavedSearchAlertRecord.CreatePending(savedSearch.Id, userId, room.Id, FixedNowUtc);

        var candidate = new AlertDispatchCandidateDto(
            record.Id, savedSearch.Id, savedSearch.Name, userId, room.Id, room.Title, room.Price, room.Address, FixedNowUtc, 2);

        var sender = new FakePushSender(_ => PushDeliveryResult.Delivered("fcm-msg-1"), isSimulatedProvider: false);
        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, [candidate]),
            new FakeRoomReader(room),
            new FakeSavedSearchRepo([savedSearch]),
            new FakeAlertLogRepo([record]),
            new FakeSettingsRepo(),
            new FakeDeviceRepo([PushDeviceRegistration.Create(userId, "token-android-1", PushPlatform.Android, "Pixel", FixedNowUtc)]),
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
            Assert.That(record.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Sent));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenFallbackSenderSimulates_ShouldMarkSimulatedNotSent()
    {
        var userId = Guid.NewGuid();
        var savedSearch = CreateSavedSearch(userId, "ICTU");
        var room = CreateDisplayableRoom("room-104");
        var record = SavedSearchAlertRecord.CreatePending(savedSearch.Id, userId, room.Id, FixedNowUtc);
        var candidate = new AlertDispatchCandidateDto(
            record.Id, savedSearch.Id, savedSearch.Name, userId, room.Id, room.Title, room.Price, room.Address, FixedNowUtc, 2);

        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, [candidate]),
            new FakeRoomReader(room),
            new FakeSavedSearchRepo([savedSearch]),
            new FakeAlertLogRepo([record]),
            new FakeSettingsRepo(),
            new FakeDeviceRepo([PushDeviceRegistration.Create(userId, "dev-token", PushPlatform.Windows, null, FixedNowUtc)]),
            new FakePushSender(_ => PushDeliveryResult.Simulated("sim-1"), isSimulatedProvider: true),
            new AlertNotificationPayloadBuilder(),
            new FixedTimeProvider(FixedNowUtc));

        var result = await useCase.ExecuteAsync(room);

        Assert.Multiple(() =>
        {
            Assert.That(result.SimulatedCount, Is.EqualTo(1));
            Assert.That(result.SentCount, Is.EqualTo(0));
            Assert.That(record.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Simulated));
            Assert.That(record.DispatchStatus, Is.Not.EqualTo(AlertDispatchStatus.Sent));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenQuotaAlreadyConsumedAndRecordPending_ShouldRecoverAndDispatchWithoutRechargingQuota()
    {
        var userId = Guid.NewGuid();
        var savedSearch = CreateSavedSearch(userId, "Recovered Search");
        var room = CreateDisplayableRoom("room-recover-1");
        // Simulates a crash after EvaluateListingAlertsUseCase committed quota (QuotaConsumed=true, DispatchStatus=Pending).
        var pendingRecord = SavedSearchAlertRecord.CreatePending(savedSearch.Id, userId, room.Id, FixedNowUtc.AddMinutes(-2));

        // Evaluate returns 0 new candidates because deduplication sees QuotaConsumed=true.
        var sender = new FakePushSender(_ => PushDeliveryResult.Delivered("fcm-recovered"), isSimulatedProvider: false);
        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, []),
            new FakeRoomReader(room),
            new FakeSavedSearchRepo([savedSearch]),
            new FakeAlertLogRepo([pendingRecord]),
            new FakeSettingsRepo(),
            new FakeDeviceRepo([PushDeviceRegistration.Create(userId, "real-token", PushPlatform.Android, "Pixel", FixedNowUtc)]),
            sender,
            new AlertNotificationPayloadBuilder(),
            new FixedTimeProvider(FixedNowUtc));

        var result = await useCase.ExecuteAsync(room);

        Assert.Multiple(() =>
        {
            Assert.That(result.CandidatesCount, Is.EqualTo(1));
            Assert.That(result.SentCount, Is.EqualTo(1));
            Assert.That(sender.SentMessages, Has.Count.EqualTo(1));
            Assert.That(pendingRecord.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Sent));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenUpgradingFromSimulatedToRealProvider_ShouldRecoverSimulatedRecordAndMarkSent()
    {
        var userId = Guid.NewGuid();
        var savedSearch = CreateSavedSearch(userId, "Upgraded Search");
        var room = CreateDisplayableRoom("room-sim-upgrade");
        var simulatedRecord = SavedSearchAlertRecord.CreatePending(savedSearch.Id, userId, room.Id, FixedNowUtc.AddMinutes(-4));
        simulatedRecord.MarkSimulated(FixedNowUtc.AddMinutes(-3));

        var realSender = new FakePushSender(_ => PushDeliveryResult.Delivered("fcm-real-1"), isSimulatedProvider: false);
        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, []),
            new FakeRoomReader(room),
            new FakeSavedSearchRepo([savedSearch]),
            new FakeAlertLogRepo([simulatedRecord]),
            new FakeSettingsRepo(),
            new FakeDeviceRepo([PushDeviceRegistration.Create(userId, "real-token", PushPlatform.Android, "Pixel", FixedNowUtc)]),
            realSender,
            new AlertNotificationPayloadBuilder(),
            new FixedTimeProvider(FixedNowUtc));

        var result = await useCase.ExecuteAsync(room);

        Assert.Multiple(() =>
        {
            Assert.That(result.SentCount, Is.EqualTo(1));
            Assert.That(simulatedRecord.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Sent));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenOneCandidateThrows_ShouldIsolateFailureAndDispatchRemainingCandidates()
    {
        var user1 = Guid.NewGuid();
        var user2 = Guid.NewGuid();
        var search1 = CreateSavedSearch(user1, "Failing Search");
        var search2 = CreateSavedSearch(user2, "Healthy Search");
        var room = CreateDisplayableRoom("room-isolation");

        var record1 = SavedSearchAlertRecord.CreatePending(search1.Id, user1, room.Id, FixedNowUtc);
        var record2 = SavedSearchAlertRecord.CreatePending(search2.Id, user2, room.Id, FixedNowUtc);

        var candidate1 = new AlertDispatchCandidateDto(
            record1.Id, search1.Id, search1.Name, user1, room.Id, room.Title, room.Price, room.Address, FixedNowUtc, 2);
        var candidate2 = new AlertDispatchCandidateDto(
            record2.Id, search2.Id, search2.Name, user2, room.Id, room.Title, room.Price, room.Address, FixedNowUtc, 2);

        var sender = new FakePushSender(device =>
        {
            if (device.UserId == user1)
            {
                throw new InvalidOperationException("Unexpected transport crash for user1");
            }

            return PushDeliveryResult.Delivered("fcm-user2-ok");
        }, isSimulatedProvider: false);

        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, [candidate1, candidate2]),
            new FakeRoomReader(room),
            new FakeSavedSearchRepo([search1, search2]),
            new FakeAlertLogRepo([record1, record2]),
            new FakeSettingsRepo(),
            new FakeDeviceRepo([
                PushDeviceRegistration.Create(user1, "tok-1", PushPlatform.Android, null, FixedNowUtc),
                PushDeviceRegistration.Create(user2, "tok-2", PushPlatform.Android, null, FixedNowUtc)
            ]),
            sender,
            new AlertNotificationPayloadBuilder(),
            new FixedTimeProvider(FixedNowUtc));

        var result = await useCase.ExecuteAsync(room);

        Assert.Multiple(() =>
        {
            Assert.That(result.FailedCount, Is.EqualTo(1));
            Assert.That(result.SentCount, Is.EqualTo(1));
            Assert.That(record1.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Failed));
            Assert.That(record2.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Sent));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenUserMutedGlobalPush_ShouldSkipSendingAndMarkFailed()
    {
        var userId = Guid.NewGuid();
        var savedSearch = CreateSavedSearch(userId, "Budget");
        var room = CreateDisplayableRoom("room-102");
        var record = SavedSearchAlertRecord.CreatePending(savedSearch.Id, userId, room.Id, FixedNowUtc);
        var candidate = new AlertDispatchCandidateDto(
            record.Id, savedSearch.Id, savedSearch.Name, userId, room.Id, room.Title, room.Price, room.Address, FixedNowUtc, 2);

        var mutedSettings = UserNotificationSettings.CreateDefault(userId, FixedNowUtc);
        mutedSettings.SetPushEnabled(false, FixedNowUtc);

        var sender = new FakePushSender(_ => PushDeliveryResult.Delivered("msg"), isSimulatedProvider: false);
        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, [candidate]),
            new FakeRoomReader(room),
            new FakeSavedSearchRepo([savedSearch]),
            new FakeAlertLogRepo([record]),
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
        var savedSearch = CreateSavedSearch(userId, "Near Campus");
        var room = CreateDisplayableRoom("room-103");
        var record = SavedSearchAlertRecord.CreatePending(savedSearch.Id, userId, room.Id, FixedNowUtc);
        var candidate = new AlertDispatchCandidateDto(
            record.Id, savedSearch.Id, savedSearch.Name, userId, room.Id, room.Title, room.Price, room.Address, FixedNowUtc, 2);

        var device = PushDeviceRegistration.Create(userId, "stale-token", PushPlatform.Android, null, FixedNowUtc);
        var deviceRepo = new FakeDeviceRepo([device]);
        var sender = new FakePushSender(_ => PushDeliveryResult.Failed("UNREGISTERED", isInvalidToken: true), isSimulatedProvider: false);

        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, [candidate]),
            new FakeRoomReader(room),
            new FakeSavedSearchRepo([savedSearch]),
            new FakeAlertLogRepo([record]),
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
    public async Task ExecuteAsync_WhenRoomNotDisplayable_ShouldSkipEvaluationAndRecovery()
    {
        var userId = Guid.NewGuid();
        var savedSearch = CreateSavedSearch(userId, "Near ICTU");
        var unavailableRoom = CreateDisplayableRoom("room-rented");
        unavailableRoom.Status = RoomToRentRadar.Domain.Entities.RoomStatus.Rented;
        var pendingRecord = SavedSearchAlertRecord.CreatePending(savedSearch.Id, userId, unavailableRoom.Id, FixedNowUtc.AddMinutes(-2));

        var sender = new FakePushSender(_ => PushDeliveryResult.Delivered("msg"), isSimulatedProvider: false);
        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(unavailableRoom.Id, []),
            new FakeRoomReader(unavailableRoom),
            new FakeSavedSearchRepo([savedSearch]),
            new FakeAlertLogRepo([pendingRecord]),
            new FakeSettingsRepo(),
            new FakeDeviceRepo([PushDeviceRegistration.Create(userId, "tok-1", PushPlatform.Android, null, FixedNowUtc)]),
            sender,
            new AlertNotificationPayloadBuilder(),
            new FixedTimeProvider(FixedNowUtc));

        var result = await useCase.ExecuteAsync(unavailableRoom);

        Assert.Multiple(() =>
        {
            Assert.That(result.SentCount, Is.EqualTo(0));
            Assert.That(result.CandidatesCount, Is.EqualTo(0));
            Assert.That(sender.SentMessages, Is.Empty);
        });
    }

    [Test]
    public async Task RecoverPendingAlertsAsync_WhenSavedSearchPausedOrDeleted_ShouldTerminateRecordsAndPreventQueueStarvation()
    {
        var user1 = Guid.NewGuid();
        var user2 = Guid.NewGuid();
        var user3 = Guid.NewGuid();

        var pausedSearch = CreateSavedSearch(user1, "Paused Search");
        pausedSearch.PauseAlerts(FixedNowUtc);
        var deletedSearchId = Guid.NewGuid(); // does not exist in repo
        var activeSearch = CreateSavedSearch(user3, "Active Search");

        var room = CreateDisplayableRoom("room-starvation-check");
        var recPaused = SavedSearchAlertRecord.CreatePending(pausedSearch.Id, user1, room.Id, FixedNowUtc.AddMinutes(-3));
        var recDeleted = SavedSearchAlertRecord.CreatePending(deletedSearchId, user2, room.Id, FixedNowUtc.AddMinutes(-2));
        var recActive = SavedSearchAlertRecord.CreatePending(activeSearch.Id, user3, room.Id, FixedNowUtc.AddMinutes(-1));

        var alertLogRepo = new FakeAlertLogRepo([recPaused, recDeleted, recActive]);
        var sender = new FakePushSender(_ => PushDeliveryResult.Delivered("msg-ok"), isSimulatedProvider: false);
        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, []),
            new FakeRoomReader(room),
            new FakeSavedSearchRepo([pausedSearch, activeSearch]),
            alertLogRepo,
            new FakeSettingsRepo(),
            new FakeDeviceRepo([PushDeviceRegistration.Create(user3, "tok-u3", PushPlatform.Android, null, FixedNowUtc)]),
            sender,
            new AlertNotificationPayloadBuilder(),
            new FixedTimeProvider(FixedNowUtc));

        // Cycle 1 with batch size 2 picks up the two ineligible records and terminates them
        var dispatchedCycle1 = await useCase.RecoverPendingAlertsAsync(maxBatchSize: 2);
        // Cycle 2 must now reach the valid 3rd record instead of starving on the first 2
        var dispatchedCycle2 = await useCase.RecoverPendingAlertsAsync(maxBatchSize: 2);

        Assert.Multiple(() =>
        {
            Assert.That(dispatchedCycle1, Is.EqualTo(0));
            Assert.That(recPaused.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Failed));
            Assert.That(recPaused.IsTransientFailure, Is.False);
            Assert.That(recDeleted.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Failed));
            Assert.That(recDeleted.IsTransientFailure, Is.False);
            Assert.That(dispatchedCycle2, Is.EqualTo(1));
            Assert.That(recActive.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Sent));
            Assert.That(sender.SentMessages, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task RecoverPendingAlertsAsync_WhenRoomPriceNoLongerMatchesSavedSearch_ShouldNotSendAndTerminateRecord()
    {
        var userId = Guid.NewGuid();
        var savedSearch = SavedSearch.Create(
            userId,
            "Under 2M",
            SavedSearchCriteria.Create(maxPrice: 2_000_000m),
            alertEnabled: true,
            dailyLimit: 3,
            nowUtc: FixedNowUtc);
        var room = CreateDisplayableRoom("room-price-increased");
        room.Price = 3_000_000m; // Landlord raised price above student's 2M budget

        var pendingRecord = SavedSearchAlertRecord.CreatePending(savedSearch.Id, userId, room.Id, FixedNowUtc.AddMinutes(-2));
        var sender = new FakePushSender(_ => PushDeliveryResult.Delivered("msg-should-not-send"), isSimulatedProvider: false);
        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, []),
            new FakeRoomReader(room),
            new FakeSavedSearchRepo([savedSearch]),
            new FakeAlertLogRepo([pendingRecord]),
            new FakeSettingsRepo(),
            new FakeDeviceRepo([PushDeviceRegistration.Create(userId, "tok-budget", PushPlatform.Android, null, FixedNowUtc)]),
            sender,
            new AlertNotificationPayloadBuilder(),
            new FixedTimeProvider(FixedNowUtc));

        var dispatched = await useCase.RecoverPendingAlertsAsync(maxBatchSize: 10);

        Assert.Multiple(() =>
        {
            Assert.That(dispatched, Is.EqualTo(0));
            Assert.That(sender.SentMessages, Is.Empty);
            Assert.That(pendingRecord.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Failed));
            Assert.That(pendingRecord.IsTransientFailure, Is.False);
            Assert.That(pendingRecord.FailureReason, Does.Contain("no longer matches"));
        });
    }

    [Test]
    public async Task RecoverPendingAlertsAsync_WhenTransientFailureOccurs_ShouldRetryWithBackoffWithoutRechargingQuota()
    {
        var userId = Guid.NewGuid();
        var savedSearch = CreateSavedSearch(userId, "Transient Retry Search");
        var room = CreateDisplayableRoom("room-transient");
        var record = SavedSearchAlertRecord.CreatePending(savedSearch.Id, userId, room.Id, FixedNowUtc);
        var time = new MutableTimeProvider(FixedNowUtc);

        var attempt = 0;
        var sender = new FakePushSender(_ =>
        {
            attempt++;
            return attempt == 1
                ? PushDeliveryResult.Failed("FCM HTTP 503", isInvalidToken: false, isTransient: true)
                : PushDeliveryResult.Delivered("fcm-retry-ok");
        }, isSimulatedProvider: false);

        var evalUseCase = new FakeEvaluateUseCase(room.Id, []);
        var useCase = new DispatchListingAlertsUseCase(
            evalUseCase,
            new FakeRoomReader(room),
            new FakeSavedSearchRepo([savedSearch]),
            new FakeAlertLogRepo([record]),
            new FakeSettingsRepo(),
            new FakeDeviceRepo([PushDeviceRegistration.Create(userId, "tok-1", PushPlatform.Android, null, FixedNowUtc)]),
            sender,
            new AlertNotificationPayloadBuilder(),
            time);

        // Attempt 1 -> transient 503 failure sets RetryCount=1, NextRetryAtUtc=T+1m
        var dispatched1 = await useCase.RecoverPendingAlertsAsync();
        Assert.Multiple(() =>
        {
            Assert.That(dispatched1, Is.EqualTo(0));
            Assert.That(record.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Failed));
            Assert.That(record.IsTransientFailure, Is.True);
            Assert.That(record.RetryCount, Is.EqualTo(1));
            Assert.That(record.NextRetryAtUtc, Is.EqualTo(FixedNowUtc.AddMinutes(1)));
        });

        // Before backoff window expires (T+30s) -> not retried yet
        time.UtcNow = FixedNowUtc.AddSeconds(30);
        var dispatchedTooEarly = await useCase.RecoverPendingAlertsAsync();
        Assert.That(dispatchedTooEarly, Is.EqualTo(0));
        Assert.That(attempt, Is.EqualTo(1));

        // After backoff window expires (T+2m) -> retried and succeeds WITHOUT calling evaluator / recharging quota
        time.UtcNow = FixedNowUtc.AddMinutes(2);
        var dispatched2 = await useCase.RecoverPendingAlertsAsync();
        Assert.Multiple(() =>
        {
            Assert.That(dispatched2, Is.EqualTo(1));
            Assert.That(record.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Sent));
            Assert.That(record.IsTransientFailure, Is.False);
            Assert.That(evalUseCase.ExecuteCalls, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenOneRecoverableLookupThrows_ShouldIsolateAndStillDispatchOtherCandidates()
    {
        var user1 = Guid.NewGuid();
        var user2 = Guid.NewGuid();
        var brokenSearchId = Guid.NewGuid();
        var healthySearch = CreateSavedSearch(user2, "Healthy Search");
        var room = CreateDisplayableRoom("room-queue-isolation");

        var brokenRecord = SavedSearchAlertRecord.CreatePending(brokenSearchId, user1, room.Id, FixedNowUtc.AddMinutes(-3));
        var healthyRecord = SavedSearchAlertRecord.CreatePending(healthySearch.Id, user2, room.Id, FixedNowUtc.AddMinutes(-2));

        var sender = new FakePushSender(_ => PushDeliveryResult.Delivered("fcm-ok"), isSimulatedProvider: false);
        var useCase = new DispatchListingAlertsUseCase(
            new FakeEvaluateUseCase(room.Id, []),
            new FakeRoomReader(room),
            new ThrowingForIdSavedSearchRepo([healthySearch], brokenSearchId),
            new FakeAlertLogRepo([brokenRecord, healthyRecord]),
            new FakeSettingsRepo(),
            new FakeDeviceRepo([PushDeviceRegistration.Create(user2, "tok-2", PushPlatform.Android, null, FixedNowUtc)]),
            sender,
            new AlertNotificationPayloadBuilder(),
            new FixedTimeProvider(FixedNowUtc));

        var result = await useCase.ExecuteAsync(room);

        Assert.Multiple(() =>
        {
            Assert.That(result.FailedCount, Is.EqualTo(1));
            Assert.That(result.SentCount, Is.EqualTo(1));
            Assert.That(healthyRecord.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Sent));
        });
    }

    private static SavedSearch CreateSavedSearch(Guid userId, string name) =>
        SavedSearch.Create(userId, name, SavedSearchCriteria.Create(maxPrice: 3_000_000m), alertEnabled: true, dailyLimit: 3, nowUtc: FixedNowUtc);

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

    private sealed class MutableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = initial;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class FakeEvaluateUseCase(string roomId, IReadOnlyList<AlertDispatchCandidateDto> candidates) : IEvaluateListingAlertsUseCase
    {
        public int ExecuteCalls { get; private set; }

        public Task<EvaluateListingAlertsResultDto> ExecuteAsync(Room room, CancellationToken cancellationToken = default)
        {
            ExecuteCalls++;
            return Task.FromResult(new EvaluateListingAlertsResultDto(roomId, candidates.Count, candidates));
        }

        public Task<EvaluateListingAlertsResultDto> ExecuteByRoomIdAsync(string id, CancellationToken cancellationToken = default)
        {
            ExecuteCalls++;
            return Task.FromResult(new EvaluateListingAlertsResultDto(id, candidates.Count, candidates));
        }
    }

    private sealed class FakeRoomReader(Room room) : IRoomReader
    {
        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult<Room?>(id == room.Id ? room : null);
    }

    private sealed class FakeSavedSearchRepo(IReadOnlyList<SavedSearch> searches) : ISavedSearchRepository
    {
        public Task<SavedSearch?> GetByIdAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken = default) =>
            Task.FromResult(searches.FirstOrDefault(s => s.UserId == userId && s.Id == savedSearchId));
        public Task<SavedSearch?> GetByIdIncludingDeletingAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken = default) =>
            GetByIdAsync(userId, savedSearchId, cancellationToken);
        public Task<IReadOnlyList<SavedSearch>> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SavedSearch>>(searches.Where(s => s.UserId == userId).ToList());
        public Task<int> CountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(searches.Count(s => s.UserId == userId));
        public Task<IReadOnlyList<SavedSearch>> GetActiveAlertSearchesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SavedSearch>>(searches.Where(s => s.IsAlertActive).ToList());
        public Task<SavedSearch> CreateAsync(SavedSearch savedSearch, CancellationToken cancellationToken = default) => Task.FromResult(savedSearch);
        public Task<(SavedSearch? SavedSearch, SavedSearchCreateStatus Status)> TryCreateWithQuotaAsync(SavedSearch savedSearch, int maxAllowed, CancellationToken cancellationToken = default) =>
            Task.FromResult<(SavedSearch?, SavedSearchCreateStatus)>((savedSearch, SavedSearchCreateStatus.Created));
        public Task<SavedSearch> UpdateAsync(SavedSearch savedSearch, CancellationToken cancellationToken = default) => Task.FromResult(savedSearch);
        public Task<bool> DeleteAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    private sealed class ThrowingForIdSavedSearchRepo(IReadOnlyList<SavedSearch> searches, Guid throwingSearchId) : ISavedSearchRepository
    {
        public Task<SavedSearch?> GetByIdAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken = default)
        {
            if (savedSearchId == throwingSearchId)
            {
                throw new InvalidOperationException("Simulated repository lookup error");
            }

            return Task.FromResult(searches.FirstOrDefault(s => s.UserId == userId && s.Id == savedSearchId));
        }

        public Task<SavedSearch?> GetByIdIncludingDeletingAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken = default) =>
            GetByIdAsync(userId, savedSearchId, cancellationToken);
        public Task<IReadOnlyList<SavedSearch>> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SavedSearch>>(searches.Where(s => s.UserId == userId).ToList());
        public Task<int> CountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(searches.Count(s => s.UserId == userId));
        public Task<IReadOnlyList<SavedSearch>> GetActiveAlertSearchesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SavedSearch>>(searches.Where(s => s.IsAlertActive).ToList());
        public Task<SavedSearch> CreateAsync(SavedSearch savedSearch, CancellationToken cancellationToken = default) => Task.FromResult(savedSearch);
        public Task<(SavedSearch? SavedSearch, SavedSearchCreateStatus Status)> TryCreateWithQuotaAsync(SavedSearch savedSearch, int maxAllowed, CancellationToken cancellationToken = default) =>
            Task.FromResult<(SavedSearch?, SavedSearchCreateStatus)>((savedSearch, SavedSearchCreateStatus.Created));
        public Task<SavedSearch> UpdateAsync(SavedSearch savedSearch, CancellationToken cancellationToken = default) => Task.FromResult(savedSearch);
        public Task<bool> DeleteAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    private sealed class FakeAlertLogRepo(List<SavedSearchAlertRecord> records) : ISavedSearchAlertLogRepository
    {
        public Task<bool> ExistsAsync(Guid savedSearchId, string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult(records.Any(r => r.SavedSearchId == savedSearchId && r.RoomId == roomId));

        public Task<SavedSearchAlertRecord?> GetByIdAsync(Guid savedSearchId, string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult(records.FirstOrDefault(r => r.SavedSearchId == savedSearchId && r.RoomId == roomId));

        public Task<bool> TryCreatePendingAsync(SavedSearchAlertRecord r, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> TryReserveAsync(SavedSearchAlertRecord r, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> TryMarkQuotaConsumedAsync(SavedSearchAlertRecord r, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task DeleteRecordAsync(Guid savedSearchId, string alertRecordId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<SavedSearchAlertRecord>> GetBySavedSearchIdAsync(Guid savedSearchId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SavedSearchAlertRecord>>(records.Where(r => r.SavedSearchId == savedSearchId).ToList());
        public Task UpdateStatusAsync(SavedSearchAlertRecord r, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeleteBySavedSearchIdAsync(Guid savedSearchId, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<SavedSearchAlertRecord>> GetRecoverableByRoomIdAsync(
            string roomId,
            bool includeSimulated,
            DateTimeOffset nowUtc,
            DateTimeOffset staleClaimBeforeUtc,
            CancellationToken cancellationToken = default)
        {
            var matched = records
                .Where(r => r.RoomId == roomId && r.CanClaimForDispatch(nowUtc, staleClaimBeforeUtc, includeSimulated))
                .ToList();
            return Task.FromResult<IReadOnlyList<SavedSearchAlertRecord>>(matched);
        }

        public Task<IReadOnlyList<SavedSearchAlertRecord>> GetRecoverableBatchAsync(
            bool includeSimulated,
            DateTimeOffset nowUtc,
            DateTimeOffset staleClaimBeforeUtc,
            int maxBatchSize = 50,
            CancellationToken cancellationToken = default)
        {
            var matched = records
                .Where(r => r.CanClaimForDispatch(nowUtc, staleClaimBeforeUtc, includeSimulated))
                .Take(maxBatchSize)
                .ToList();
            return Task.FromResult<IReadOnlyList<SavedSearchAlertRecord>>(matched);
        }

        public Task<bool> TryClaimForDispatchAsync(
            SavedSearchAlertRecord record,
            DateTimeOffset claimedAtUtc,
            DateTimeOffset staleClaimBeforeUtc,
            bool includeSimulated,
            CancellationToken cancellationToken = default)
        {
            if (!record.CanClaimForDispatch(claimedAtUtc, staleClaimBeforeUtc, includeSimulated))
            {
                return Task.FromResult(false);
            }

            record.MarkDispatching(claimedAtUtc);
            return Task.FromResult(true);
        }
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

    private sealed class FakePushSender(Func<PushDeviceRegistration, PushDeliveryResult> handler, bool isSimulatedProvider) : IPushNotificationSender
    {
        public bool IsSimulatedProvider => isSimulatedProvider;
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
