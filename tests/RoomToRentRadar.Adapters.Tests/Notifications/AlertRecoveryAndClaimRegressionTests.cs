using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Inbound.Background;
using RoomToRentRadar.Adapters.Outbound.Notifications;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Tests.Notifications;

[TestFixture]
public class AlertRecoveryAndClaimRegressionTests
{
    private static readonly DateTimeOffset FixedNowUtc = new(2026, 12, 6, 15, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task TryClaimForDispatchAsync_ConcurrentWorkersAndActiveLease_ShouldAllowOnlyOneWorker()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var repo = new CosmosSavedSearchAlertLogRepository(dbContext);

        var savedSearchId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var record = SavedSearchAlertRecord.CreatePending(savedSearchId, userId, "room-concurrent", FixedNowUtc);
        var reserved = await repo.TryReserveAsync(record);
        Assert.That(reserved, Is.True);

        var staleBefore = FixedNowUtc.AddMinutes(-5);

        // Two workers race concurrently to claim the exact same Pending record.
        var worker1 = repo.TryClaimForDispatchAsync(record, FixedNowUtc, staleBefore, includeSimulated: false);
        var worker2 = repo.TryClaimForDispatchAsync(record, FixedNowUtc, staleBefore, includeSimulated: false);
        var results = await Task.WhenAll(worker1, worker2);

        Assert.That(results.Count(x => x), Is.EqualTo(1), "Exactly one concurrent worker should win the initial claim.");

        // A second worker reads the freshly claimed Dispatching record (with its NEW ETag) while lease is still active.
        var freshWhileActive = await repo.GetByIdAsync(savedSearchId, "room-concurrent");
        Assert.That(freshWhileActive, Is.Not.Null);
        Assert.That(freshWhileActive!.DispatchStatus, Is.EqualTo(AlertDispatchStatus.Dispatching));

        var claimDuringActiveLease = await repo.TryClaimForDispatchAsync(
            freshWhileActive,
            claimedAtUtc: FixedNowUtc.AddMinutes(1),
            staleClaimBeforeUtc: FixedNowUtc.AddMinutes(-4), // 1 min elapsed < 5 min lease
            includeSimulated: false);

        Assert.That(claimDuringActiveLease, Is.False, "Second worker must not claim an actively leased Dispatching record even with fresh ETag.");

        // Once the 5-minute lease expires, a recovery worker CAN reclaim it.
        var claimAfterLeaseExpired = await repo.TryClaimForDispatchAsync(
            freshWhileActive,
            claimedAtUtc: FixedNowUtc.AddMinutes(6),
            staleClaimBeforeUtc: FixedNowUtc.AddMinutes(1), // claimed at T+0 < T+1
            includeSimulated: false);

        Assert.That(claimAfterLeaseExpired, Is.True, "Worker should be able to reclaim after lease expires.");
    }

    [Test]
    public async Task BackgroundWorker_WhenRoomOutsideLookback_ShouldStillRecoverPendingAlertsIndependently()
    {
        var dispatchStub = new StubDispatchUseCase(recoveredCount: 2);
        var services = new ServiceCollection();
        services.AddScoped<IRecentDisplayableRoomsReader>(_ => new EmptyRecentRoomsReader());
        services.AddScoped<IDispatchListingAlertsUseCase>(_ => dispatchStub);

        using var provider = services.BuildServiceProvider();
        var worker = new ListingAlertBackgroundService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new PushNotificationsOptions
            {
                BackgroundWorkerEnabled = true,
                PollIntervalMinutes = 5,
                LookbackMinutes = 15
            }),
            NullLogger<ListingAlertBackgroundService>.Instance,
            new FixedTimeProvider(FixedNowUtc));

        var dispatched = await worker.RunSingleCycleAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(dispatchStub.RecoverCalls, Is.EqualTo(1));
            Assert.That(dispatched, Is.EqualTo(2));
        });
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class EmptyRecentRoomsReader : IRecentDisplayableRoomsReader
    {
        public Task<IReadOnlyList<Room>> GetDisplayableUpdatedSinceAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>([]);
    }

    private sealed class StubDispatchUseCase(int recoveredCount) : IDispatchListingAlertsUseCase
    {
        public int RecoverCalls { get; private set; }

        public Task<DispatchListingAlertsResultDto> ExecuteAsync(Room room, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DispatchListingAlertsResultDto(room.Id, 0, 0, 0, 0, 0, 0));

        public Task<DispatchListingAlertsResultDto> ExecuteByRoomIdAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DispatchListingAlertsResultDto(roomId, 0, 0, 0, 0, 0, 0));

        public Task<int> RecoverPendingAlertsAsync(int maxBatchSize = 50, CancellationToken cancellationToken = default)
        {
            RecoverCalls++;
            return Task.FromResult(recoveredCount);
        }
    }
}
