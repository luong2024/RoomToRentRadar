using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.SavedSearches;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadar.Application.Tests.SavedSearches;

[TestFixture]
public class SavedSearchUseCaseTests
{
    private FakeSavedSearchRepository _savedSearchRepo = null!;
    private FakeSavedSearchAlertLogRepository _alertLogRepo = null!;
    private FakeRoomReader _roomReader = null!;
    private AdjustableTimeProvider _timeProvider = null!;

    private CreateSavedSearchUseCase _createUseCase = null!;
    private GetMySavedSearchesUseCase _getMyUseCase = null!;
    private GetSavedSearchByIdUseCase _getByIdUseCase = null!;
    private UpdateSavedSearchUseCase _updateUseCase = null!;
    private UpdateSavedSearchAlertRuleUseCase _updateAlertRuleUseCase = null!;
    private DeleteSavedSearchUseCase _deleteUseCase = null!;
    private EvaluateListingAlertsUseCase _evaluateUseCase = null!;

    [SetUp]
    public void SetUp()
    {
        _savedSearchRepo = new FakeSavedSearchRepository();
        _alertLogRepo = new FakeSavedSearchAlertLogRepository();
        _roomReader = new FakeRoomReader();
        _timeProvider = new AdjustableTimeProvider(new DateTimeOffset(2026, 11, 25, 8, 0, 0, TimeSpan.Zero));

        _createUseCase = new CreateSavedSearchUseCase(_savedSearchRepo, _timeProvider);
        _getMyUseCase = new GetMySavedSearchesUseCase(_savedSearchRepo, _timeProvider);
        _getByIdUseCase = new GetSavedSearchByIdUseCase(_savedSearchRepo, _timeProvider);
        _updateUseCase = new UpdateSavedSearchUseCase(_savedSearchRepo, _timeProvider);
        _updateAlertRuleUseCase = new UpdateSavedSearchAlertRuleUseCase(_savedSearchRepo, _timeProvider);
        _deleteUseCase = new DeleteSavedSearchUseCase(_savedSearchRepo, _alertLogRepo);
        _evaluateUseCase = new EvaluateListingAlertsUseCase(
            _savedSearchRepo,
            _alertLogRepo,
            _roomReader,
            new SavedSearchAlertEvaluator(),
            _timeProvider);
    }

    [Test]
    public async Task CreateAndManageSavedSearch_FullLifecycle_ShouldSucceed()
    {
        var userId = Guid.NewGuid();
        var created = await _createUseCase.ExecuteAsync(
            userId,
            new CreateSavedSearchCommand(
                Name: "ICTU under 2M",
                Criteria: new SavedSearchCriteriaDto(MaxPrice: 2_000_000m, MinArea: 15),
                AlertEnabled: true,
                DailyLimit: 3));

        Assert.Multiple(() =>
        {
            Assert.That(created.Name, Is.EqualTo("ICTU under 2M"));
            Assert.That(created.AlertRule.Status, Is.EqualTo(SavedSearchAlertStatus.Active));
            Assert.That(created.AlertRule.RemainingAlertsToday, Is.EqualTo(3));
        });

        var paused = await _updateAlertRuleUseCase.ExecuteAsync(
            userId,
            created.Id,
            new UpdateSavedSearchAlertRuleCommand(Status: SavedSearchAlertStatus.Paused));
        Assert.That(paused.AlertRule.Status, Is.EqualTo(SavedSearchAlertStatus.Paused));

        var resumed = await _updateAlertRuleUseCase.ExecuteAsync(
            userId,
            created.Id,
            new UpdateSavedSearchAlertRuleCommand(Status: SavedSearchAlertStatus.Active, DailyLimit: 2));
        Assert.Multiple(() =>
        {
            Assert.That(resumed.AlertRule.Status, Is.EqualTo(SavedSearchAlertStatus.Active));
            Assert.That(resumed.AlertRule.DailyLimit, Is.EqualTo(2));
        });

        await _deleteUseCase.ExecuteAsync(userId, created.Id);
        Assert.ThrowsAsync<SavedSearchNotFoundException>(() => _getByIdUseCase.ExecuteAsync(userId, created.Id));
    }

