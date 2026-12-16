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
    public async Task ReserveIdempotencyAsync_CrashAfterTransactionPersistedBeforeCommit_RecoversAndReplaysExisting()
    {
        var now = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);
        var provider = CosmosDepositTransactionsContainerProvider.CreateInMemory();
        var repo = new CosmosDepositTransactionRepository(provider, clock);
        var studentId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();
        var tx = CreateTx(studentId, landlordId, "room-404", now);
        var keyHash = CosmosDepositTransactionRepository.ComputeSha256Hex("idem-crash-1");

        var reserved = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-404", tx.Id, tx.TransactionCode, "room-404", now.AddMinutes(2));
        Assert.That(reserved.Outcome, Is.EqualTo(DepositIdempotencyReserveOutcome.Reserved));

        // Transaction persisted, then process crashed before MarkIdempotencyCommittedAsync ran.
        await repo.CreateInitiatingWithRoomCapacityAsync(tx, 1, now);

        var retry = await repo.ReserveIdempotencyAsync(
            studentId, keyHash, "fp-room-404", Guid.NewGuid(), "DEP-NEW", "room-404", now.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(retry.Outcome, Is.EqualTo(DepositIdempotencyReserveOutcome.ReplayExisting));
            Assert.That(retry.Record.TransactionId, Is.EqualTo(tx.Id));
            Assert.That(retry.Record.IsCommitted, Is.True);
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
}
