using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Inbound.Background;
using RoomToRentRadar.Adapters.Outbound.Notifications;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Notifications;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Tests.Notifications;

[TestFixture]
public class AlertRecoveryAndClaimRegressionTests
{
    [TestCase(null)]
    [TestCase(-1L)]
    public async Task ClaimAndUpsertAsync_WhenOwnershipVersionMissingOrNegative_RejectsWithoutChangingLease(long? version)
    {
        using var context = CosmosDbContext.CreateInMemory();
        var repository = new CosmosPushDeviceRepository(context);
        var userId = Guid.NewGuid();
        var registration = PushDeviceRegistration.Create(userId, "unversioned-token", PushPlatform.Android, "Pixel", FixedNowUtc);
        Assert.ThrowsAsync<RoomToRentRadar.Domain.Exceptions.InvalidPushDeviceException>(
            () => repository.ClaimAndUpsertAsync(registration, version));
        Assert.That(await repository.GetTokenOwnershipVersionAsync(registration.Token), Is.Zero);
        Assert.That(await repository.GetByUserIdAsync(userId), Is.Empty);
    }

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

    [Test]
    public async Task RegisterPushDevice_WhenSecondUserRegistersSameToken_ShouldDeactivateFirstUsersDevice()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var deviceRepo = new CosmosPushDeviceRepository(dbContext);
        var time = new MutableTimeProvider(FixedNowUtc);
        var registerUseCase = new RegisterPushDeviceUseCase(deviceRepo, time);

        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        const string sharedToken = "shared-device-fcm-token-001";

        // User A registers the phone
        await registerUseCase.ExecuteAsync(userA, new RegisterPushDeviceCommand(sharedToken, PushPlatform.Android, "Pixel 8", await deviceRepo.GetTokenOwnershipVersionAsync(sharedToken)));
        var activeA_Before = await deviceRepo.GetByUserIdAsync(userA, activeOnly: true);
        Assert.That(activeA_Before, Has.Count.EqualTo(1));

        // User B signs in on the same phone and registers the same FCM token (even if User A never logged out cleanly)
        time.UtcNow = FixedNowUtc.AddMinutes(10);
        await registerUseCase.ExecuteAsync(userB, new RegisterPushDeviceCommand(sharedToken, PushPlatform.Android, "Pixel 8", await deviceRepo.GetTokenOwnershipVersionAsync(sharedToken)));

        var activeA_After = await deviceRepo.GetByUserIdAsync(userA, activeOnly: true);
        var activeB_After = await deviceRepo.GetByUserIdAsync(userB, activeOnly: true);