    [Test]
    public async Task CreateSavedSearch_WhenConcurrentRequestsExceedQuota_ShouldAtomicallyCapAtMaxPerUser()
    {
        var userId = Guid.NewGuid();
        var totalAttempts = SavedSearch.MaxSavedSearchesPerUser + 10;

        var tasks = Enumerable.Range(0, totalAttempts).Select(i => Task.Run(async () =>
        {
            try
            {
                await _createUseCase.ExecuteAsync(
                    userId,
                    new CreateSavedSearchCommand($"Search {i}", new SavedSearchCriteriaDto(MaxPrice: 2_000_000m + i)));
                return true;
            }
            catch (SavedSearchQuotaExceededException)
            {
                return false;
            }
        }));

        var results = await Task.WhenAll(tasks);
        var storedCount = await _savedSearchRepo.CountByUserIdAsync(userId);

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(x => x), Is.EqualTo(SavedSearch.MaxSavedSearchesPerUser));
            Assert.That(results.Count(x => !x), Is.EqualTo(10));
            Assert.That(storedCount, Is.EqualTo(SavedSearch.MaxSavedSearchesPerUser));
        });
    }

    [Test]
    public async Task EvaluateListingAlerts_EnforcesAC4MaxThreeAlertsPerDayAndDeduplicatesSameRoom()
    {
        var studentId = Guid.NewGuid();
        var created = await _createUseCase.ExecuteAsync(
            studentId,
            new CreateSavedSearchCommand(
                "ICTU Rooms",
                new SavedSearchCriteriaDto(MaxPrice: 2_500_000m),
                AlertEnabled: true,
                DailyLimit: 3));

        var room1 = CreateRoom("room-1", 1_500_000m);
        var eval1A = await _evaluateUseCase.ExecuteAsync(room1);
        var eval1B = await _evaluateUseCase.ExecuteAsync(room1);

        Assert.Multiple(() =>
        {
            Assert.That(eval1A.AlertsToDispatch, Has.Count.EqualTo(1));
            Assert.That(eval1A.AlertsToDispatch[0].RemainingAlertsToday, Is.EqualTo(2));
            Assert.That(eval1B.AlertsToDispatch, Is.Empty);
        });

        var eval2 = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-2", 1_600_000m));
        var eval3 = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-3", 1_700_000m));
        var eval4 = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-4", 1_800_000m));

        Assert.Multiple(() =>
        {
            Assert.That(eval2.AlertsToDispatch, Has.Count.EqualTo(1));
            Assert.That(eval3.AlertsToDispatch, Has.Count.EqualTo(1));
            Assert.That(eval3.AlertsToDispatch[0].RemainingAlertsToday, Is.EqualTo(0));
            Assert.That(eval4.AlertsToDispatch, Is.Empty);
        });

        _timeProvider.Advance(TimeSpan.FromHours(24));
        var eval4NextDay = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-4", 1_800_000m));
        Assert.That(eval4NextDay.AlertsToDispatch, Has.Count.EqualTo(1));

        var list = await _getMyUseCase.ExecuteAsync(studentId);
        Assert.That(list.Items.Single(x => x.Id == created.Id).AlertRule.AlertsSentToday, Is.EqualTo(1));
    }

    [Test]
    public async Task EvaluateListingAlerts_WhenReserveFails_ShouldNotConsumeQuotaAndRetrySucceeds()
    {
        var studentId = Guid.NewGuid();
        var created = await _createUseCase.ExecuteAsync(
            studentId,
            new CreateSavedSearchCommand("ICTU Rooms", new SavedSearchCriteriaDto(MaxPrice: 2_500_000m), AlertEnabled: true));

        _alertLogRepo.FailNextReserve = true;

        var firstRun = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-fail-reserve", 1_500_000m));
        var afterFailure = await _getByIdUseCase.ExecuteAsync(studentId, created.Id);

        Assert.Multiple(() =>
        {
            Assert.That(firstRun.AlertsToDispatch, Is.Empty);
            Assert.That(firstRun.FailedSavedSearches, Is.EqualTo(1));
            Assert.That(afterFailure.AlertRule.AlertsSentToday, Is.EqualTo(0));
            Assert.That(afterFailure.AlertRule.RemainingAlertsToday, Is.EqualTo(3));
        });

        // Retry succeeds cleanly without lost quota
        var secondRun = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-fail-reserve", 1_500_000m));
        var afterRecovery = await _getByIdUseCase.ExecuteAsync(studentId, created.Id);

        Assert.Multiple(() =>
        {
            Assert.That(secondRun.AlertsToDispatch, Has.Count.EqualTo(1));
            Assert.That(secondRun.FailedSavedSearches, Is.EqualTo(0));
            Assert.That(afterRecovery.AlertRule.AlertsSentToday, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task EvaluateListingAlerts_WhenFinalizeFailsAfterQuotaCommit_RetryRecoversWithoutDoubleChargingQuota()
    {
        var studentId = Guid.NewGuid();
        var created = await _createUseCase.ExecuteAsync(
            studentId,
            new CreateSavedSearchCommand("ICTU Rooms", new SavedSearchCriteriaDto(MaxPrice: 2_500_000m), AlertEnabled: true));

        _alertLogRepo.FailNextMarkQuotaConsumed = true;

        var firstRun = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-crash-step3", 1_500_000m));
        Assert.Multiple(() =>
        {
            Assert.That(firstRun.AlertsToDispatch, Is.Empty);
            Assert.That(firstRun.FailedSavedSearches, Is.EqualTo(1));
        });

        // Retry recovers the alert and MUST NOT charge quota a second time
        var secondRun = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-crash-step3", 1_500_000m));
        var afterRecovery = await _getByIdUseCase.ExecuteAsync(studentId, created.Id);

        Assert.Multiple(() =>
        {
            Assert.That(secondRun.AlertsToDispatch, Has.Count.EqualTo(1));
            Assert.That(secondRun.FailedSavedSearches, Is.EqualTo(0));
            Assert.That(afterRecovery.AlertRule.AlertsSentToday, Is.EqualTo(1));
            Assert.That(afterRecovery.AlertRule.RemainingAlertsToday, Is.EqualTo(2));
        });

        // Third run is strictly idempotent
        var thirdRun = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-crash-step3", 1_500_000m));
        Assert.That(thirdRun.AlertsToDispatch, Is.Empty);
    }

    [Test]
    public async Task EvaluateListingAlerts_WhenAlertAFailsFinalizeAndAlertBSucceeds_RetryADoesNotDoubleChargeQuota()
    {
        var studentId = Guid.NewGuid();
        var created = await _createUseCase.ExecuteAsync(
            studentId,
            new CreateSavedSearchCommand("Interleaved Alerts", new SavedSearchCriteriaDto(MaxPrice: 2_500_000m), AlertEnabled: true, DailyLimit: 3));

        // 1. Alert A commits quota (1/3) but fails Step 3 finalize
        _alertLogRepo.FailNextMarkQuotaConsumed = true;
        var runA1 = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-A", 1_500_000m));
        Assert.That(runA1.FailedSavedSearches, Is.EqualTo(1));

        // 2. Alert B commits quota (2/3) and succeeds completely
        var runB = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-B", 1_600_000m));
        Assert.That(runB.AlertsToDispatch, Has.Count.EqualTo(1));

        // 3. Alert A retries -> recognizes recordA in ConsumedAlertRecordIdsOnDate, finalizes WITHOUT charging a 3rd quota!
        var runA2 = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-A", 1_500_000m));
        var afterAll = await _getByIdUseCase.ExecuteAsync(studentId, created.Id);

        Assert.Multiple(() =>
        {
            Assert.That(runA2.AlertsToDispatch, Has.Count.EqualTo(1));
            Assert.That(runA2.AlertsToDispatch[0].RoomId, Is.EqualTo("room-A"));
            Assert.That(afterAll.AlertRule.AlertsSentToday, Is.EqualTo(2));
            Assert.That(afterAll.AlertRule.RemainingAlertsToday, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task EvaluateListingAlerts_WhenTwoWorkersRaceToFinalizeSameReservation_OnlyOneEmitsCandidate()
    {
        var studentId = Guid.NewGuid();
        var created = await _createUseCase.ExecuteAsync(
            studentId,
            new CreateSavedSearchCommand("Race Finalize", new SavedSearchCriteriaDto(MaxPrice: 2_500_000m), AlertEnabled: true));

        var room = CreateRoom("room-race-finalize", 1_500_000m);

        // Run two evaluators concurrently against the same room and saved search
        var t1 = Task.Run(() => _evaluateUseCase.ExecuteAsync(room));
        var t2 = Task.Run(() => _evaluateUseCase.ExecuteAsync(room));
        var results = await Task.WhenAll(t1, t2);

        var totalDispatched = results.Sum(r => r.AlertsToDispatch.Count);
        var after = await _getByIdUseCase.ExecuteAsync(studentId, created.Id);

        Assert.Multiple(() =>
        {
            Assert.That(totalDispatched, Is.EqualTo(1));
            Assert.That(after.AlertRule.AlertsSentToday, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task EvaluateListingAlerts_WhenOneSearchExhaustsConcurrencyRetries_ShouldIsolateFailureAndPreserveSiblingAlerts()
    {
        var s1 = await _createUseCase.ExecuteAsync(Guid.NewGuid(), new CreateSavedSearchCommand("S1", new SavedSearchCriteriaDto(MaxPrice: 2_500_000m)));
        var s2 = await _createUseCase.ExecuteAsync(Guid.NewGuid(), new CreateSavedSearchCommand("S2", new SavedSearchCriteriaDto(MaxPrice: 2_500_000m)));
        var s3 = await _createUseCase.ExecuteAsync(Guid.NewGuid(), new CreateSavedSearchCommand("S3", new SavedSearchCriteriaDto(MaxPrice: 2_500_000m)));

        _savedSearchRepo.ForceConcurrencyConflictForId = s2.Id;

        var firstRun = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-conflict", 1_500_000m));

        Assert.Multiple(() =>
        {
            Assert.That(firstRun.EvaluatedSavedSearches, Is.EqualTo(3));
            Assert.That(firstRun.AlertsToDispatch, Has.Count.EqualTo(2));
            Assert.That(firstRun.AlertsToDispatch.Select(a => a.SavedSearchId), Is.EquivalentTo(new[] { s1.Id, s3.Id }));
            Assert.That(firstRun.FailedSavedSearches, Is.EqualTo(1));
        });

        // Once conflict clears, retry recovers S2 without duplicating S1 or S3
        _savedSearchRepo.ForceConcurrencyConflictForId = null;
        var recoveryRun = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-conflict", 1_500_000m));

        Assert.Multiple(() =>
        {
            Assert.That(recoveryRun.AlertsToDispatch, Has.Count.EqualTo(1));
            Assert.That(recoveryRun.AlertsToDispatch[0].SavedSearchId, Is.EqualTo(s2.Id));
            Assert.That(recoveryRun.FailedSavedSearches, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task DeleteSavedSearch_WhenAlertLogCleanupFails_RetrySucceedsAndOrphanCleanupEnforcesOwnership()
    {
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var created = await _createUseCase.ExecuteAsync(
            ownerId,
            new CreateSavedSearchCommand("Cleanup Test", new SavedSearchCriteriaDto(MaxPrice: 2_500_000m)));

        await _evaluateUseCase.ExecuteAsync(CreateRoom("room-cleanup", 1_500_000m));

        // 1. First delete tombstones SavedSearch (fencing off new alerts) then fails during alert log cleanup
        _alertLogRepo.FailNextDeleteBySavedSearch = true;
        Assert.ThrowsAsync<InvalidOperationException>(() => _deleteUseCase.ExecuteAsync(ownerId, created.Id));

        // Tombstoned search is immediately hidden from normal reads and fenced off from alert evaluation
        Assert.ThrowsAsync<SavedSearchNotFoundException>(() => _getByIdUseCase.ExecuteAsync(ownerId, created.Id));
        var evalWhileDeleting = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-during-delete", 1_500_000m));
        Assert.That(evalWhileDeleting.AlertsToDispatch, Is.Empty);

        // 2. Retry succeeds via tombstone lookup and removes both logs and SavedSearch
        await _deleteUseCase.ExecuteAsync(ownerId, created.Id);
        var logsAfterDelete = await _alertLogRepo.GetBySavedSearchIdAsync(created.Id);
        Assert.That(logsAfterDelete, Is.Empty);

        // 3. Orphan recovery scenario: logs remain after SavedSearch was already removed
        await _alertLogRepo.TryReserveAsync(SavedSearchAlertRecord.CreatePending(created.Id, ownerId, "orphan-room", _timeProvider.GetUtcNow()));

        // Non-owner must STILL receive NotFound and cannot delete owner's orphan logs
        Assert.ThrowsAsync<SavedSearchNotFoundException>(() => _deleteUseCase.ExecuteAsync(otherUserId, created.Id));
        Assert.That(await _alertLogRepo.GetBySavedSearchIdAsync(created.Id), Has.Count.EqualTo(1));

        // Owner retry cleans up orphaned logs idempotently
        await _deleteUseCase.ExecuteAsync(ownerId, created.Id);
        Assert.That(await _alertLogRepo.GetBySavedSearchIdAsync(created.Id), Is.Empty);
    }

    [Test]
    public async Task EvaluateListingAlerts_SkipsPausedSearches()
    {
        var studentId = Guid.NewGuid();
        var created = await _createUseCase.ExecuteAsync(
            studentId,
            new CreateSavedSearchCommand("Paused Search", new SavedSearchCriteriaDto(MaxPrice: 2_500_000m), AlertEnabled: true));

        await _updateAlertRuleUseCase.ExecuteAsync(
            studentId,
            created.Id,
            new UpdateSavedSearchAlertRuleCommand(Status: SavedSearchAlertStatus.Paused));

        var result = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-1", 1_500_000m));
        Assert.That(result.AlertsToDispatch, Is.Empty);
    }

    private static Room CreateRoom(string id, decimal price) => new()
    {
        Id = id,
        Title = $"Room {id}",
        Address = "Z115 Road",
        Price = price,
        Area = 20,
        RoomType = "BoardingRoom",
        IsVerified = true,
        Status = Domain.Entities.RoomStatus.Available,
        LandlordId = Guid.NewGuid()
    };

    private sealed class AdjustableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;
        public AdjustableTimeProvider(DateTimeOffset initialUtc) => _utcNow = initialUtc;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class FakeRoomReader : IRoomReader
    {
        private readonly Dictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);
        public void Seed(Room room) => _rooms[room.Id] = room;
        public Task<Room?> GetByIdAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_rooms.TryGetValue(roomId, out var room) ? room : null);
    }

    private sealed class FakeSavedSearchRepository : ISavedSearchRepository
    {
        private readonly object _lock = new();
        private readonly Dictionary<Guid, SavedSearch> _store = [];
        public Guid? ForceConcurrencyConflictForId { get; set; }

        private static SavedSearch Clone(SavedSearch s) => SavedSearch.Rehydrate(
            s.Id,
            s.UserId,
            s.Name,
            s.Criteria,
            s.AlertRule,
            s.CreatedAtUtc,
            s.UpdatedAtUtc,
            s.ConcurrencyToken,
            s.IsDeleting);

        public Task<SavedSearch?> GetByIdAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                return Task.FromResult(_store.TryGetValue(savedSearchId, out var item) && item.UserId == userId && !item.IsDeleting ? Clone(item) : null);
            }
        }

        public Task<SavedSearch?> GetByIdIncludingDeletingAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                return Task.FromResult(_store.TryGetValue(savedSearchId, out var item) && item.UserId == userId ? Clone(item) : null);
            }
        }

        public Task<IReadOnlyList<SavedSearch>> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                return Task.FromResult<IReadOnlyList<SavedSearch>>(_store.Values.Where(s => s.UserId == userId && !s.IsDeleting).Select(Clone).ToList());
            }
        }

        public Task<int> CountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                return Task.FromResult(_store.Values.Count(s => s.UserId == userId && !s.IsDeleting));
            }
        }

        public Task<IReadOnlyList<SavedSearch>> GetActiveAlertSearchesAsync(CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                return Task.FromResult<IReadOnlyList<SavedSearch>>(_store.Values.Where(s => s.IsAlertActive).Select(Clone).ToList());
            }
        }

        public Task<SavedSearch> CreateAsync(SavedSearch savedSearch, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                var persisted = Clone(savedSearch);
                persisted.ConcurrencyToken = Guid.NewGuid().ToString("N");
                _store[persisted.Id] = persisted;
                return Task.FromResult(Clone(persisted));
            }
        }

        public Task<(SavedSearch? SavedSearch, SavedSearchCreateStatus Status)> TryCreateWithQuotaAsync(
            SavedSearch savedSearch,
            int maxQuota,
            CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                var currentCount = _store.Values.Count(s => s.UserId == savedSearch.UserId);
                if (currentCount >= maxQuota)
                {
                    return Task.FromResult<(SavedSearch?, SavedSearchCreateStatus)>((null, SavedSearchCreateStatus.QuotaExceeded));
                }

                var persisted = Clone(savedSearch);
                persisted.ConcurrencyToken = Guid.NewGuid().ToString("N");
                _store[persisted.Id] = persisted;
                return Task.FromResult<(SavedSearch?, SavedSearchCreateStatus)>((Clone(persisted), SavedSearchCreateStatus.Created));
            }
        }

        public Task<SavedSearch> UpdateAsync(SavedSearch savedSearch, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                if (ForceConcurrencyConflictForId == savedSearch.Id)
                {
                    throw new ConcurrencyConflictException($"Simulated ETag conflict for {savedSearch.Id:D}.");
                }

                var persisted = Clone(savedSearch);
                persisted.ConcurrencyToken = Guid.NewGuid().ToString("N");
                _store[persisted.Id] = persisted;
                return Task.FromResult(Clone(persisted));
            }
        }

        public Task<bool> DeleteAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                if (_store.TryGetValue(savedSearchId, out var item) && item.UserId == userId)
                {
                    _store.Remove(savedSearchId);
                    return Task.FromResult(true);
                }
                return Task.FromResult(false);
            }
        }
    }

    private sealed class FakeSavedSearchAlertLogRepository : ISavedSearchAlertLogRepository
    {
        private readonly object _lock = new();
        private readonly Dictionary<string, SavedSearchAlertRecord> _records = new(StringComparer.Ordinal);
        public bool FailNextReserve { get; set; }
        public bool FailNextMarkQuotaConsumed { get; set; }
        public bool FailNextDeleteBySavedSearch { get; set; }

        private static SavedSearchAlertRecord Clone(SavedSearchAlertRecord r) => SavedSearchAlertRecord.Rehydrate(
            r.Id,
            r.SavedSearchId,
            r.UserId,
            r.RoomId,
            r.BusinessDate,
            r.MatchedAtUtc,
            r.DispatchStatus,
            r.DispatchedAtUtc,
            r.FailureReason,
            r.QuotaConsumed,
            r.ConcurrencyToken);

        public Task<bool> ExistsAsync(Guid savedSearchId, string roomId, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                var id = SavedSearchAlertRecord.BuildId(savedSearchId, roomId);
                return Task.FromResult(_records.ContainsKey(id));
            }
        }

        public Task<SavedSearchAlertRecord?> GetByIdAsync(Guid savedSearchId, string roomId, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                var id = SavedSearchAlertRecord.BuildId(savedSearchId, roomId);
                return Task.FromResult(_records.TryGetValue(id, out var record) ? Clone(record) : null);
            }
        }

        public Task<bool> TryCreatePendingAsync(SavedSearchAlertRecord record, CancellationToken cancellationToken = default) =>
            TryReserveAsync(record, cancellationToken);

        public Task<bool> TryReserveAsync(SavedSearchAlertRecord record, CancellationToken cancellationToken = default)
        {
            if (FailNextReserve)
            {
                FailNextReserve = false;
                throw new InvalidOperationException("Simulated alert log write failure.");
            }

            lock (_lock)
            {
                if (_records.ContainsKey(record.Id))
                {
                    return Task.FromResult(false);
                }

                var stored = Clone(record);
                stored.ConcurrencyToken = Guid.NewGuid().ToString("N");
                record.ConcurrencyToken = stored.ConcurrencyToken;
                _records[stored.Id] = stored;
                return Task.FromResult(true);
            }
        }

        public Task<bool> TryMarkQuotaConsumedAsync(SavedSearchAlertRecord record, CancellationToken cancellationToken = default)
        {
            if (FailNextMarkQuotaConsumed)
            {
                FailNextMarkQuotaConsumed = false;
                throw new InvalidOperationException("Simulated finalize failure.");
            }

            lock (_lock)
            {
                if (!_records.TryGetValue(record.Id, out var existing) ||
                    existing.QuotaConsumed ||
                    !string.Equals(existing.ConcurrencyToken, record.ConcurrencyToken, StringComparison.Ordinal))
                {
                    return Task.FromResult(false);
                }

                var updated = Clone(existing);
                updated.MarkQuotaConsumed();
                updated.ConcurrencyToken = Guid.NewGuid().ToString("N");
                _records[updated.Id] = updated;

                record.MarkQuotaConsumed();
                record.ConcurrencyToken = updated.ConcurrencyToken;
                return Task.FromResult(true);
            }
        }

        public Task DeleteRecordAsync(Guid savedSearchId, string alertRecordId, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                _records.Remove(alertRecordId);
                return Task.CompletedTask;
            }
        }

        public Task<IReadOnlyList<SavedSearchAlertRecord>> GetBySavedSearchIdAsync(Guid savedSearchId, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                return Task.FromResult<IReadOnlyList<SavedSearchAlertRecord>>(
                    _records.Values.Where(r => r.SavedSearchId == savedSearchId).Select(Clone).ToList());
            }
        }

        public Task UpdateStatusAsync(SavedSearchAlertRecord record, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                if (_records.ContainsKey(record.Id))
                {
                    var updated = Clone(record);
                    updated.ConcurrencyToken = Guid.NewGuid().ToString("N");
                    _records[record.Id] = updated;
                    record.ConcurrencyToken = updated.ConcurrencyToken;
                }
                return Task.CompletedTask;
            }
        }

        public Task DeleteBySavedSearchIdAsync(Guid savedSearchId, CancellationToken cancellationToken = default)
        {
            if (FailNextDeleteBySavedSearch)
            {
                FailNextDeleteBySavedSearch = false;
                throw new InvalidOperationException("Simulated delete alert logs failure.");
            }

            lock (_lock)
            {
                foreach (var key in _records.Where(kv => kv.Value.SavedSearchId == savedSearchId).Select(kv => kv.Key).ToList())
                {
                    _records.Remove(key);
                }
                return Task.CompletedTask;
            }
        }
    }
}
