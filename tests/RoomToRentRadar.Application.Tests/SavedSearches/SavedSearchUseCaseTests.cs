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
    public async Task CreateSavedSearch_WhenQuotaReached_ShouldThrowQuotaExceededException()
    {
        var userId = Guid.NewGuid();
        for (var i = 0; i < SavedSearch.MaxSavedSearchesPerUser; i++)
        {
            await _createUseCase.ExecuteAsync(
                userId,
                new CreateSavedSearchCommand($"Search {i}", new SavedSearchCriteriaDto(MaxPrice: 2_000_000m + i)));
        }

        Assert.ThrowsAsync<SavedSearchQuotaExceededException>(() =>
            _createUseCase.ExecuteAsync(
                userId,
                new CreateSavedSearchCommand("Overflow", new SavedSearchCriteriaDto(MaxPrice: 1_500_000m))));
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

        // 1. Evaluate room-1 twice -> only 1 alert generated (dedup)
        var room1 = CreateRoom("room-1", 1_500_000m);
        var eval1A = await _evaluateUseCase.ExecuteAsync(room1);
        var eval1B = await _evaluateUseCase.ExecuteAsync(room1);

        Assert.Multiple(() =>
        {
            Assert.That(eval1A.AlertsToDispatch, Has.Count.EqualTo(1));
            Assert.That(eval1A.AlertsToDispatch[0].RemainingAlertsToday, Is.EqualTo(2));
            Assert.That(eval1B.AlertsToDispatch, Is.Empty);
        });

        // 2. Evaluate room-2 and room-3 -> reaches daily limit of 3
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

        // 3. Advance to next Vietnam business day -> room-4 now triggers an alert!
        _timeProvider.Advance(TimeSpan.FromHours(24));
        var eval4NextDay = await _evaluateUseCase.ExecuteAsync(CreateRoom("room-4", 1_800_000m));
        Assert.That(eval4NextDay.AlertsToDispatch, Has.Count.EqualTo(1));

        var list = await _getMyUseCase.ExecuteAsync(studentId);
        Assert.That(list.Items.Single(x => x.Id == created.Id).AlertRule.AlertsSentToday, Is.EqualTo(1));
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
        private readonly Dictionary<Guid, SavedSearch> _store = [];

        public Task<SavedSearch?> GetByIdAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_store.TryGetValue(savedSearchId, out var item) && item.UserId == userId ? item : null);

        public Task<IReadOnlyList<SavedSearch>> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SavedSearch>>(_store.Values.Where(s => s.UserId == userId).ToList());

        public Task<int> CountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_store.Values.Count(s => s.UserId == userId));

        public Task<IReadOnlyList<SavedSearch>> GetActiveAlertSearchesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SavedSearch>>(_store.Values.Where(s => s.IsAlertActive).ToList());

        public Task<SavedSearch> CreateAsync(SavedSearch savedSearch, CancellationToken cancellationToken = default)
        {
            savedSearch.ConcurrencyToken = Guid.NewGuid().ToString("N");
            _store[savedSearch.Id] = savedSearch;
            return Task.FromResult(savedSearch);
        }

        public Task<SavedSearch> UpdateAsync(SavedSearch savedSearch, CancellationToken cancellationToken = default)
        {
            savedSearch.ConcurrencyToken = Guid.NewGuid().ToString("N");
            _store[savedSearch.Id] = savedSearch;
            return Task.FromResult(savedSearch);
        }

        public Task<bool> DeleteAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken = default)
        {
            if (_store.TryGetValue(savedSearchId, out var item) && item.UserId == userId)
            {
                _store.Remove(savedSearchId);
                return Task.FromResult(true);
            }
            return Task.FromResult(false);
        }
    }

    private sealed class FakeSavedSearchAlertLogRepository : ISavedSearchAlertLogRepository
    {
        private readonly Dictionary<string, SavedSearchAlertRecord> _records = new(StringComparer.Ordinal);

        public Task<bool> ExistsAsync(Guid savedSearchId, string roomId, CancellationToken cancellationToken = default)
        {
            var id = SavedSearchAlertRecord.BuildId(savedSearchId, roomId);
            return Task.FromResult(_records.ContainsKey(id));
        }

        public Task<bool> TryCreatePendingAsync(SavedSearchAlertRecord record, CancellationToken cancellationToken = default)
        {
            if (_records.ContainsKey(record.Id))
            {
                return Task.FromResult(false);
            }

            _records[record.Id] = record;
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<SavedSearchAlertRecord>> GetBySavedSearchIdAsync(Guid savedSearchId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SavedSearchAlertRecord>>(_records.Values.Where(r => r.SavedSearchId == savedSearchId).ToList());

        public Task UpdateStatusAsync(SavedSearchAlertRecord record, CancellationToken cancellationToken = default)
        {
            _records[record.Id] = record;
            return Task.CompletedTask;
        }

        public Task DeleteBySavedSearchIdAsync(Guid savedSearchId, CancellationToken cancellationToken = default)
        {
            foreach (var key in _records.Where(kv => kv.Value.SavedSearchId == savedSearchId).Select(kv => kv.Key).ToList())
            {
                _records.Remove(key);
            }
            return Task.CompletedTask;
        }
    }
}