        Assert.Multiple(() =>
        {
            Assert.That(activeA_After, Is.Empty, "Previous account must be deactivated so it cannot leak notifications to User B's phone.");
            Assert.That(activeB_After, Has.Count.EqualTo(1));
            Assert.That(activeB_After[0].Token, Is.EqualTo(sharedToken));
        });
    }

    [Test]
    public async Task BackgroundWorker_AfterExtendedDowntime_ShouldScanFromDurableCheckpointAndCatchMissedRooms()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var checkpointRepo = new CosmosListingAlertCheckpointRepository(dbContext);
        var time = new MutableTimeProvider(FixedNowUtc);
        var capturingReader = new CapturingRecentRoomsReader();
        var dispatchStub = new StubDispatchUseCase(recoveredCount: 0);

        var services = new ServiceCollection();
        services.AddScoped<IRecentDisplayableRoomsReader>(_ => capturingReader);
        services.AddScoped<IDispatchListingAlertsUseCase>(_ => dispatchStub);
        services.AddSingleton<IListingAlertCheckpointRepository>(checkpointRepo);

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
            time);

        // Cycle 1 at T+0 saves durable checkpoint at T+0
        await worker.RunSingleCycleAsync(CancellationToken.None);
        var savedAfterCycle1 = await checkpointRepo.GetLastScanUtcAsync();
        Assert.That(savedAfterCycle1, Is.EqualTo(FixedNowUtc));

        // Simulate 2 hours of server downtime (> 15-min lookback window)
        time.UtcNow = FixedNowUtc.AddHours(2);
        await worker.RunSingleCycleAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(capturingReader.RequestedSinceTimestamps, Has.Count.EqualTo(2));
            // Cycle 2 MUST scan from T+0 - 1 min (not T+2h - 15 min) so rooms published during downtime are caught!
            Assert.That(capturingReader.RequestedSinceTimestamps[1], Is.EqualTo(FixedNowUtc.AddMinutes(-1)));
            Assert.That(checkpointRepo.GetLastScanUtcAsync().Result, Is.EqualTo(FixedNowUtc.AddHours(2)));
        });
    }

    [Test]
    public async Task BackgroundWorker_WhenEvaluationFailsWithoutThrowing_ShouldNotAdvanceCheckpoint()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var checkpointRepo = new CosmosListingAlertCheckpointRepository(dbContext);
        await checkpointRepo.SaveLastScanUtcAsync(FixedNowUtc);

        var time = new MutableTimeProvider(FixedNowUtc.AddMinutes(10));
        var room = new Room
        {
            Id = "room-eval-fail",
            Title = "Room",
            Price = 1_500_000m,
            Area = 20,
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true,
            CreatedAt = FixedNowUtc.AddMinutes(2).UtcDateTime,
            LastUpdatedDate = FixedNowUtc.AddMinutes(2).UtcDateTime
        };

        var services = new ServiceCollection();
        services.AddScoped<IRecentDisplayableRoomsReader>(_ => new SingleRoomReader(room));
        services.AddScoped<IDispatchListingAlertsUseCase>(_ => new EvaluationFailedDispatchUseCase());
        services.AddSingleton<IListingAlertCheckpointRepository>(checkpointRepo);

        using var provider = services.BuildServiceProvider();
        var worker = new ListingAlertBackgroundService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new PushNotificationsOptions { BackgroundWorkerEnabled = true }),
            NullLogger<ListingAlertBackgroundService>.Instance,
            time);

        await worker.RunSingleCycleAsync(CancellationToken.None);

        var checkpointAfter = await checkpointRepo.GetLastScanUtcAsync();
        Assert.That(checkpointAfter, Is.EqualTo(FixedNowUtc), "Checkpoint must NOT advance when EvaluationFailedCount > 0.");
    }

    [Test]
    public async Task BackgroundWorker_WhenCheckpointOlderThanMaxLag_ShouldClampSinceUtcToMaxCheckpointLagHours()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var checkpointRepo = new CosmosListingAlertCheckpointRepository(dbContext);
        await checkpointRepo.SaveLastScanUtcAsync(FixedNowUtc.AddDays(-5)); // 5 days old > 24h max lag

        var capturingReader = new CapturingRecentRoomsReader();
        var services = new ServiceCollection();
        services.AddScoped<IRecentDisplayableRoomsReader>(_ => capturingReader);
        services.AddScoped<IDispatchListingAlertsUseCase>(_ => new StubDispatchUseCase(0));
        services.AddSingleton<IListingAlertCheckpointRepository>(checkpointRepo);

        using var provider = services.BuildServiceProvider();
        var worker = new ListingAlertBackgroundService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new PushNotificationsOptions
            {
                BackgroundWorkerEnabled = true,
                MaxCheckpointLagHours = 24
            }),
            NullLogger<ListingAlertBackgroundService>.Instance,
            new FixedTimeProvider(FixedNowUtc));

        await worker.RunSingleCycleAsync(CancellationToken.None);

        Assert.That(capturingReader.RequestedSinceTimestamps, Has.Count.EqualTo(1));
        Assert.That(capturingReader.RequestedSinceTimestamps[0], Is.EqualTo(FixedNowUtc.AddHours(-24)));
    }

    [Test]
    public async Task CosmosPushDeviceRepository_WhenTwoAccountsConcurrentlyRegisterSameToken_ShouldLeaveExactlyOneActiveOwner()
    {
        using var dbContext = CosmosDbContext.CreateInMemory();
        var repo = new CosmosPushDeviceRepository(dbContext);
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        const string sharedToken = "fcm-shared-device-token-atomic-test";

        var tasks = Enumerable.Range(0, 20).Select(i => Task.Run(async () =>
        {
            var userId = i % 2 == 0 ? userA : userB;
            var reg = PushDeviceRegistration.Create(
                userId,
                sharedToken,
                PushPlatform.Android,
                $"Device-{i}",
                FixedNowUtc.AddMilliseconds(i));
            try
            {
                await repo.ClaimAndUpsertAsync(reg, await repo.GetTokenOwnershipVersionAsync(sharedToken));
            }
            catch (RoomToRentRadar.Application.Exceptions.ConcurrencyConflictException)
            {
                // A competing registration changed the version after this request read it.
            }
        }));

        await Task.WhenAll(tasks);

        var activeForA = await repo.GetByUserIdAsync(userA, activeOnly: true);
        var activeForB = await repo.GetByUserIdAsync(userB, activeOnly: true);

        Assert.That(activeForA.Count + activeForB.Count, Is.EqualTo(1),
            "Exactly one account must be the active owner of the physical device token.");
    }

    [Test]
    public async Task ClaimAndUpsertAsync_WhenRequestBPremptsPausedRequestABeforeDeactivateOthers_PreservesWinnerBActiveRegistration()
    {
        using var innerContext = CosmosDbContext.CreateInMemory();
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        const string sharedToken = "fcm-interleaved-race-token-001";
        var userAPartition = userA.ToString("D");

        var requestAPausedBeforeDeactivateOthers = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRequestA = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestAPausedOnce = 0;

        var interceptingPushDevices = new InterceptingPushDeviceContainer(
            innerContext.PushDevices,
            onBeforeQueryAsync: async query =>
            {
                if (query.Definition.GetQueryParameters()
                        .Any(p => p.Name == "@activeUserId" && string.Equals(p.Value?.ToString(), userAPartition, StringComparison.Ordinal)) &&
                    Interlocked.Exchange(ref requestAPausedOnce, 1) == 0)
                {
                    requestAPausedBeforeDeactivateOthers.TrySetResult();
                    await releaseRequestA.Task;
                }
            });

        var repo = new CosmosPushDeviceRepository(new PushDeviceInterceptingCosmosDbContext(innerContext, interceptingPushDevices));

        // 1. Request A claims the lease, then pauses immediately before DeactivateOtherUsersOlderThanVersionAsync.
        var regA = PushDeviceRegistration.Create(userA, sharedToken, PushPlatform.Android, "Phone-A", FixedNowUtc);
        var taskA = repo.ClaimAndUpsertAsync(regA, 0L);

        await requestAPausedBeforeDeactivateOthers.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // 2. While A is paused, Request B claims the lease (v2) and writes B's active registration to completion.
        var regB = PushDeviceRegistration.Create(userB, sharedToken, PushPlatform.Android, "Phone-B", FixedNowUtc.AddSeconds(1));
        var savedB = await repo.ClaimAndUpsertAsync(regB, 1L);
        Assert.That(savedB.IsActive, Is.True);

        // 3. Release Request A so it runs DeactivateOtherUsersOlderThanVersionAsync + its own lease check.
        releaseRequestA.TrySetResult();
        var savedA = await taskA.WaitAsync(TimeSpan.FromSeconds(5));

        var activeForA = await repo.GetByUserIdAsync(userA, activeOnly: true);
        var activeForB = await repo.GetByUserIdAsync(userB, activeOnly: true);
        var rawDocB = await repo.GetByTokenAsync(userB, sharedToken);

        Assert.Multiple(() =>
        {
            Assert.That(savedA.IsActive, Is.False, "Losing stale request A must not remain active.");
            Assert.That(activeForA, Is.Empty, "Account A must have no active registration for the shared token.");
            Assert.That(activeForB, Has.Count.EqualTo(1), "Winning account B must retain its active registration.");
            Assert.That(activeForB[0].Token, Is.EqualTo(sharedToken));
            Assert.That(rawDocB, Is.Not.Null);
            Assert.That(rawDocB!.IsActive, Is.True, "Account B's user-partition document itself must remain IsActive = true.");
        });
    }

    [Test]
    public async Task ClaimAndUpsertAsync_WhenStaleRequestPreReadsPreviousOwnersDocBeforeWinnerReclaims_RejectsStaleDeactivationViaVersionAndEtag()
    {
        using var innerContext = CosmosDbContext.CreateInMemory();
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        const string sharedToken = "fcm-interleaved-etag-token-002";
        var userBDocId = PushDeviceRegistration.BuildId(userB, sharedToken);
        var userBPartition = userB.ToString("D");

        var repoInitial = new CosmosPushDeviceRepository(innerContext);
        // 0. User B initially owns the token at version 1.
        await repoInitial.ClaimAndUpsertAsync(
            PushDeviceRegistration.Create(userB, sharedToken, PushPlatform.Android, "Phone-B-v1", FixedNowUtc), 0L);

        var requestAPausedBeforeReplaceB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRequestA = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pausedOnce = 0;

        var interceptingPushDevices = new InterceptingPushDeviceContainer(
            innerContext.PushDevices,
            onBeforeReplaceAsync: async (item, id, pk) =>
            {
                // Pause Request A right before it attempts to replace B's v1 user doc with IsActive = false.
                if (string.Equals(id, userBDocId, StringComparison.Ordinal) &&
                    string.Equals(pk, userBPartition, StringComparison.Ordinal) &&
                    !item.IsActive &&
                    Interlocked.Exchange(ref pausedOnce, 1) == 0)
                {
                    requestAPausedBeforeReplaceB.TrySetResult();
                    await releaseRequestA.Task;
                }
            });

        var repo = new CosmosPushDeviceRepository(new PushDeviceInterceptingCosmosDbContext(innerContext, interceptingPushDevices));

        // 1. Request A claims lease (v2, previousOwner = B), reads B's v1 user doc, and pauses right before ReplaceItemAsync.
        var taskA = repo.ClaimAndUpsertAsync(
            PushDeviceRegistration.Create(userA, sharedToken, PushPlatform.Android, "Phone-A-v2", FixedNowUtc.AddSeconds(1)), 1L);

        await requestAPausedBeforeReplaceB.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // 2. While A is paused with B's stale v1 ETag, User B re-claims lease (v3) and upgrades B's user doc to v3.
        var savedB = await repo.ClaimAndUpsertAsync(
            PushDeviceRegistration.Create(userB, sharedToken, PushPlatform.Android, "Phone-B-v3", FixedNowUtc.AddSeconds(2)), 2L);
        Assert.That(savedB.IsActive, Is.True);

        // 3. Release A: A's ReplaceItemAsync hits 412 PreconditionFailed, re-reads B's v3 doc (3 >= 2), and aborts deactivating B.
        releaseRequestA.TrySetResult();
        var savedA = await taskA.WaitAsync(TimeSpan.FromSeconds(5));

        var activeForA = await repo.GetByUserIdAsync(userA, activeOnly: true);
        var activeForB = await repo.GetByUserIdAsync(userB, activeOnly: true);
        var rawDocB = await repo.GetByTokenAsync(userB, sharedToken);

        Assert.Multiple(() =>
        {
            Assert.That(savedA.IsActive, Is.False);
            Assert.That(activeForA, Is.Empty);
            Assert.That(activeForB, Has.Count.EqualTo(1));
            Assert.That(rawDocB, Is.Not.Null);
            Assert.That(rawDocB!.IsActive, Is.True);
            Assert.That(rawDocB.DeviceName, Is.EqualTo("Phone-B-v3"));
        });
    }

    [Test]
    public async Task ClaimAndUpsertAsync_WhenPausedPostResumesAfterUnregister_RejectsStaleVersionAndAllowsFreshLoginWithNewVersion()
    {
        using var innerContext = CosmosDbContext.CreateInMemory();
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        const string token = "fcm-stale-post-after-delete-token";

        var postPausedBeforeLeaseWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStalePost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pausedOnce = 0;

        var interceptingPushDevices = new InterceptingPushDeviceContainer(
            innerContext.PushDevices,
            onBeforeCreateAsync: async (item, _) =>
            {
                // Pause the stale POST right before it writes the active token-owner lease document.
                if (item.IsActive &&
                    !string.IsNullOrEmpty(item.OwnerUserId) &&
                    string.Equals(item.OwnerUserId, userA.ToString("D"), StringComparison.Ordinal) &&
                    Interlocked.Exchange(ref pausedOnce, 1) == 0)
                {
                    postPausedBeforeLeaseWrite.TrySetResult();
                    await releaseStalePost.Task;
                }
            });

        var repo = new CosmosPushDeviceRepository(new PushDeviceInterceptingCosmosDbContext(innerContext, interceptingPushDevices));

        // 1. Client fetches current ownership version before sending POST (0 for new token).
        var versionBeforeLogout = await repo.GetTokenOwnershipVersionAsync(token);
        Assert.That(versionBeforeLogout, Is.EqualTo(0L));

        // 2. Start POST with expectedOwnershipVersion = 0 and pause it before backend writes the lease.
        var staleReg = PushDeviceRegistration.Create(userA, token, PushPlatform.Android, "Pixel-A", FixedNowUtc);
        var stalePostTask = repo.ClaimAndUpsertAsync(staleReg, expectedOwnershipVersion: versionBeforeLogout);

        await postPausedBeforeLeaseWrite.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // 3. Logout / DELETE runs while stale POST is still paused in flight -> increments ownership version.
        await repo.DeactivateByTokenAsync(userA, token, FixedNowUtc.AddSeconds(1));
        var versionAfterLogout = await repo.GetTokenOwnershipVersionAsync(token);
        Assert.That(versionAfterLogout, Is.GreaterThan(versionBeforeLogout),
            "DELETE /devices must increment token ownership version even when POST has not yet written.");

        // 4. Resume the stale POST -> must be rejected with ConcurrencyConflictException and stay inactive.
        releaseStalePost.TrySetResult();
        Assert.ThrowsAsync<RoomToRentRadar.Application.Exceptions.ConcurrencyConflictException>(
            async () => await stalePostTask.WaitAsync(TimeSpan.FromSeconds(5)));

        var activeForA = await repo.GetByUserIdAsync(userA, activeOnly: true);
        Assert.That(activeForA, Is.Empty, "Stale POST must never leave registration active after DELETE.");

        // 5. Subsequent valid login fetches the new version and registers successfully.
        var freshReg = PushDeviceRegistration.Create(userB, token, PushPlatform.Android, "Pixel-B", FixedNowUtc.AddSeconds(2));
        var savedFresh = await repo.ClaimAndUpsertAsync(freshReg, expectedOwnershipVersion: versionAfterLogout);
        var activeForB = await repo.GetByUserIdAsync(userB, activeOnly: true);
        var versionAfterFreshLogin = await repo.GetTokenOwnershipVersionAsync(token);

        Assert.Multiple(() =>
        {
            Assert.That(savedFresh.IsActive, Is.True);
            Assert.That(activeForB, Has.Count.EqualTo(1));
            Assert.That(activeForB[0].Token, Is.EqualTo(token));
            Assert.That(versionAfterFreshLogin, Is.EqualTo(versionAfterLogout + 1L));
        });
    }

    private sealed class InterceptingPushDeviceContainer(
        ICosmosContainer<PushDeviceDocument> inner,
        Func<CosmosReadQuery<PushDeviceDocument>, Task>? onBeforeQueryAsync = null,
        Func<PushDeviceDocument, string, string, Task>? onBeforeReplaceAsync = null,
        Func<PushDeviceDocument, string, Task>? onBeforeCreateAsync = null)
        : ICosmosContainer<PushDeviceDocument>
    {
        public async Task<PushDeviceDocument> CreateItemAsync(PushDeviceDocument item, string partitionKey, CancellationToken cancellationToken = default)
        {
            if (onBeforeCreateAsync is not null)
            {
                await onBeforeCreateAsync(item, partitionKey);
            }

            return await inner.CreateItemAsync(item, partitionKey, cancellationToken);
        }

        public Task<PushDeviceDocument> UpsertItemAsync(PushDeviceDocument item, string partitionKey, CancellationToken cancellationToken = default) =>
            inner.UpsertItemAsync(item, partitionKey, cancellationToken);

        public async Task<PushDeviceDocument> ReplaceItemAsync(
            PushDeviceDocument item,
            string id,
            string partitionKey,
            string? ifMatchEtag = null,
            CancellationToken cancellationToken = default)
        {
            if (onBeforeReplaceAsync is not null)
            {
                await onBeforeReplaceAsync(item, id, partitionKey);
            }

            return await inner.ReplaceItemAsync(item, id, partitionKey, ifMatchEtag, cancellationToken);
        }

        public Task<PushDeviceDocument?> ReadItemAsync(string id, string partitionKey, CancellationToken cancellationToken = default) =>
            inner.ReadItemAsync(id, partitionKey, cancellationToken);

        public Task DeleteItemAsync(string id, string partitionKey, CancellationToken cancellationToken = default) =>
            inner.DeleteItemAsync(id, partitionKey, cancellationToken);

        public async Task<IReadOnlyList<PushDeviceDocument>> QueryAsync(
            CosmosReadQuery<PushDeviceDocument> query,
            CancellationToken cancellationToken = default)
        {
            if (onBeforeQueryAsync is not null)
            {
                await onBeforeQueryAsync(query);
            }

            return await inner.QueryAsync(query, cancellationToken);
        }

        public Task<int> CountAsync(CosmosReadQuery<PushDeviceDocument> query, CancellationToken cancellationToken = default) =>
            inner.CountAsync(query, cancellationToken);

        public Task<IReadOnlyList<PushDeviceDocument>> QueryAsync(QueryDefinition queryDefinition, CancellationToken cancellationToken = default) =>
            inner.QueryAsync(queryDefinition, cancellationToken);

        public Task ExecuteBatchAsync(string partitionKey, IReadOnlyList<CosmosBatchOperation<PushDeviceDocument>> operations, CancellationToken cancellationToken = default) =>
            inner.ExecuteBatchAsync(partitionKey, operations, cancellationToken);

        public Task ExecuteTransactionalBatchAsync(string partitionKey, IReadOnlyList<CosmosBatchOperation<PushDeviceDocument>> operations, CancellationToken cancellationToken = default) =>
            inner.ExecuteTransactionalBatchAsync(partitionKey, operations, cancellationToken);
    }

    private sealed class PushDeviceInterceptingCosmosDbContext(
        CosmosDbContext inner,
        ICosmosContainer<PushDeviceDocument> pushDevices) : ICosmosDbContext
    {
        public ICosmosContainer<UserDocument> Users => inner.Users;
        public ICosmosContainer<RefreshTokenDocument> RefreshTokens => inner.RefreshTokens;
        public ICosmosContainer<EmailIndexDocument> EmailIndex => inner.EmailIndex;
        public ICosmosContainer<ExternalLoginIndexDocument> ExternalLoginIndex => inner.ExternalLoginIndex;
        public ICosmosContainer<UserProfileDocument> UserProfiles => inner.UserProfiles;
        public ICosmosContainer<FavouriteDocument> Favourites => inner.Favourites;
        public ICosmosContainer<RentalConfirmationDocument> RentalConfirmations => inner.RentalConfirmations;
        public ICosmosContainer<RoomHouseRulesDocument> HouseRules => inner.HouseRules;
        public ICosmosContainer<ListingReportDocument> ListingReports => inner.ListingReports;
        public ICosmosContainer<RoomPhotoDocument> RoomPhotos => inner.RoomPhotos;
        public ICosmosContainer<ChatDocument> Chat => inner.Chat;
        public ICosmosContainer<SavedSearchDocument> SavedSearches => inner.SavedSearches;
        public ICosmosContainer<SavedSearchAlertRecordDocument> SavedSearchAlerts => inner.SavedSearchAlerts;
        public ICosmosContainer<PushDeviceDocument> PushDevices => pushDevices;
        public ICosmosContainer<UserNotificationSettingsDocument> UserNotificationSettings => inner.UserNotificationSettings;
        public ICosmosContainer<InspectionChecklistDocument> InspectionChecklists => inner.InspectionChecklists;
        public Container? RoomsContainer => inner.RoomsContainer;
        public Task EnsureDatabaseAndContainersAsync(CancellationToken cancellationToken = default) => inner.EnsureDatabaseAndContainersAsync(cancellationToken);
        public Task EnsureFavouritesContainerAsync(CancellationToken cancellationToken = default) => inner.EnsureFavouritesContainerAsync(cancellationToken);
        public Task EnsureChatContainerAsync(CancellationToken cancellationToken = default) => inner.EnsureChatContainerAsync(cancellationToken);
        public Task EnsureRoomPhotosContainerAsync(CancellationToken cancellationToken = default) => inner.EnsureRoomPhotosContainerAsync(cancellationToken);
        public Task EnsureSavedSearchesContainersAsync(CancellationToken cancellationToken = default) => inner.EnsureSavedSearchesContainersAsync(cancellationToken);
        public Task EnsureNotificationsContainersAsync(CancellationToken cancellationToken = default) => inner.EnsureNotificationsContainersAsync(cancellationToken);
        public void Dispose() { }
    }

    private sealed class SingleRoomReader(Room room) : IRecentDisplayableRoomsReader
    {
        public Task<IReadOnlyList<Room>> GetDisplayableUpdatedSinceAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>([room]);
    }

    private sealed class EvaluationFailedDispatchUseCase : IDispatchListingAlertsUseCase
    {
        public Task<DispatchListingAlertsResultDto> ExecuteAsync(Room room, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DispatchListingAlertsResultDto(room.Id, 2, 0, 0, 0, 0, FailedCount: 1, EvaluationFailedCount: 1));
        public Task<DispatchListingAlertsResultDto> ExecuteByRoomIdAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DispatchListingAlertsResultDto(roomId, 0, 0, 0, 0, 0, 0, 0));
        public Task<int> RecoverPendingAlertsAsync(int maxBatchSize = 50, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);
    }

    private sealed class MutableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = initial;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class CapturingRecentRoomsReader : IRecentDisplayableRoomsReader
    {
        public List<DateTimeOffset> RequestedSinceTimestamps { get; } = [];

        public Task<IReadOnlyList<Room>> GetDisplayableUpdatedSinceAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken = default)
        {
            RequestedSinceTimestamps.Add(sinceUtc);
            return Task.FromResult<IReadOnlyList<Room>>([]);
        }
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
