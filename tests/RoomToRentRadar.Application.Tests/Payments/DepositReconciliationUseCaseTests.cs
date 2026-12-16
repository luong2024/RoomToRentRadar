using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Payments;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.Tests.Payments;

[TestFixture]
public sealed class DepositReconciliationUseCaseTests
{
    private static Room CreateEligibleRoom(string id, Guid landlordId, decimal deposit = 1_500_000m) =>
        new()
        {
            Id = id,
            CampusId = "campus-ictu",
            Title = "ICTU Room",
            Price = 2_000_000m,
            Deposit = deposit,
            Area = 22,
            Address = "Thai Nguyen",
            LandlordId = landlordId,
            Status = Domain.Entities.RoomStatus.Available,
            ModerationStatus = ModerationStatus.Approved,
            IsPublished = true,
            IsVerified = true,
            AvailableRoomCount = 1
        };

    private static (
        CreateDepositTransactionUseCase CreateUseCase,
        ProcessDepositWebhookUseCase WebhookUseCase,
        ReconcileDepositTransactionUseCase ReconcileUseCase,
        ReconcilePendingDepositsUseCase BatchReconcileUseCase,
        FakeRoomReader Rooms,
        FakeDepositTransactionRepository Repo,
        StubDepositPaymentGateway Gateway,
        MutableTestTimeProvider Clock) BuildSut()
    {
        var clock = new MutableTestTimeProvider(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
        var rooms = new FakeRoomReader();
        var repo = new FakeDepositTransactionRepository(clock);
        var gateway = new StubDepositPaymentGateway();
        var create = new CreateDepositTransactionUseCase(rooms, repo, gateway, clock);
        var webhook = new ProcessDepositWebhookUseCase(repo, gateway, clock);
        var reconcile = new ReconcileDepositTransactionUseCase(repo, gateway, clock);
        var batch = new ReconcilePendingDepositsUseCase(repo, reconcile, clock);
        return (create, webhook, reconcile, batch, rooms, repo, gateway, clock);
    }

    [Test]
    public async Task Webhook_ValidSuccess_UpdatesToSucceededAndDuplicateIsIdempotent()
    {
        var (create, webhook, _, _, rooms, repo, gateway, clock) = BuildSut();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-1"] = CreateEligibleRoom("room-1", Guid.NewGuid(), 1_500_000m);
        var created = await create.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-1", "k1"));

        gateway.OnVerifyWebhook = _ => GatewayWebhookVerificationResult.Valid(new GatewayVerifiedWebhookEvent(
            "MoMo", $"momo:{created.Transaction.TransactionCode}:9001:0", created.Transaction.TransactionCode,
            created.Transaction.ProviderOrderId, "9001", 1_500_000m, "VND", GatewayTransactionState.Succeeded,
            clock.CurrentUtc.AddMinutes(1), "0", "Success"));

        var first = await webhook.ExecuteAsync(new ProcessDepositWebhookCommand("MoMo", "{}", new Dictionary<string, string>()));
        var second = await webhook.ExecuteAsync(new ProcessDepositWebhookCommand("MoMo", "{}", new Dictionary<string, string>()));

        var persisted = await repo.GetByIdAsync(created.Transaction.TransactionId);
        Assert.Multiple(() =>
        {
            Assert.That(first.Accepted, Is.True);
            Assert.That(first.WasDuplicate, Is.False);
            Assert.That(first.StateChanged, Is.True);
            Assert.That(first.Transaction!.Status, Is.EqualTo("Succeeded"));

            Assert.That(second.Accepted, Is.True);
            Assert.That(second.WasDuplicate, Is.True);
            Assert.That(second.StateChanged, Is.False);

            Assert.That(persisted!.Status, Is.EqualTo(DepositTransactionStatus.Succeeded));
            Assert.That(persisted.ProviderTransactionId, Is.EqualTo("9001"));
        });
    }

    [Test]
    public async Task Webhook_InvalidSignatureWrongAmountWrongCurrencyOrWrongReference_DoesNotMutateTransaction()
    {
        var (create, webhook, _, _, rooms, repo, gateway, clock) = BuildSut();
        rooms.Rooms["room-1"] = CreateEligibleRoom("room-1", Guid.NewGuid(), 1_500_000m);
        var created = await create.ExecuteAsync(new CreateDepositTransactionCommand(Guid.NewGuid(), "room-1", "k2"));

        // 1. Invalid signature -> 401
        gateway.OnVerifyWebhook = _ => GatewayWebhookVerificationResult.InvalidSignature("Bad HMAC");
        var sigEx = Assert.ThrowsAsync<DepositWebhookVerificationException>(() =>
            webhook.ExecuteAsync(new ProcessDepositWebhookCommand("MoMo", "{}", new Dictionary<string, string>())));
        Assert.That(sigEx!.StatusCode, Is.EqualTo(401));

        // 2. Wrong amount -> 400
        gateway.OnVerifyWebhook = _ => GatewayWebhookVerificationResult.Valid(new GatewayVerifiedWebhookEvent(
            "MoMo", "ev-wrong-amt", created.Transaction.TransactionCode, created.Transaction.ProviderOrderId,
            "9002", 999_000m, "VND", GatewayTransactionState.Succeeded, clock.CurrentUtc, "0", "Success"));
        var amtEx = Assert.ThrowsAsync<DepositWebhookVerificationException>(() =>
            webhook.ExecuteAsync(new ProcessDepositWebhookCommand("MoMo", "{}", new Dictionary<string, string>())));
        Assert.That(amtEx!.Code, Is.EqualTo("amount_mismatch"));

        // 3. Wrong currency -> 400
        gateway.OnVerifyWebhook = _ => GatewayWebhookVerificationResult.Valid(new GatewayVerifiedWebhookEvent(
            "MoMo", "ev-wrong-cur", created.Transaction.TransactionCode, created.Transaction.ProviderOrderId,
            "9003", 1_500_000m, "USD", GatewayTransactionState.Succeeded, clock.CurrentUtc, "0", "Success"));
        var curEx = Assert.ThrowsAsync<DepositWebhookVerificationException>(() =>
            webhook.ExecuteAsync(new ProcessDepositWebhookCommand("MoMo", "{}", new Dictionary<string, string>())));
        Assert.That(curEx!.Code, Is.EqualTo("currency_mismatch"));

        // 4. Unknown reference -> 404
        gateway.OnVerifyWebhook = _ => GatewayWebhookVerificationResult.Valid(new GatewayVerifiedWebhookEvent(
            "MoMo", "ev-unknown-ref", "DEP_NONEXISTENT", "DEP_NONEXISTENT",
            "9004", 1_500_000m, "VND", GatewayTransactionState.Succeeded, clock.CurrentUtc, "0", "Success"));
        var refEx = Assert.ThrowsAsync<DepositWebhookVerificationException>(() =>
            webhook.ExecuteAsync(new ProcessDepositWebhookCommand("MoMo", "{}", new Dictionary<string, string>())));
        Assert.That(refEx!.StatusCode, Is.EqualTo(404));

        // Transaction must still be untouched Pending!
        var persisted = await repo.GetByIdAsync(created.Transaction.TransactionId);
        Assert.That(persisted!.Status, Is.EqualTo(DepositTransactionStatus.Pending));
    }

    [Test]
    public async Task Webhook_OutOfOrderFailureAfterSuccess_DoesNotMoveSucceededBackward()
    {
        var (create, webhook, _, _, rooms, repo, gateway, clock) = BuildSut();
        rooms.Rooms["room-1"] = CreateEligibleRoom("room-1", Guid.NewGuid(), 1_500_000m);
        var created = await create.ExecuteAsync(new CreateDepositTransactionCommand(Guid.NewGuid(), "room-1", "k3"));

        gateway.OnVerifyWebhook = _ => GatewayWebhookVerificationResult.Valid(new GatewayVerifiedWebhookEvent(
            "MoMo", "ev-ok", created.Transaction.TransactionCode, created.Transaction.ProviderOrderId,
            "9010", 1_500_000m, "VND", GatewayTransactionState.Succeeded, clock.CurrentUtc, "0", "Success"));
        await webhook.ExecuteAsync(new ProcessDepositWebhookCommand("MoMo", "{}", new Dictionary<string, string>()));

        // Out-of-order Failure arrives later with a different event key.
        gateway.OnVerifyWebhook = _ => GatewayWebhookVerificationResult.Valid(new GatewayVerifiedWebhookEvent(
            "MoMo", "ev-late-fail", created.Transaction.TransactionCode, created.Transaction.ProviderOrderId,
            "9010", 1_500_000m, "VND", GatewayTransactionState.Failed, clock.CurrentUtc.AddMinutes(1), "1006", "Cancelled", "momo_1006"));
        var lateFail = await webhook.ExecuteAsync(new ProcessDepositWebhookCommand("MoMo", "{}", new Dictionary<string, string>()));

        var persisted = await repo.GetByIdAsync(created.Transaction.TransactionId);
        Assert.Multiple(() =>
        {
            Assert.That(lateFail.StateChanged, Is.False);
            Assert.That(lateFail.OutcomeCode, Is.EqualTo("ignored_already_succeeded"));
            Assert.That(persisted!.Status, Is.EqualTo(DepositTransactionStatus.Succeeded));
        });
    }

    [Test]
    public async Task Webhook_LateSuccessAfterExpiration_TransitionsToRequiresManualReview()
    {
        var (create, webhook, reconcile, _, rooms, repo, gateway, clock) = BuildSut();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-1"] = CreateEligibleRoom("room-1", Guid.NewGuid(), 1_500_000m);
        var created = await create.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-1", "k4"));

        // Expire transaction via verified provider query.
        clock.CurrentUtc = clock.CurrentUtc.AddMinutes(20);
        gateway.OnQuery = _ => Task.FromResult(new GatewayQueryTransactionResult(
            GatewayTransactionState.Expired, null, null, "VND", null, "1005", "Expired", "momo_1005"));
        var expiredDto = await reconcile.ExecuteAsync(new ReconcileDepositTransactionCommand(created.Transaction.TransactionId, studentId, UserRole.Student));
        Assert.That(expiredDto.Status, Is.EqualTo("Expired"));

        // Valid late success webhook arrives after expiration.
        gateway.OnVerifyWebhook = _ => GatewayWebhookVerificationResult.Valid(new GatewayVerifiedWebhookEvent(
            "MoMo", "ev-late-success", created.Transaction.TransactionCode, created.Transaction.ProviderOrderId,
            "9020", 1_500_000m, "VND", GatewayTransactionState.Succeeded, clock.CurrentUtc.AddMinutes(1), "0", "Success"));
        var lateResult = await webhook.ExecuteAsync(new ProcessDepositWebhookCommand("MoMo", "{}", new Dictionary<string, string>()));

        var persisted = await repo.GetByIdAsync(created.Transaction.TransactionId);
        Assert.Multiple(() =>
        {
            Assert.That(lateResult.OutcomeCode, Is.EqualTo("late_success_manual_review"));
            Assert.That(persisted!.Status, Is.EqualTo(DepositTransactionStatus.RequiresManualReview));
            Assert.That(persisted.ProviderTransactionId, Is.EqualTo("9020"));
            Assert.That(persisted.ManualReviewReason, Does.Contain("Expired"));
        });
    }

    [Test]
    public async Task Reconcile_CrashOrTimeoutDuringCreate_RecoversSucceededTransactionViaProviderQuery()
    {
        var (create, _, reconcile, batchReconcile, rooms, repo, gateway, clock) = BuildSut();
        var studentId = Guid.NewGuid();
        rooms.Rooms["room-1"] = CreateEligibleRoom("room-1", Guid.NewGuid(), 1_500_000m);

        // Simulate gateway timeout during Create even though provider actually created & settled the order.
        gateway.OnCreate = _ => throw new TimeoutException("Network drop after provider accepted order.");
        var created = await create.ExecuteAsync(new CreateDepositTransactionCommand(studentId, "room-1", "k5"));
        Assert.That(created.Transaction.Status, Is.EqualTo("Unknown"));

        // Query provider times out once -> must preserve Unknown (NOT Failed!) and record attempt.
        gateway.OnQuery = _ => Task.FromResult(new GatewayQueryTransactionResult(
            GatewayTransactionState.UncertainOrTimeout, null, null, "VND", null, null, "Timed out", "gateway_timeout"));

        Assert.ThrowsAsync<DepositGatewayUnavailableException>(() =>
            reconcile.ExecuteAsync(new ReconcileDepositTransactionCommand(created.Transaction.TransactionId, studentId, UserRole.Student)));

        var afterTimeout = await repo.GetByIdAsync(created.Transaction.TransactionId);
        Assert.Multiple(() =>
        {
            Assert.That(afterTimeout!.Status, Is.EqualTo(DepositTransactionStatus.Unknown));
            Assert.That(afterTimeout.ReconciliationAttempts, Is.EqualTo(1));
        });

        // Background reconciliation runs later when connectivity is restored -> recovers to Succeeded!
        clock.CurrentUtc = clock.CurrentUtc.AddMinutes(2);
        gateway.OnQuery = _ => Task.FromResult(new GatewayQueryTransactionResult(
            GatewayTransactionState.Succeeded, "9099", 1_500_000m, "VND", clock.CurrentUtc, "0", "Success"));

        var batchResult = await batchReconcile.ExecuteAsync(10, TimeSpan.FromSeconds(30));
        var recovered = await repo.GetByIdAsync(created.Transaction.TransactionId);

        Assert.Multiple(() =>
        {
            Assert.That(batchResult.InspectedCount, Is.EqualTo(1));
            Assert.That(batchResult.UpdatedCount, Is.EqualTo(1));
            Assert.That(batchResult.DeferredCount, Is.EqualTo(0));
            Assert.That(recovered!.Status, Is.EqualTo(DepositTransactionStatus.Succeeded));
            Assert.That(recovered.ProviderTransactionId, Is.EqualTo("9099"));
        });
    }

    [Test]
    public async Task Reconcile_LandlordOrOtherStudent_ThrowsDepositAccessDeniedException()
    {
        var (create, _, reconcile, _, rooms, _, _, _) = BuildSut();
        var landlordId = Guid.NewGuid();
        var studentA = Guid.NewGuid();
        var studentB = Guid.NewGuid();
        rooms.Rooms["room-1"] = CreateEligibleRoom("room-1", landlordId, 1_500_000m);
        var created = await create.ExecuteAsync(new CreateDepositTransactionCommand(studentA, "room-1", "k6"));

        Assert.ThrowsAsync<DepositAccessDeniedException>(() =>
            reconcile.ExecuteAsync(new ReconcileDepositTransactionCommand(created.Transaction.TransactionId, studentB, UserRole.Student)));
        Assert.ThrowsAsync<DepositAccessDeniedException>(() =>
            reconcile.ExecuteAsync(new ReconcileDepositTransactionCommand(created.Transaction.TransactionId, landlordId, UserRole.Landlord)));
    }
}
