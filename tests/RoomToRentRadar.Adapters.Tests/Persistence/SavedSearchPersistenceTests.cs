using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public class SavedSearchPersistenceTests
{
    private CosmosDbContext _dbContext = null!;
    private CosmosSavedSearchRepository _savedSearchRepository = null!;
    private CosmosSavedSearchAlertLogRepository _alertLogRepository = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = CosmosDbContext.CreateInMemory();
        _savedSearchRepository = new CosmosSavedSearchRepository(_dbContext);
        _alertLogRepository = new CosmosSavedSearchAlertLogRepository(_dbContext);
    }

    [TearDown]
    public void TearDown()
    {
        _dbContext.Dispose();
    }

    [Test]
    public async Task TryCreateWithQuotaAsync_WhenConcurrentCreatesExceedMaxQuota_ShouldAtomicallyEnforceLimit()
    {
        var userId = Guid.NewGuid();
        const int maxQuota = 5;
        const int concurrentAttempts = 15;

        var tasks = Enumerable.Range(0, concurrentAttempts).Select(i => Task.Run(async () =>
        {
            var search = SavedSearch.Create(
                userId,
                $"Concurrent Search {i}",
                SavedSearchCriteria.Create(maxPrice: 2_000_000m + i),
                alertEnabled: true);

            return await _savedSearchRepository.TryCreateWithQuotaAsync(search, maxQuota);
        }));

        var results = await Task.WhenAll(tasks);
        var created = results.Where(r => r.Status == SavedSearchCreateStatus.Created).ToList();
        var rejected = results.Where(r => r.Status == SavedSearchCreateStatus.QuotaExceeded).ToList();

        var storedByUser = await _savedSearchRepository.GetByUserIdAsync(userId);
        var activeSearches = await _savedSearchRepository.GetActiveAlertSearchesAsync();

        Assert.Multiple(() =>
        {
            Assert.That(created, Has.Count.EqualTo(maxQuota));
            Assert.That(rejected, Has.Count.EqualTo(concurrentAttempts - maxQuota));
            Assert.That(storedByUser, Has.Count.EqualTo(maxQuota));
            Assert.That(activeSearches, Has.Count.EqualTo(maxQuota));
        });

        // Deleting one frees exactly one quota slot
        var deleted = await _savedSearchRepository.DeleteAsync(userId, storedByUser[0].Id);
        Assert.That(deleted, Is.True);

        var replacement = SavedSearch.Create(userId, "Replacement", SavedSearchCriteria.Create(maxPrice: 1_900_000m));
        var (savedReplacement, status) = await _savedSearchRepository.TryCreateWithQuotaAsync(replacement, maxQuota);
        var finalCount = await _savedSearchRepository.CountByUserIdAsync(userId);
        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(SavedSearchCreateStatus.Created));
            Assert.That(savedReplacement, Is.Not.Null);
            Assert.That(finalCount, Is.EqualTo(maxQuota));
        });
    }

    [Test]
    public async Task UpdateAsync_WhenETagIsStale_ShouldThrowConcurrencyConflictException()
    {
        var userId = Guid.NewGuid();
        var search = SavedSearch.Create(userId, "Original", SavedSearchCriteria.Create(maxPrice: 2_000_000m));
        var (created, _) = await _savedSearchRepository.TryCreateWithQuotaAsync(search, 20);

        var copyA = await _savedSearchRepository.GetByIdAsync(userId, created!.Id);
        var copyB = await _savedSearchRepository.GetByIdAsync(userId, created.Id);

        copyA!.ConsumeAlertQuota(DateTimeOffset.UtcNow, "rec-1");
        await _savedSearchRepository.UpdateAsync(copyA);

        copyB!.ConsumeAlertQuota(DateTimeOffset.UtcNow, "rec-2");
        Assert.ThrowsAsync<ConcurrencyConflictException>(() => _savedSearchRepository.UpdateAsync(copyB));
    }

    [Test]
    public async Task AlertLogRepository_ReserveMarkConsumedAndDelete_ShouldMaintainConsistency()
    {
        var savedSearchId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var nowUtc = DateTimeOffset.UtcNow;

        var record = SavedSearchAlertRecord.CreateReserved(savedSearchId, userId, "Room-01", nowUtc);
        var reservedFirst = await _alertLogRepository.TryReserveAsync(record);
        var reservedSecond = await _alertLogRepository.TryReserveAsync(record);

        Assert.Multiple(() =>
        {
            Assert.That(reservedFirst, Is.True);
            Assert.That(reservedSecond, Is.False);
        });

        var loadedBeforeCommit = await _alertLogRepository.GetByIdAsync(savedSearchId, "room-01");
        Assert.That(loadedBeforeCommit, Is.Not.Null);
        Assert.That(loadedBeforeCommit!.QuotaConsumed, Is.False);

        await _alertLogRepository.MarkQuotaConsumedAsync(loadedBeforeCommit);

        var loadedAfterCommit = await _alertLogRepository.GetByIdAsync(savedSearchId, "ROOM-01");
        Assert.That(loadedAfterCommit!.QuotaConsumed, Is.True);

        await _alertLogRepository.DeleteRecordAsync(savedSearchId, loadedAfterCommit.Id);
        Assert.That(await _alertLogRepository.GetByIdAsync(savedSearchId, "room-01"), Is.Null);
    }
}
