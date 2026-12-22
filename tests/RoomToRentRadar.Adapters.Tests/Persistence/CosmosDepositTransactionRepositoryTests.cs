using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Tests.Persistence;

[TestFixture]
public sealed class CosmosDepositTransactionRepositoryTests
{
    private sealed class MutableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        public DateTimeOffset CurrentUtc { get; set; } = initial;
        public override DateTimeOffset GetUtcNow() => CurrentUtc;
    }

    private static DepositTransaction CreateTx(Guid studentId, Guid landlordId, string roomId, DateTimeOffset now)
    {
        var id = Guid.NewGuid();
        return DepositTransaction.CreateInitiating(
            id: id,
            transactionCode: DepositTransaction.GenerateTransactionCode(id, now),
            studentId: studentId,
            landlordId: landlordId,
            roomId: roomId,
            roomTitleSnapshot: "Studio A",
            depositAmountVnd: 1_500_000m,
            currency: "VND",
            provider: "MoMo",
            environment: DepositTransaction.SandboxEnvironment,
            idempotencyKeyHash: "hash-" + id.ToString("N")[..8],
            utcNow: now,
            expiresAtUtc: now.AddMinutes(15));
    }

    [Test]
    public async Task CreateInitiatingWithRoomCapacityAsync_ConcurrentStudentsOnSingleSlotRoom_OnlyOneSucceeds()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var container = new InMemoryCosmosContainer<DepositTransactionDocument>();
        var provider = new CosmosDepositTransactionsContainerProvider(container);
        var repo = new CosmosDepositTransactionRepository(provider, clock);
        var landlordId = Guid.NewGuid();

        var studentTasks = Enumerable.Range(0, 6)
            .Select(_ => Task.Run(() =>
                repo.CreateInitiatingWithRoomCapacityAsync(CreateTx(Guid.NewGuid(), landlordId, "room-101", now), 1, now)))
            .ToArray();

        var results = await Task.WhenAll(studentTasks);

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(r => r.Outcome == DepositRoomReservationOutcome.Reserved), Is.EqualTo(1));
            Assert.That(results.Count(r => r.Outcome == DepositRoomReservationOutcome.RoomCapacityReached), Is.EqualTo(5));
        });
    }

    [Test]
    public async Task CreateInitiatingWithRoomCapacityAsync_SameStudentActiveDeposit_RejectedUntilFailedOrExpired()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var provider = CosmosDepositTransactionsContainerProvider.CreateInMemory();
        var repo = new CosmosDepositTransactionRepository(provider, clock);
        var studentId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();

        var first = await repo.CreateInitiatingWithRoomCapacityAsync(CreateTx(studentId, landlordId, "room-202", now), 3, now);
        var duplicateActive = await repo.CreateInitiatingWithRoomCapacityAsync(CreateTx(studentId, landlordId, "room-202", now), 3, now);

        Assert.That(first.Outcome, Is.EqualTo(DepositRoomReservationOutcome.Reserved));
        Assert.That(duplicateActive.Outcome, Is.EqualTo(DepositRoomReservationOutcome.StudentAlreadyHasActiveDeposit));

        var tx = first.Transaction!;
        tx.ApplyVerifiedFailure("1006", "User cancelled", "1006", "User cancelled", now.AddMinutes(1));
        var updated = await repo.TryUpdateTransactionAsync(tx);
        Assert.That(updated, Is.True);

        var retryAfterFailure = await repo.CreateInitiatingWithRoomCapacityAsync(CreateTx(studentId, landlordId, "room-202", now.AddMinutes(2)), 3, now.AddMinutes(2));
        Assert.That(retryAfterFailure.Outcome, Is.EqualTo(DepositRoomReservationOutcome.Reserved));
    }

    [Test]
    public async Task TryApplyWebhookAndUpdateAsync_ConcurrentDuplicateWebhook_OnlyOneAppliesAtomically()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var container = new InMemoryCosmosContainer<DepositTransactionDocument>();
        var provider = new CosmosDepositTransactionsContainerProvider(container);
        var repo = new CosmosDepositTransactionRepository(provider, clock);

        var created = await repo.CreateInitiatingWithRoomCapacityAsync(CreateTx(Guid.NewGuid(), Guid.NewGuid(), "room-303", now), 1, now);
        var tx = created.Transaction!;
        tx.MarkPending(tx.TransactionCode, "https://test-payment.momo.vn/pay/123", "0", "ok", now.AddSeconds(1));
        await repo.TryUpdateTransactionAsync(tx);

        // Two concurrent readers load the exact same snapshot and ETag.
        var snapshot1 = (await repo.GetByIdAsync(tx.Id))!;
        var snapshot2 = (await repo.GetByIdAsync(tx.Id))!;

        var paidAt = now.AddMinutes(2);
        snapshot1.ApplyVerifiedSuccess("momo-tx-777", 1_500_000m, "VND", paidAt, "0", "Success", paidAt);
        snapshot2.ApplyVerifiedSuccess("momo-tx-777", 1_500_000m, "VND", paidAt, "0", "Success", paidAt);

        var webhook = new DepositWebhookRecord("momo:order1:momo-tx-777:0", "MoMo", "momo-tx-777", "0", paidAt);

        var results = await Task.WhenAll(
            Task.Run(() => repo.TryApplyWebhookAndUpdateAsync(snapshot1, webhook)),
            Task.Run(() => repo.TryApplyWebhookAndUpdateAsync(snapshot2, webhook)));

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(r => r.Outcome == DepositWebhookApplyOutcome.Applied), Is.EqualTo(1));
            Assert.That(results.Count(r => r.Outcome == DepositWebhookApplyOutcome.DuplicateEvent), Is.EqualTo(1));
        });

        var persisted = await repo.GetByTransactionCodeAsync(tx.TransactionCode);
        Assert.That(persisted!.Status, Is.EqualTo(DepositTransactionStatus.Succeeded));
        Assert.That(persisted.ProviderTransactionId, Is.EqualTo("momo-tx-777"));

        // A distinct receipt for the same terminal state must still be acknowledged.
        var replay = await repo.TryApplyWebhookAndUpdateAsync(persisted, webhook with { EventKey = "new-event" });
        Assert.That(replay.Outcome, Is.EqualTo(DepositWebhookApplyOutcome.Applied));
        foreach (var recipient in new[] { tx.StudentId, tx.LandlordId })
        {
            var notices = await repo.ListNotificationsAsync(recipient, 10, null);
            Assert.That(notices, Has.Count.EqualTo(1));
            Assert.That(notices.Single().Status, Is.EqualTo(DepositTransactionStatus.Succeeded));
        }
    }

    [Test]
    public async Task Settlement_StaleWriteCannotPublishAndRepeatedUpdatesDoNotDuplicate()
    {
        var now = DateTimeOffset.UtcNow;
        var container = new InMemoryCosmosContainer<DepositTransactionDocument>();
        using var provider = new CosmosDepositTransactionsContainerProvider(container);
        var repo = new CosmosDepositTransactionRepository(provider, new MutableTimeProvider(now));
        var created = await repo.CreateInitiatingWithRoomCapacityAsync(
            CreateTx(Guid.NewGuid(), Guid.NewGuid(), "room-notices", now), 1, now);
        var tx = created.Transaction!;
        var stale = (await repo.GetByIdAsync(tx.Id))!;
        tx.MarkPending(tx.TransactionCode, "https://test-payment.momo.vn/pay/123", "0", "ok", now);
        Assert.That(await repo.TryUpdateTransactionAsync(tx), Is.True);
        stale.MarkExpired("1005", "Expired", now.AddMinutes(16));
        Assert.That(await repo.TryUpdateTransactionAsync(stale), Is.False);
        Assert.That(await repo.ListNotificationsAsync(tx.StudentId, 10, null), Is.Empty);
        Assert.That(await repo.ListNotificationsAsync(tx.LandlordId, 10, null), Is.Empty);

        var batches = 0;
        container.OnBeforeBatchAsync = operations =>
        {
            batches++;
            var notices = operations.Where(op => op.Item?.Kind == DepositTransactionDocument.NotificationKind).ToArray();
            Assert.That(notices.Select(op => op.Item!.RecipientId), Is.EquivalentTo(new[] { tx.StudentId, tx.LandlordId }));
            Assert.That(notices.All(op => op.Type == CosmosBatchOperationType.Create &&
                op.Item!.PartitionKey == DepositTransactionDocument.RoomPartitionKey(tx.RoomId)), Is.True);
            Assert.That(operations.Any(op => op.Item?.Kind == DepositTransactionDocument.TransactionKind &&
                op.Type == CosmosBatchOperationType.Replace), Is.True);
            return Task.CompletedTask;
        };
        tx.MarkExpired("1005", "Expired", now.AddMinutes(16));
        Assert.That(await repo.TryUpdateTransactionAsync(tx), Is.True);
        Assert.That(batches, Is.EqualTo(1));
        container.OnBeforeBatchAsync = null;
        tx.RecordReconciliationAttempt(now.AddMinutes(17));
        Assert.That(await repo.TryUpdateTransactionAsync(tx), Is.True);
        Assert.That((await repo.ListNotificationsAsync(tx.StudentId, 10, null)).Single().CreatedAtUtc,
            Is.EqualTo(now.AddMinutes(16)));
        Assert.That(await repo.ListNotificationsAsync(tx.LandlordId, 10, null), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ReserveIdempotencyAsync_SameKeyDifferentFingerprint_ReturnsFingerprintMismatch()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var provider = CosmosDepositTransactionsContainerProvider.CreateInMemory();
        var repo = new CosmosDepositTransactionRepository(provider, clock);
        var studentId = Guid.NewGuid();
        var keyHash = CosmosDepositTransactionRepository.ComputeSha256Hex("idem-key-1");

        var first = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-A", Guid.NewGuid(), "DEP001", "room-A", now.AddMinutes(2));
        var second = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-B", Guid.NewGuid(), "DEP002", "room-B", now.AddMinutes(2));

        Assert.Multiple(() =>
        {
            Assert.That(first.Outcome, Is.EqualTo(DepositIdempotencyReserveOutcome.Reserved));
            Assert.That(second.Outcome, Is.EqualTo(DepositIdempotencyReserveOutcome.FingerprintMismatch));
        });
    }

    [Test]
    public async Task ReserveIdempotencyAsync_ActiveLeaseWithInitiatingPersistedBeforeCommit_ReturnsInProgressSoOwnerCanCommitAndCallGateway()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var provider = CosmosDepositTransactionsContainerProvider.CreateInMemory();
        var repo = new CosmosDepositTransactionRepository(provider, clock);
        var studentId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();
        var tx = CreateTx(studentId, landlordId, "room-404", now);
        var keyHash = CosmosDepositTransactionRepository.ComputeSha256Hex("idem-active-race");

        var requestA = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-404", tx.Id, tx.TransactionCode, "room-404", now.AddMinutes(2));
        Assert.That(requestA.Outcome, Is.EqualTo(DepositIdempotencyReserveOutcome.Reserved));

        // Request A persists Initiating transaction, then Request B arrives BEFORE Request A calls TryCommitIdempotencyAsync.
        await repo.CreateInitiatingWithRoomCapacityAsync(tx, 1, now);

        var requestB = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-404", Guid.NewGuid(), "DEP-B", "room-404", now.AddMinutes(3));

        // Request B must NOT auto-commit while A's lease is active; A must still win TryCommitIdempotencyAsync!
        var commitA = await repo.TryCommitIdempotencyAsync(requestA.Record);

        // Once A commits (gateway dispatch authorized), subsequent retries replay existing without calling gateway again.
        var retryAfterCommit = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-404", Guid.NewGuid(), "DEP-C", "room-404", now.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(requestB.Outcome, Is.EqualTo(DepositIdempotencyReserveOutcome.InProgress));
            Assert.That(requestB.Record.IsCommitted, Is.False);
            Assert.That(requestB.Record.IsGatewayAuthorized, Is.False);
            Assert.That(commitA, Is.EqualTo(DepositIdempotencyCommitOutcome.Committed));
            Assert.That(retryAfterCommit.Outcome, Is.EqualTo(DepositIdempotencyReserveOutcome.ReplayExisting));
            Assert.That(retryAfterCommit.Record.TransactionId, Is.EqualTo(tx.Id));
            Assert.That(retryAfterCommit.Record.IsGatewayAuthorized, Is.True);
        });
    }

    [Test]
    public async Task ReserveIdempotencyAsync_CrashAfterInitiatingPersistedBeforeCommitAndLeaseExpires_AllowsTakeoverForGatewayDispatch()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var provider = CosmosDepositTransactionsContainerProvider.CreateInMemory();
        var repo = new CosmosDepositTransactionRepository(provider, clock);
        var studentId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();
        var tx = CreateTx(studentId, landlordId, "room-405", now);
        var keyHash = CosmosDepositTransactionRepository.ComputeSha256Hex("idem-crash-before-commit");

        var requestA = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-405", tx.Id, tx.TransactionCode, "room-405", now.AddMinutes(2));
        await repo.CreateInitiatingWithRoomCapacityAsync(tx, 1, now);

        // Process crashed before TryCommitIdempotencyAsync; lease expires.
        clock.CurrentUtc = now.AddMinutes(3);

        var requestB = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-405", Guid.NewGuid(), "DEP-NEW", "room-405", clock.CurrentUtc.AddMinutes(2));
        var staleCommitA = await repo.TryCommitIdempotencyAsync(requestA.Record);
        var commitB = await repo.TryCommitIdempotencyAsync(requestB.Record);

        Assert.Multiple(() =>
        {
            Assert.That(requestB.Outcome, Is.EqualTo(DepositIdempotencyReserveOutcome.Reserved));
            Assert.That(requestB.Record.TransactionId, Is.EqualTo(tx.Id));
            Assert.That(requestB.Record.TransactionCode, Is.EqualTo(tx.TransactionCode));
            Assert.That(requestB.Record.LeaseVersion, Is.EqualTo(2L));
            Assert.That(requestB.Record.IsGatewayAuthorized, Is.False);
            Assert.That(staleCommitA, Is.EqualTo(DepositIdempotencyCommitOutcome.LeaseLost));
            Assert.That(commitB, Is.EqualTo(DepositIdempotencyCommitOutcome.Committed));
        });
    }

    [Test]
    public async Task ReserveIdempotencyAsync_ProgressedTransactionWithoutCommittedFlag_RecoversAndReplaysExisting()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var provider = CosmosDepositTransactionsContainerProvider.CreateInMemory();
        var repo = new CosmosDepositTransactionRepository(provider, clock);
        var studentId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();
        var tx = CreateTx(studentId, landlordId, "room-406", now);
        var keyHash = CosmosDepositTransactionRepository.ComputeSha256Hex("idem-progressed-crash");

        await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-406", tx.Id, tx.TransactionCode, "room-406", now.AddMinutes(2));
        var persisted = (await repo.CreateInitiatingWithRoomCapacityAsync(tx, 1, now)).Transaction!;
        persisted.MarkPending(persisted.TransactionCode, "https://test-payment.momo.vn/pay/ok", "0", "ok", now.AddSeconds(1));
        await repo.TryUpdateTransactionAsync(persisted);

        var retry = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-406", Guid.NewGuid(), "DEP-NEW", "room-406", now.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(retry.Outcome, Is.EqualTo(DepositIdempotencyReserveOutcome.ReplayExisting));
            Assert.That(retry.Record.TransactionId, Is.EqualTo(tx.Id));
            Assert.That(retry.Record.IsCommitted, Is.True);
            Assert.That(retry.Record.IsGatewayAuthorized, Is.True);
        });
    }

    [Test]
    public async Task ReserveIdempotencyAsync_ExpiredLeaseTakeover_PreservesTransactionIdentityAndFencesStaleOwner()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var container = new InMemoryCosmosContainer<DepositTransactionDocument>();
        var provider = new CosmosDepositTransactionsContainerProvider(container);
        var repo = new CosmosDepositTransactionRepository(provider, clock);
        var studentId = Guid.NewGuid();
        var keyHash = CosmosDepositTransactionRepository.ComputeSha256Hex("idem-lease-expiry");

        var originalTxId = Guid.NewGuid();
        var originalTxCode = DepositTransaction.GenerateTransactionCode(originalTxId, now);

        var first = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-505", originalTxId, originalTxCode, "room-505", now.AddMinutes(2));
        Assert.That(first.Outcome, Is.EqualTo(DepositIdempotencyReserveOutcome.Reserved));
        Assert.That(first.Record.LeaseVersion, Is.EqualTo(1L));

        // Lease expires while Request 1 is stalled; Request 2 retries concurrently with a different candidate ID.
        clock.CurrentUtc = now.AddMinutes(3);
        var second = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-505", Guid.NewGuid(), "DEP-SHOULD-NOT-REPLACE", "room-505", clock.CurrentUtc.AddMinutes(2));

        Assert.Multiple(() =>
        {
            Assert.That(second.Outcome, Is.EqualTo(DepositIdempotencyReserveOutcome.Reserved));
            Assert.That(second.Record.TransactionId, Is.EqualTo(originalTxId), "Takeover must preserve original TransactionId.");
            Assert.That(second.Record.TransactionCode, Is.EqualTo(originalTxCode), "Takeover must preserve original TransactionCode.");
            Assert.That(second.Record.LeaseVersion, Is.EqualTo(2L));
            Assert.That(second.Record.ConcurrencyToken, Is.Not.EqualTo(first.Record.ConcurrencyToken));
        });

        // Stale Request 1 can no longer verify ownership, abandon Request 2's lease, or commit.
        var staleActive = await repo.IsIdempotencyLeaseActiveAsync(first.Record);
        await repo.AbandonIdempotencyAsync(first.Record);
        var staleCommit = await repo.TryCommitIdempotencyAsync(first.Record);

        // Active Request 2 still owns the lease and wins the atomic commit fence.
        var ownerActive = await repo.IsIdempotencyLeaseActiveAsync(second.Record);
        var ownerCommit = await repo.TryCommitIdempotencyAsync(second.Record);
        var secondCommitAttempt = await repo.TryCommitIdempotencyAsync(second.Record);

        Assert.Multiple(() =>
        {
            Assert.That(staleActive, Is.False);
            Assert.That(staleCommit, Is.EqualTo(DepositIdempotencyCommitOutcome.LeaseLost));
            Assert.That(ownerActive, Is.True);
            Assert.That(ownerCommit, Is.EqualTo(DepositIdempotencyCommitOutcome.Committed));
            Assert.That(secondCommitAttempt, Is.EqualTo(DepositIdempotencyCommitOutcome.LeaseLost));
        });
    }

    [Test]
    public async Task ReserveIdempotencyAsync_ConcurrentTakeoverAfterLeaseExpiry_OnlyOneCallerWinsLease()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var container = new InMemoryCosmosContainer<DepositTransactionDocument>();
        var provider = new CosmosDepositTransactionsContainerProvider(container);
        var repo = new CosmosDepositTransactionRepository(provider, clock);
        var studentId = Guid.NewGuid();
        var keyHash = CosmosDepositTransactionRepository.ComputeSha256Hex("idem-concurrent-takeover");
        var originalTxId = Guid.NewGuid();
        var originalTxCode = DepositTransaction.GenerateTransactionCode(originalTxId, now);

        var initial = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-606", originalTxId, originalTxCode, "room-606", now.AddMinutes(2));
        Assert.That(initial.Outcome, Is.EqualTo(DepositIdempotencyReserveOutcome.Reserved));

        clock.CurrentUtc = now.AddMinutes(5);

        var concurrentTakeovers = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            Task.Run(() => repo.ReserveIdempotencyAsync(
                studentId,
                keyHash,
                "fp-room-606",
                Guid.NewGuid(),
                $"DEP-CANDIDATE-{i}",
                "room-606",
                clock.CurrentUtc.AddMinutes(2)))));

        var winners = concurrentTakeovers.Where(r => r.Outcome == DepositIdempotencyReserveOutcome.Reserved).ToArray();
        var inProgress = concurrentTakeovers.Where(r => r.Outcome == DepositIdempotencyReserveOutcome.InProgress).ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(winners.Length, Is.EqualTo(1));
            Assert.That(inProgress.Length, Is.EqualTo(5));
            Assert.That(winners[0].Record.TransactionId, Is.EqualTo(originalTxId));
            Assert.That(winners[0].Record.TransactionCode, Is.EqualTo(originalTxCode));
            Assert.That(winners[0].Record.LeaseVersion, Is.EqualTo(2L));
        });
    }

    [Test]
    public async Task ListPendingForReconciliationAsync_ReturnsOnlyStaleInFlightTransactions()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var provider = CosmosDepositTransactionsContainerProvider.CreateInMemory();
        var repo = new CosmosDepositTransactionRepository(provider, clock);
        var landlordId = Guid.NewGuid();

        var oldPending = (await repo.CreateInitiatingWithRoomCapacityAsync(CreateTx(Guid.NewGuid(), landlordId, "room-1", now), 2, now)).Transaction!;
        oldPending.MarkPending(oldPending.TransactionCode, "https://test-payment.momo.vn/pay/1", "0", "ok", now.AddSeconds(1));
        await repo.TryUpdateTransactionAsync(oldPending);

        var oldSucceeded = (await repo.CreateInitiatingWithRoomCapacityAsync(CreateTx(Guid.NewGuid(), landlordId, "room-2", now), 2, now)).Transaction!;
        oldSucceeded.MarkPending(oldSucceeded.TransactionCode, "https://test-payment.momo.vn/pay/2", "0", "ok", now.AddSeconds(1));
        oldSucceeded.ApplyVerifiedSuccess("tx-ok", 1_500_000m, "VND", now.AddSeconds(5), "0", "Success", now.AddSeconds(5));
        await repo.TryUpdateTransactionAsync(oldSucceeded);

        var freshPending = (await repo.CreateInitiatingWithRoomCapacityAsync(CreateTx(Guid.NewGuid(), landlordId, "room-3", now.AddMinutes(5)), 2, now.AddMinutes(5))).Transaction!;
        freshPending.MarkPending(freshPending.TransactionCode, "https://test-payment.momo.vn/pay/3", "0", "ok", now.AddMinutes(5));
        await repo.TryUpdateTransactionAsync(freshPending);

        var candidates = await repo.ListPendingForReconciliationAsync(now.AddMinutes(2), 10);

        Assert.That(candidates.Select(c => c.Id), Is.EquivalentTo(new[] { oldPending.Id }));
    }

    [Test]
    public async Task ListPendingForReconciliationAsync_UsesCancellationDeadlineAndLegacyFallback()
    {
        var now = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        using var provider = CosmosDepositTransactionsContainerProvider.CreateInMemory();
        var repository = new CosmosDepositTransactionRepository(provider, clock);
        var student = Guid.NewGuid();
        var landlord = Guid.NewGuid();
        var cancelledAt = now.AddHours(-2);

        async Task<DepositTransaction> AddCancellation(
            string room, DateTimeOffset cancelled, DateTimeOffset? deadline, DateTimeOffset? createdAt = null)
        {
            var transaction = CreateTx(student, landlord, room, createdAt ?? cancelled);
            transaction.MarkPending(transaction.TransactionCode, "https://test-payment.momo.vn/checkout", "0", null, cancelled);
            transaction.CancelPending(cancelled, deadline);
            await provider.DepositTransactions.CreateItemAsync(
                DepositTransactionDocument.FromDomain(transaction), DepositTransactionDocument.RoomPartitionKey(room));
            return transaction;
        }

        var scheduled = await AddCancellation("cancel-window", cancelledAt, now.AddMinutes(1));
        await AddCancellation("cancel-boundary", cancelledAt, now);
        var legacy = await AddCancellation("cancel-legacy", cancelledAt, null);
        await AddCancellation("cancel-legacy-old", now.AddHours(-25), null);
        var legacyCancelledAfterExpiry = await AddCancellation("cancel-legacy-late", cancelledAt, null, now.AddHours(-27));

        var candidates = await repository.ListPendingForReconciliationAsync(now, 10);
        Assert.That(candidates.Select(transaction => transaction.Id),
            Is.EquivalentTo(new[] { scheduled.Id, legacy.Id, legacyCancelledAfterExpiry.Id }));
        Assert.That(candidates.Single(transaction => transaction.Id == scheduled.Id).CancellationReconcileUntilUtc,
            Is.EqualTo(now.AddMinutes(1)));
        clock.CurrentUtc = now.AddHours(24);
        var expired = await repository.ListPendingForReconciliationAsync(clock.CurrentUtc, 10);
        Assert.That(expired, Is.Empty);
    }

    [Test]
    public async Task ListPendingForReconciliationAsync_RespectsNextReconcileAtUtcBackoffWindow()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var provider = CosmosDepositTransactionsContainerProvider.CreateInMemory();
        var repo = new CosmosDepositTransactionRepository(provider, clock);
        var landlordId = Guid.NewGuid();

        var backedOff = (await repo.CreateInitiatingWithRoomCapacityAsync(CreateTx(Guid.NewGuid(), landlordId, "room-b1", now), 2, now)).Transaction!;
        backedOff.RecordReconciliationDeferred(now, now.AddMinutes(5));
        await repo.TryUpdateTransactionAsync(backedOff);

        var eligible = (await repo.CreateInitiatingWithRoomCapacityAsync(CreateTx(Guid.NewGuid(), landlordId, "room-b2", now), 2, now)).Transaction!;

        clock.CurrentUtc = now.AddMinutes(2);
        var duringBackoff = await repo.ListPendingForReconciliationAsync(clock.CurrentUtc.AddSeconds(-30), 10);
        Assert.That(duringBackoff.Select(c => c.Id), Is.EquivalentTo(new[] { eligible.Id }));

        clock.CurrentUtc = now.AddMinutes(6);
        var afterBackoff = await repo.ListPendingForReconciliationAsync(clock.CurrentUtc.AddSeconds(-30), 10);
        Assert.That(afterBackoff.Select(c => c.Id), Is.EquivalentTo(new[] { backedOff.Id, eligible.Id }));
    }
}
