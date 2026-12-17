using System.Reflection;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public sealed class PaymentOrderTests
{
    private const string OrderId = "abcdef0123456789abcdef0123456789";
    private const string OtherOrderId = "abcdef0123456789abcdef0123456780";
    private const string Attempt1Id = "11111111111111111111111111111111";
    private const string Attempt2Id = "22222222222222222222222222222222";
    private const string Attempt3Id = "33333333333333333333333333333333";
    private const string Attempt4Id = "44444444444444444444444444444444";
    private const string TokenHash1 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string TokenHash2 = "1123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string TokenHash3 = "2123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string TokenHash4 = "3123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string Fingerprint = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
    private const string IdempotencyKey = "idem-key-1";
    private const string PayerId = "payer-1";
    private const string RoomId = "room-1";
    private const long AmountVnd = 2_000_000;

    private static readonly DateTime Now = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ExpiresAt = Now.AddMinutes(15);

    private static PaymentOrder CreateOrder(
        DateTime? utcNow = null,
        string idempotencyKey = IdempotencyKey,
        PaymentProvider provider = PaymentProvider.SepayGateway,
        long amountVnd = AmountVnd,
        string? id = null,
        string? payerUserId = null,
        string? roomId = null,
        string? requestFingerprint = null,
        string? firstAttemptId = null,
        string? launchTokenHash = null,
        DateTime? launchTokenExpiresAtUtc = null)
    {
        var createdAt = utcNow ?? Now;
        return PaymentOrder.CreateRoomDeposit(
            id ?? OrderId,
            payerUserId ?? PayerId,
            roomId ?? RoomId,
            amountVnd,
            provider,
            idempotencyKey,
            requestFingerprint ?? Fingerprint,
            firstAttemptId ?? Attempt1Id,
            launchTokenHash ?? TokenHash1,
            launchTokenExpiresAtUtc ?? createdAt.AddMinutes(5),
            createdAt);
    }

    private static PaymentAttempt CreateAttempt(
        string id,
        int attemptNumber,
        PaymentAttemptStatus status,
        PaymentProvider provider = PaymentProvider.SepayGateway,
        string orderId = OrderId,
        DateTime? launchedAtUtc = null,
        DateTime? completedAtUtc = null,
        string? providerTransactionRef = null,
        string? failureCode = null) =>
        PaymentAttempt.Rehydrate(
            id,
            orderId,
            attemptNumber,
            provider,
            $"RTR-{orderId[..12]}-A{attemptNumber}",
            providerInternalOrderId: null,
            providerTransactionRef,
            status,
            TokenHash1,
            Now.AddMinutes(5),
            launchedAtUtc,
            completedAtUtc,
            failureCode,
            Now);

    private static PaymentOrder RehydrateSample(
        string id = OrderId,
        string payerUserId = PayerId,
        string roomId = RoomId,
        PaymentPurposeType purposeType = PaymentPurposeType.RoomDeposit,
        long amountVnd = AmountVnd,
        PaymentCurrency currency = PaymentCurrency.VND,
        PaymentProvider provider = PaymentProvider.SepayGateway,
        PaymentOrderStatus status = PaymentOrderStatus.Created,
        string idempotencyKey = IdempotencyKey,
        string requestFingerprint = Fingerprint,
        int attemptCount = 1,
        DateTime? expiresAtUtc = null,
        DateTime? succeededAtUtc = null,
        DateTime? cancelledAtUtc = null,
        DateTime? expiredAtUtc = null,
        DateTime? failedAtUtc = null,
        PaymentReviewReasonCode? reviewReasonCode = null,
        string? reviewedByUserId = null,
        DateTime? reviewedAtUtc = null,
        string? reviewResolutionNote = null,
        DateTime? createdAtUtc = null,
        DateTime? updatedAtUtc = null,
        int version = 1,
        IEnumerable<PaymentAttempt>? attempts = null)
    {
        var created = createdAtUtc ?? Now;
        return PaymentOrder.Rehydrate(
            id,
            payerUserId,
            roomId,
            purposeType,
            amountVnd,
            currency,
            provider,
            status,
            idempotencyKey,
            requestFingerprint,
            attemptCount,
            expiresAtUtc ?? created.AddMinutes(15),
            succeededAtUtc,
            cancelledAtUtc,
            expiredAtUtc,
            failedAtUtc,
            reviewReasonCode,
            reviewedByUserId,
            reviewedAtUtc,
            reviewResolutionNote,
            created,
            updatedAtUtc ?? created,
            version,
            attempts ?? [CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Initiated, provider)]);
    }

    private static PaymentOrder CreateLaunchedOrder(DateTime? launchAt = null)
    {
        var order = CreateOrder();
        Assert.That(order.MarkAttemptLaunched(Attempt1Id, launchAt ?? Now.AddMinutes(1)), Is.True);
        return order;
    }

    private static PaymentOrder CreatePendingOrderWithTwoOpenAttempts()
    {
        var order = CreateLaunchedOrder(Now.AddMinutes(1));
        order.CreateNextAttempt(Attempt2Id, TokenHash2, Now.AddMinutes(7), Now.AddMinutes(2));
        return order;
    }

    private static PaymentOrder CreateSucceededOrder(DateTime? succeededAt = null)
    {
        var order = CreateOrder();
        order.MarkAttemptLaunched(Attempt1Id, Now.AddMinutes(1));
        order.ApplyVerifiedSuccess(Attempt1Id, "trx-1", "internal-1", succeededAt ?? Now.AddMinutes(2));
        return order;
    }

    private static PaymentOrder CreateExpiredOrder()
    {
        var order = CreateLaunchedOrder(Now.AddMinutes(1));
        order.Expire(ExpiresAt);
        return order;
    }

    private static PaymentOrder CreateCancelledOrder()
    {
        var order = CreateLaunchedOrder(Now.AddMinutes(1));
        order.Cancel(Now.AddMinutes(2));
        return order;
    }

    private static PaymentOrder CreateFailedOrder()
    {
        var order = CreateOrder();
        order.RecordAttemptTerminalFailure(Attempt1Id, "DECLINED", Now.AddMinutes(1));
        order.RecordOrderTerminalFailure(matchedAttemptId: null, "ORDER_TERMINAL", Now.AddMinutes(2));
        return order;
    }

    private static PaymentOrder CreateActiveReviewOrder(
        PaymentReviewReasonCode reason = PaymentReviewReasonCode.AmountMismatch)
    {
        var order = CreatePendingOrderWithTwoOpenAttempts();
        order.FlagRequiresReview(reason, Now.AddMinutes(3));
        return order;
    }

    private static PaymentOrder CreateOfflineResolvedOrder()
    {
        var order = CreateActiveReviewOrder(PaymentReviewReasonCode.LatePayment);
        order.ResolveReviewOffline("admin-1", "Manual refund completed", Now.AddMinutes(4));
        return order;
    }

    private static void AssertValidationFailed(Action action)
    {
        var exception = Assert.Throws<DomainValidationException>(() => action());
        Assert.That(exception!.ErrorCode, Is.EqualTo("VALIDATION_FAILED"));
    }

    private static void AssertInvalidState(Action action)
    {
        var exception = Assert.Throws<PaymentConflictException>(() => action());
        Assert.That(exception!.ErrorCode, Is.EqualTo("PAYMENT_INVALID_STATE"));
    }

    private static void AssertAttemptLimitReached(Action action)
    {
        var exception = Assert.Throws<PaymentConflictException>(() => action());
        Assert.That(exception!.ErrorCode, Is.EqualTo("PAYMENT_ATTEMPT_LIMIT_REACHED"));
    }

    // ----------------------------------------------------------------- creation (PAY-01 / T152-01)

    [Test]
    public void CreateRoomDeposit_ValidInputs_InitializesCreatedOrderAndFirstAttempt()
    {
        var order = CreateOrder();

        Assert.Multiple(() =>
        {
            Assert.That(order.Id, Is.EqualTo(OrderId));
            Assert.That(order.PayerUserId, Is.EqualTo(PayerId));
            Assert.That(order.RoomId, Is.EqualTo(RoomId));
            Assert.That(order.PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(order.AmountVnd, Is.EqualTo(AmountVnd));
            Assert.That(order.Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(order.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(order.IdempotencyKey, Is.EqualTo(IdempotencyKey));
            Assert.That(order.RequestFingerprint, Is.EqualTo(Fingerprint));
            Assert.That(order.AttemptCount, Is.EqualTo(1));
            Assert.That(order.ExpiresAtUtc, Is.EqualTo(ExpiresAt));
            Assert.That(order.SucceededAtUtc, Is.Null);
            Assert.That(order.CancelledAtUtc, Is.Null);
            Assert.That(order.ExpiredAtUtc, Is.Null);
            Assert.That(order.FailedAtUtc, Is.Null);
            Assert.That(order.ReviewReasonCode, Is.Null);
            Assert.That(order.ReviewedByUserId, Is.Null);
            Assert.That(order.ReviewedAtUtc, Is.Null);
            Assert.That(order.ReviewResolutionNote, Is.Null);
            Assert.That(order.CreatedAtUtc, Is.EqualTo(Now));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now));
            Assert.That(order.Version, Is.EqualTo(1));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("1"));
        });

        Assert.That(order.Attempts, Has.Count.EqualTo(1));
        var attempt = order.Attempts[0];
        Assert.Multiple(() =>
        {
            Assert.That(attempt.Id, Is.EqualTo(Attempt1Id));
            Assert.That(attempt.PaymentOrderId, Is.EqualTo(OrderId));
            Assert.That(attempt.AttemptNumber, Is.EqualTo(1));
            Assert.That(attempt.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(attempt.ProviderOrderRef, Is.EqualTo("RTR-abcdef012345-A1"));
            Assert.That(attempt.ProviderInternalOrderId, Is.Null);
            Assert.That(attempt.ProviderTransactionRef, Is.Null);
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(attempt.LaunchTokenHash, Is.EqualTo(TokenHash1));
            Assert.That(attempt.LaunchTokenExpiresAtUtc, Is.EqualTo(Now.AddMinutes(5)));
            Assert.That(attempt.LaunchedAtUtc, Is.Null);
            Assert.That(attempt.CompletedAtUtc, Is.Null);
            Assert.That(attempt.FailureCode, Is.Null);
            Assert.That(attempt.CreatedAtUtc, Is.EqualTo(Now));
        });
    }

    [Test]
    public void CreateRoomDeposit_TrimsIdempotencyKeyAndTextIds()
    {
        var order = CreateOrder(
            idempotencyKey: $"  {new string('k', 64)}  ",
            payerUserId: "  payer-1  ",
            roomId: "  room-1  ");

        Assert.Multiple(() =>
        {
            Assert.That(order.IdempotencyKey, Is.EqualTo(new string('k', 64)));
            Assert.That(order.PayerUserId, Is.EqualTo("payer-1"));
            Assert.That(order.RoomId, Is.EqualTo("room-1"));
        });
    }

    [Test]
    public void CreateRoomDeposit_NonUtcTimestamps_AreNormalizedToUtc()
    {
        var unspecifiedCreated = new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Unspecified);
        var unspecifiedTokenExpiry = unspecifiedCreated.AddMinutes(5);

        var order = CreateOrder(
            utcNow: unspecifiedCreated,
            launchTokenExpiresAtUtc: unspecifiedTokenExpiry);

        Assert.Multiple(() =>
        {
            Assert.That(order.CreatedAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedCreated, DateTimeKind.Utc)));
            Assert.That(order.CreatedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedCreated, DateTimeKind.Utc)));
            Assert.That(order.UpdatedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(order.ExpiresAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedCreated.AddMinutes(15), DateTimeKind.Utc)));
            Assert.That(order.ExpiresAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(order.Attempts[0].CreatedAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedCreated, DateTimeKind.Utc)));
            Assert.That(order.Attempts[0].CreatedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(order.Attempts[0].LaunchTokenExpiresAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedTokenExpiry, DateTimeKind.Utc)));
            Assert.That(order.Attempts[0].LaunchTokenExpiresAtUtc!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
        });
    }

    [Test]
    public void CreateRoomDeposit_LaunchTokenExpiresAtBounds_AreEnforced()
    {
        var atNow = CreateOrder(launchTokenExpiresAtUtc: Now);
        var atOrderExpiry = CreateOrder(launchTokenExpiresAtUtc: ExpiresAt);

        Assert.Multiple(() =>
        {
            Assert.That(atNow.Attempts[0].LaunchTokenExpiresAtUtc, Is.EqualTo(Now));
            Assert.That(atOrderExpiry.Attempts[0].LaunchTokenExpiresAtUtc, Is.EqualTo(ExpiresAt));
        });

        AssertValidationFailed(() => CreateOrder(launchTokenExpiresAtUtc: Now.AddTicks(-1)));
        AssertValidationFailed(() => CreateOrder(launchTokenExpiresAtUtc: ExpiresAt.AddTicks(1)));
    }

    [Test]
    public void CreateRoomDeposit_InvalidInputs_ThrowValidationFailed()
    {
        string[] invalidHex32 =
        [
            "",
            new string('a', 31),
            new string('a', 33),
            new string('A', 32),
            new string('g', 32)
        ];
        string[] invalidHex64 =
        [
            "",
            new string('a', 63),
            new string('a', 65),
            new string('A', 64),
            new string('g', 64)
        ];

        foreach (var invalidId in invalidHex32)
        {
            AssertValidationFailed(() => CreateOrder(id: invalidId));
        }

        AssertValidationFailed(() => PaymentOrder.CreateRoomDeposit(
            null!, PayerId, RoomId, AmountVnd, PaymentProvider.SepayGateway, IdempotencyKey, Fingerprint,
            Attempt1Id, TokenHash1, Now.AddMinutes(5), Now));

        AssertValidationFailed(() => PaymentOrder.CreateRoomDeposit(
            OrderId, null!, RoomId, AmountVnd, PaymentProvider.SepayGateway, IdempotencyKey, Fingerprint,
            Attempt1Id, TokenHash1, Now.AddMinutes(5), Now));
        AssertValidationFailed(() => PaymentOrder.CreateRoomDeposit(
            OrderId, PayerId, null!, AmountVnd, PaymentProvider.SepayGateway, IdempotencyKey, Fingerprint,
            Attempt1Id, TokenHash1, Now.AddMinutes(5), Now));

        foreach (var invalidTextId in new[] { "", "   " })
        {
            AssertValidationFailed(() => CreateOrder(payerUserId: invalidTextId));
            AssertValidationFailed(() => CreateOrder(roomId: invalidTextId));
        }

        AssertValidationFailed(() => CreateOrder(amountVnd: 0));
        AssertValidationFailed(() => CreateOrder(amountVnd: -1));
        AssertValidationFailed(() => CreateOrder(provider: (PaymentProvider)99));

        AssertValidationFailed(() => PaymentOrder.CreateRoomDeposit(
            OrderId, PayerId, RoomId, AmountVnd, PaymentProvider.SepayGateway, null!, Fingerprint,
            Attempt1Id, TokenHash1, Now.AddMinutes(5), Now));
        foreach (var invalidKey in new[] { "", "   ", new string('k', 65) })
        {
            AssertValidationFailed(() => CreateOrder(idempotencyKey: invalidKey));
        }

        foreach (var invalidFingerprint in invalidHex64)
        {
            AssertValidationFailed(() => CreateOrder(requestFingerprint: invalidFingerprint));
        }

        AssertValidationFailed(() => PaymentOrder.CreateRoomDeposit(
            OrderId, PayerId, RoomId, AmountVnd, PaymentProvider.SepayGateway, IdempotencyKey, null!,
            Attempt1Id, TokenHash1, Now.AddMinutes(5), Now));

        AssertValidationFailed(() => CreateOrder(firstAttemptId: "bad"));
        AssertValidationFailed(() => CreateOrder(firstAttemptId: new string('A', 32)));
        foreach (var invalidHash in invalidHex64)
        {
            AssertValidationFailed(() => CreateOrder(launchTokenHash: invalidHash));
        }
    }

    // ----------------------------------------------------------------- rehydrate / persistence

    [Test]
    public void Rehydrate_ValidActiveOrder_RoundTripsAllColumnsAndSetsLoadedVersion()
    {
        var attempt = CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Launched, launchedAtUtc: Now.AddMinutes(1));

        var order = RehydrateSample(
            status: PaymentOrderStatus.Pending,
            expiresAtUtc: ExpiresAt,
            createdAtUtc: Now,
            updatedAtUtc: Now.AddMinutes(1),
            version: 3,
            attempts: [attempt]);

        Assert.Multiple(() =>
        {
            Assert.That(order.Id, Is.EqualTo(OrderId));
            Assert.That(order.PayerUserId, Is.EqualTo(PayerId));
            Assert.That(order.RoomId, Is.EqualTo(RoomId));
            Assert.That(order.PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(order.AmountVnd, Is.EqualTo(AmountVnd));
            Assert.That(order.Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(order.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.IdempotencyKey, Is.EqualTo(IdempotencyKey));
            Assert.That(order.RequestFingerprint, Is.EqualTo(Fingerprint));
            Assert.That(order.AttemptCount, Is.EqualTo(1));
            Assert.That(order.ExpiresAtUtc, Is.EqualTo(ExpiresAt));
            Assert.That(order.SucceededAtUtc, Is.Null);
            Assert.That(order.CancelledAtUtc, Is.Null);
            Assert.That(order.ExpiredAtUtc, Is.Null);
            Assert.That(order.FailedAtUtc, Is.Null);
            Assert.That(order.ReviewReasonCode, Is.Null);
            Assert.That(order.ReviewedByUserId, Is.Null);
            Assert.That(order.ReviewedAtUtc, Is.Null);
            Assert.That(order.ReviewResolutionNote, Is.Null);
            Assert.That(order.CreatedAtUtc, Is.EqualTo(Now));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.Version, Is.EqualTo(3));
            Assert.That(order.LoadedVersion, Is.EqualTo(3));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("3"));
            Assert.That(order.Attempts, Has.Count.EqualTo(1));
            Assert.That(order.Attempts[0], Is.SameAs(attempt));
        });
    }

    [Test]
    public void Rehydrate_ReviewedSucceededOrder_NormalizesReviewerAndNote()
    {
        var attempt = CreateAttempt(
            Attempt1Id,
            1,
            PaymentAttemptStatus.Succeeded,
            launchedAtUtc: Now.AddMinutes(1),
            completedAtUtc: Now.AddMinutes(2),
            providerTransactionRef: "trx-1");

        var order = RehydrateSample(
            status: PaymentOrderStatus.Succeeded,
            succeededAtUtc: Now.AddMinutes(2),
            reviewReasonCode: PaymentReviewReasonCode.LatePayment,
            reviewedByUserId: "  admin-1  ",
            reviewedAtUtc: Now.AddMinutes(3),
            reviewResolutionNote: "  Verified late payment  ",
            updatedAtUtc: Now.AddMinutes(3),
            version: 4,
            attempts: [attempt]);

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(order.SucceededAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.LatePayment));
            Assert.That(order.ReviewedByUserId, Is.EqualTo("admin-1"));
            Assert.That(order.ReviewedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.ReviewResolutionNote, Is.EqualTo("Verified late payment"));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.LoadedVersion, Is.EqualTo(4));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
        });
    }

    [Test]
    public void Rehydrate_NonUtcTimestamps_AreNormalizedToUtc()
    {
        var unspecifiedCreated = new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Unspecified);
        var unspecifiedUpdated = unspecifiedCreated.AddMinutes(1);

        var order = RehydrateSample(
            createdAtUtc: unspecifiedCreated,
            updatedAtUtc: unspecifiedUpdated,
            expiresAtUtc: unspecifiedCreated.AddMinutes(15),
            attempts: [CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Initiated)]);

        Assert.Multiple(() =>
        {
            Assert.That(order.CreatedAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedCreated, DateTimeKind.Utc)));
            Assert.That(order.CreatedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedUpdated, DateTimeKind.Utc)));
            Assert.That(order.UpdatedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(order.ExpiresAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedCreated.AddMinutes(15), DateTimeKind.Utc)));
            Assert.That(order.ExpiresAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
        });
    }

    [Test]
    public void Rehydrate_ResolvedOfflineWithBoundaryNotes_IsAccepted()
    {
        var attempt = CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Launched, launchedAtUtc: Now.AddMinutes(1));

        var minNoteOrder = RehydrateSample(
            status: PaymentOrderStatus.ResolvedOffline,
            reviewReasonCode: PaymentReviewReasonCode.LatePayment,
            reviewedByUserId: "admin-1",
            reviewedAtUtc: Now.AddMinutes(1),
            reviewResolutionNote: "12345",
            attempts: [attempt]);
        var maxNoteOrder = RehydrateSample(
            status: PaymentOrderStatus.ResolvedOffline,
            reviewReasonCode: PaymentReviewReasonCode.TransactionVoid,
            reviewedByUserId: "admin-1",
            reviewedAtUtc: Now.AddMinutes(1),
            reviewResolutionNote: new string('n', 500),
            attempts: [attempt]);

        Assert.Multiple(() =>
        {
            Assert.That(minNoteOrder.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(minNoteOrder.ReviewResolutionNote, Is.EqualTo("12345"));
            Assert.That(maxNoteOrder.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(maxNoteOrder.ReviewResolutionNote, Has.Length.EqualTo(500));
        });
    }

    [Test]
    public void Rehydrate_InvalidCoreFields_ThrowValidationFailed()
    {
        AssertValidationFailed(() => RehydrateSample(id: "bad"));
        AssertValidationFailed(() => RehydrateSample(payerUserId: "   "));
        AssertValidationFailed(() => RehydrateSample(roomId: ""));
        AssertValidationFailed(() => RehydrateSample(purposeType: (PaymentPurposeType)99));
        AssertValidationFailed(() => RehydrateSample(amountVnd: 0));
        AssertValidationFailed(() => RehydrateSample(amountVnd: -100));
        AssertValidationFailed(() => RehydrateSample(currency: (PaymentCurrency)99));
        AssertValidationFailed(() => RehydrateSample(provider: (PaymentProvider)99));
        AssertValidationFailed(() => RehydrateSample(status: (PaymentOrderStatus)99));
        AssertValidationFailed(() => RehydrateSample(idempotencyKey: ""));
        AssertValidationFailed(() => RehydrateSample(idempotencyKey: new string('k', 65)));
        AssertValidationFailed(() => RehydrateSample(requestFingerprint: "bad"));
        AssertValidationFailed(() => RehydrateSample(attemptCount: 0));
        AssertValidationFailed(() => RehydrateSample(attemptCount: 4));
        AssertValidationFailed(() => RehydrateSample(version: 0));
    }

    [Test]
    public void Rehydrate_InvalidExpiresAtInvariant_ThrowsValidationFailed()
    {
        AssertValidationFailed(() => RehydrateSample(expiresAtUtc: Now.AddMinutes(14)));
        AssertValidationFailed(() => RehydrateSample(expiresAtUtc: Now.AddMinutes(16)));
    }

    [Test]
    public void Rehydrate_InvalidStatusAndReviewInvariants_ThrowValidationFailed()
    {
        var openAttempt = CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Launched, launchedAtUtc: Now.AddMinutes(1));
        var succeededAttempt = CreateAttempt(
            Attempt1Id,
            1,
            PaymentAttemptStatus.Succeeded,
            launchedAtUtc: Now.AddMinutes(1),
            completedAtUtc: Now.AddMinutes(2),
            providerTransactionRef: "trx-1");

        // Active orders cannot carry terminal timestamps or review metadata.
        AssertValidationFailed(() => RehydrateSample(succeededAtUtc: Now.AddMinutes(1)));
        AssertValidationFailed(() => RehydrateSample(failedAtUtc: Now.AddMinutes(1)));
        AssertValidationFailed(() => RehydrateSample(reviewReasonCode: PaymentReviewReasonCode.AmountMismatch));
        AssertValidationFailed(() => RehydrateSample(reviewedByUserId: "admin-1", reviewedAtUtc: Now.AddMinutes(1)));
        AssertValidationFailed(() => RehydrateSample(reviewResolutionNote: "note"));

        // Terminal non-review states require exactly their own timestamp and no review metadata.
        AssertValidationFailed(() => RehydrateSample(status: PaymentOrderStatus.Failed));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.Failed,
            failedAtUtc: Now.AddMinutes(1),
            cancelledAtUtc: Now.AddMinutes(1)));
        AssertValidationFailed(() => RehydrateSample(status: PaymentOrderStatus.Cancelled));
        AssertValidationFailed(() => RehydrateSample(status: PaymentOrderStatus.Expired));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.Cancelled,
            cancelledAtUtc: Now.AddMinutes(1),
            reviewReasonCode: PaymentReviewReasonCode.LatePayment));

        // RequiresReview requires a reason and forbids resolution metadata.
        AssertValidationFailed(() => RehydrateSample(status: PaymentOrderStatus.RequiresReview, attempts: [openAttempt]));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.RequiresReview,
            reviewReasonCode: (PaymentReviewReasonCode)99,
            attempts: [openAttempt]));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.RequiresReview,
            reviewReasonCode: PaymentReviewReasonCode.LatePayment,
            reviewedByUserId: "admin-1",
            reviewedAtUtc: Now.AddMinutes(1),
            attempts: [openAttempt]));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.RequiresReview,
            reviewReasonCode: PaymentReviewReasonCode.LatePayment,
            reviewResolutionNote: "note",
            attempts: [openAttempt]));

        // ResolvedOffline requires reason, reviewer pair and a 5..500 note.
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.ResolvedOffline,
            reviewedByUserId: "admin-1",
            reviewedAtUtc: Now.AddMinutes(1),
            reviewResolutionNote: "12345"));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.ResolvedOffline,
            reviewReasonCode: PaymentReviewReasonCode.LatePayment,
            reviewedByUserId: "admin-1",
            reviewResolutionNote: "12345"));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.ResolvedOffline,
            reviewReasonCode: PaymentReviewReasonCode.LatePayment,
            reviewedByUserId: "admin-1",
            reviewedAtUtc: Now.AddMinutes(1),
            reviewResolutionNote: "1234"));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.ResolvedOffline,
            reviewReasonCode: PaymentReviewReasonCode.LatePayment,
            reviewedByUserId: "admin-1",
            reviewedAtUtc: Now.AddMinutes(1),
            reviewResolutionNote: new string('n', 501)));

        // Succeeded requires SucceededAtUtc and coherent optional review resolution metadata.
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.Succeeded,
            attempts: [succeededAttempt]));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.Succeeded,
            succeededAtUtc: Now.AddMinutes(2),
            reviewReasonCode: PaymentReviewReasonCode.LatePayment,
            reviewedByUserId: "admin-1",
            attempts: [succeededAttempt]));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.Succeeded,
            succeededAtUtc: Now.AddMinutes(2),
            reviewReasonCode: PaymentReviewReasonCode.LatePayment,
            reviewedAtUtc: Now.AddMinutes(3),
            attempts: [succeededAttempt]));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.Succeeded,
            succeededAtUtc: Now.AddMinutes(2),
            reviewedByUserId: "admin-1",
            reviewedAtUtc: Now.AddMinutes(3),
            attempts: [succeededAttempt]));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.Succeeded,
            succeededAtUtc: Now.AddMinutes(2),
            reviewReasonCode: PaymentReviewReasonCode.LatePayment,
            attempts: [succeededAttempt]));
        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.Succeeded,
            succeededAtUtc: Now.AddMinutes(2),
            reviewResolutionNote: "note",
            attempts: [succeededAttempt]));
    }

    [Test]
    public void Rehydrate_InvalidAttempts_ThrowValidationFailed()
    {
        AssertValidationFailed(() => PaymentOrder.Rehydrate(
            OrderId, PayerId, RoomId, PaymentPurposeType.RoomDeposit, AmountVnd, PaymentCurrency.VND,
            PaymentProvider.SepayGateway, PaymentOrderStatus.Created, IdempotencyKey, Fingerprint, 1,
            ExpiresAt, null, null, null, null, null, null, null, null, Now, Now, 1, null!));

        AssertValidationFailed(() => RehydrateSample(attempts: []));

        var attempt2 = CreateAttempt(Attempt2Id, 2, PaymentAttemptStatus.Initiated);
        AssertValidationFailed(() => RehydrateSample(
            attemptCount: 1,
            attempts: [CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Initiated), attempt2]));

        AssertValidationFailed(() => RehydrateSample(
            attempts: [CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Initiated, orderId: OtherOrderId)]));

        AssertValidationFailed(() => RehydrateSample(
            attemptCount: 2,
            attempts:
            [
                CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Initiated),
                CreateAttempt(Attempt2Id, 1, PaymentAttemptStatus.Initiated)
            ]));

        AssertValidationFailed(() => RehydrateSample(
            attemptCount: 2,
            attempts:
            [
                CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Initiated),
                CreateAttempt(Attempt2Id, 3, PaymentAttemptStatus.Initiated)
            ]));

        AssertValidationFailed(() => RehydrateSample(
            attemptCount: 2,
            attempts:
            [
                CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Initiated),
                CreateAttempt(Attempt1Id, 2, PaymentAttemptStatus.Initiated)
            ]));

        AssertValidationFailed(() => RehydrateSample(
            attempts: [CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Initiated, provider: PaymentProvider.Mock)]));

        AssertValidationFailed(() => RehydrateSample(attempts: [null!]));

        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.Failed,
            failedAtUtc: Now.AddMinutes(1),
            attempts: [CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Initiated)]));

        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.Succeeded,
            succeededAtUtc: Now.AddMinutes(2),
            attempts:
            [
                CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Expired, completedAtUtc: Now.AddMinutes(2))
            ]));

        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.Succeeded,
            succeededAtUtc: Now.AddMinutes(2),
            attemptCount: 2,
            attempts:
            [
                CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Succeeded, completedAtUtc: Now.AddMinutes(2), providerTransactionRef: "trx-1"),
                CreateAttempt(Attempt2Id, 2, PaymentAttemptStatus.Succeeded, completedAtUtc: Now.AddMinutes(2), providerTransactionRef: "trx-2")
            ]));

        AssertValidationFailed(() => RehydrateSample(
            status: PaymentOrderStatus.Created,
            attempts:
            [
                CreateAttempt(Attempt1Id, 1, PaymentAttemptStatus.Succeeded, completedAtUtc: Now.AddMinutes(2), providerTransactionRef: "trx-1")
            ]));
    }

    [Test]
    public void MarkPersisted_SyncsLoadedVersionToCurrentVersion()
    {
        var order = CreateOrder();
        Assert.That(order.MarkAttemptLaunched(Attempt1Id, Now.AddMinutes(1)), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(order.Version, Is.EqualTo(2));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("2"));
        });

        order.MarkPersisted();

        Assert.Multiple(() =>
        {
            Assert.That(order.LoadedVersion, Is.EqualTo(2));
            Assert.That(order.Version, Is.EqualTo(2));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("2"));
        });
    }

    // ----------------------------------------------------------------- MarkAttemptLaunched

    [Test]
    public void MarkAttemptLaunched_InitiatedAttemptOnCreatedOrder_AdvancesToPendingAndIncrementsVersion()
    {
        var order = CreateOrder();

        var changed = order.MarkAttemptLaunched(Attempt1Id, Now.AddMinutes(1));

        Assert.That(changed, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.Version, Is.EqualTo(2));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("2"));
        });
        var attempt = order.Attempts[0];
        Assert.Multiple(() =>
        {
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(attempt.LaunchedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(attempt.CompletedAtUtc, Is.Null);
        });
    }

    [Test]
    public void MarkAttemptLaunched_AlreadyLaunchedAttemptOnPendingOrder_ReturnsFalseWithoutChangingState()
    {
        var order = CreateLaunchedOrder(Now.AddMinutes(1));

        var changed = order.MarkAttemptLaunched(Attempt1Id, Now.AddMinutes(2));

        Assert.Multiple(() =>
        {
            Assert.That(changed, Is.False);
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.Version, Is.EqualTo(2));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("2"));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(order.Attempts[0].LaunchedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
        });
    }

    [Test]
    public void MarkAttemptLaunched_InitiatedAttemptOnPendingOrder_LaunchesWithoutChangingPendingAndIncrementsVersion()
    {
        var order = CreatePendingOrderWithTwoOpenAttempts();

        var changed = order.MarkAttemptLaunched(Attempt2Id, Now.AddMinutes(3));

        Assert.That(changed, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(order.Attempts[1].LaunchedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
        });
    }

    [Test]
    public void MarkAttemptLaunched_AtOrAfterExpiry_ThrowsPaymentInvalidState()
    {
        var createdOrder = CreateOrder();
        AssertInvalidState(() => createdOrder.MarkAttemptLaunched(Attempt1Id, ExpiresAt));
        Assert.Multiple(() =>
        {
            Assert.That(createdOrder.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(createdOrder.Version, Is.EqualTo(1));
            Assert.That(createdOrder.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
        });

        var launchedOrder = CreateLaunchedOrder();
        AssertInvalidState(() => launchedOrder.MarkAttemptLaunched(Attempt1Id, ExpiresAt));
        AssertInvalidState(() => launchedOrder.MarkAttemptLaunched(Attempt1Id, ExpiresAt.AddMinutes(1)));
        Assert.Multiple(() =>
        {
            Assert.That(launchedOrder.Version, Is.EqualTo(2));
            Assert.That(launchedOrder.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(launchedOrder.Attempts[0].LaunchedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
        });
    }

    [Test]
    public void MarkAttemptLaunched_MissingAttemptOrInvalidState_ThrowsPaymentInvalidState()
    {
        var order = CreateOrder();
        AssertInvalidState(() => order.MarkAttemptLaunched("99999999999999999999999999999999", Now.AddMinutes(1)));
        AssertInvalidState(() => order.MarkAttemptLaunched(" ", Now.AddMinutes(1)));

        var failedAttemptOrder = CreateOrder();
        failedAttemptOrder.RecordAttemptTerminalFailure(Attempt1Id, "DECLINED", Now.AddMinutes(1));
        AssertInvalidState(() => failedAttemptOrder.MarkAttemptLaunched(Attempt1Id, Now.AddMinutes(2)));

        var succeededOrder = CreateSucceededOrder();
        AssertInvalidState(() => succeededOrder.MarkAttemptLaunched(Attempt1Id, Now.AddMinutes(3)));

        var cancelledOrder = CreateCancelledOrder();
        AssertInvalidState(() => cancelledOrder.MarkAttemptLaunched(Attempt1Id, Now.AddMinutes(3)));

        Assert.Multiple(() =>
        {
            Assert.That(failedAttemptOrder.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(failedAttemptOrder.Version, Is.EqualTo(1));
            Assert.That(succeededOrder.Version, Is.EqualTo(3));
            Assert.That(cancelledOrder.Version, Is.EqualTo(3));
        });
    }

    // ----------------------------------------------------------------- CreateNextAttempt

    [Test]
    public void CreateNextAttempt_FromCreatedOrder_AddsInitiatedAttemptAndAdvancesToPending()
    {
        var order = CreateOrder();

        var secondAttempt = order.CreateNextAttempt(Attempt2Id, TokenHash2, Now.AddMinutes(5), Now.AddMinutes(1));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.AttemptCount, Is.EqualTo(2));
            Assert.That(order.Version, Is.EqualTo(2));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("2"));
            Assert.That(order.Attempts, Has.Count.EqualTo(2));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(order.Attempts[0].AttemptNumber, Is.EqualTo(1));
        });

        Assert.Multiple(() =>
        {
            Assert.That(secondAttempt.Id, Is.EqualTo(Attempt2Id));
            Assert.That(secondAttempt.PaymentOrderId, Is.EqualTo(OrderId));
            Assert.That(secondAttempt.AttemptNumber, Is.EqualTo(2));
            Assert.That(secondAttempt.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(secondAttempt.ProviderOrderRef, Is.EqualTo("RTR-abcdef012345-A2"));
            Assert.That(secondAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(secondAttempt.LaunchTokenHash, Is.EqualTo(TokenHash2));
            Assert.That(secondAttempt.LaunchTokenExpiresAtUtc, Is.EqualTo(Now.AddMinutes(5)));
            Assert.That(secondAttempt.CreatedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(secondAttempt.ProviderInternalOrderId, Is.Null);
            Assert.That(secondAttempt.ProviderTransactionRef, Is.Null);
            Assert.That(secondAttempt.LaunchedAtUtc, Is.Null);
            Assert.That(secondAttempt.CompletedAtUtc, Is.Null);
            Assert.That(secondAttempt.FailureCode, Is.Null);
            Assert.That(order.Attempts[1], Is.SameAs(secondAttempt));
        });
    }

    [Test]
    public void CreateNextAttempt_FromPendingOrder_AllowsThreeAttemptsThenThrowsAttemptLimitReached()
    {
        var order = CreateLaunchedOrder(Now.AddMinutes(1));

        var secondAttempt = order.CreateNextAttempt(Attempt2Id, TokenHash2, Now.AddMinutes(7), Now.AddMinutes(2));
        var thirdAttempt = order.CreateNextAttempt(Attempt3Id, TokenHash3, Now.AddMinutes(8), Now.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.AttemptCount, Is.EqualTo(3));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.Attempts, Has.Count.EqualTo(3));
            Assert.That(secondAttempt.ProviderOrderRef, Is.EqualTo("RTR-abcdef012345-A2"));
            Assert.That(thirdAttempt.ProviderOrderRef, Is.EqualTo("RTR-abcdef012345-A3"));
            Assert.That(thirdAttempt.AttemptNumber, Is.EqualTo(3));
        });

        AssertAttemptLimitReached(() => order.CreateNextAttempt(
            Attempt4Id, TokenHash4, Now.AddMinutes(9), Now.AddMinutes(4)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.AttemptCount, Is.EqualTo(3));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Attempts, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public void CreateNextAttempt_TerminalOrExpiredOrder_ThrowsPaymentInvalidState()
    {
        var cancelledOrder = CreateCancelledOrder();
        AssertInvalidState(() => cancelledOrder.CreateNextAttempt(Attempt2Id, TokenHash2, Now.AddMinutes(7), Now.AddMinutes(3)));

        var expiredOrder = CreateExpiredOrder();
        AssertInvalidState(() => expiredOrder.CreateNextAttempt(Attempt2Id, TokenHash2, ExpiresAt, ExpiresAt));

        var orderWithThreeAttempts = CreateLaunchedOrder(Now.AddMinutes(1));
        orderWithThreeAttempts.CreateNextAttempt(Attempt2Id, TokenHash2, Now.AddMinutes(7), Now.AddMinutes(2));
        orderWithThreeAttempts.CreateNextAttempt(Attempt3Id, TokenHash3, Now.AddMinutes(8), Now.AddMinutes(3));
        orderWithThreeAttempts.Expire(ExpiresAt);
        AssertInvalidState(() => orderWithThreeAttempts.CreateNextAttempt(
            Attempt4Id, TokenHash4, ExpiresAt, ExpiresAt));

        Assert.Multiple(() =>
        {
            Assert.That(cancelledOrder.Version, Is.EqualTo(3));
            Assert.That(expiredOrder.Version, Is.EqualTo(3));
            Assert.That(orderWithThreeAttempts.Status, Is.EqualTo(PaymentOrderStatus.Expired));
            Assert.That(orderWithThreeAttempts.AttemptCount, Is.EqualTo(3));
            Assert.That(orderWithThreeAttempts.Attempts, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public void CreateNextAttempt_InvalidNewAttemptInputs_ThrowValidationFailedWithoutMutation()
    {
        var order = CreateOrder();

        AssertValidationFailed(() => order.CreateNextAttempt(Attempt1Id, TokenHash2, Now.AddMinutes(5), Now.AddMinutes(1)));
        AssertValidationFailed(() => order.CreateNextAttempt("bad", TokenHash2, Now.AddMinutes(5), Now.AddMinutes(1)));
        AssertValidationFailed(() => order.CreateNextAttempt(Attempt2Id, "bad", Now.AddMinutes(5), Now.AddMinutes(1)));
        AssertValidationFailed(() => order.CreateNextAttempt(Attempt2Id, TokenHash2, Now.AddTicks(-1), Now));
        AssertValidationFailed(() => order.CreateNextAttempt(Attempt2Id, TokenHash2, ExpiresAt.AddTicks(1), Now.AddMinutes(1)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(order.AttemptCount, Is.EqualTo(1));
            Assert.That(order.Attempts, Has.Count.EqualTo(1));
            Assert.That(order.Version, Is.EqualTo(1));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now));
        });
    }

    // ----------------------------------------------------------------- ApplyVerifiedSuccess

    [Test]
    public void ApplyVerifiedSuccess_FromCreatedOrder_MarksOrderAndMatchedInitiatedAttemptSucceeded()
    {
        var order = CreateOrder();

        order.ApplyVerifiedSuccess(Attempt1Id, "  trx-created  ", null, Now.AddMinutes(1));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(order.SucceededAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.Version, Is.EqualTo(2));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("2"));
            Assert.That(order.ReviewReasonCode, Is.Null);
            Assert.That(order.ReviewedByUserId, Is.Null);
            Assert.That(order.FailedAtUtc, Is.Null);
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(order.Attempts[0].ProviderTransactionRef, Is.EqualTo("trx-created"));
            Assert.That(order.Attempts[0].ProviderInternalOrderId, Is.Null);
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
        });
    }

    [Test]
    public void ApplyVerifiedSuccess_FromPendingOrderWithMultipleAttempts_ExpiresOtherOpenAttempts()
    {
        var order = CreatePendingOrderWithTwoOpenAttempts();

        order.ApplyVerifiedSuccess(Attempt1Id, "trx-1", "internal-1", Now.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(order.SucceededAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.Attempts, Has.Count.EqualTo(2));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(order.Attempts[0].ProviderTransactionRef, Is.EqualTo("trx-1"));
            Assert.That(order.Attempts[0].ProviderInternalOrderId, Is.EqualTo("internal-1"));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
        });
    }

    [Test]
    public void ApplyVerifiedSuccess_BlankProviderTransactionRef_ThrowsValidationFailed()
    {
        var order = CreateOrder();

        AssertValidationFailed(() => order.ApplyVerifiedSuccess(Attempt1Id, null!, null, Now.AddMinutes(1)));
        AssertValidationFailed(() => order.ApplyVerifiedSuccess(Attempt1Id, "", null, Now.AddMinutes(1)));
        AssertValidationFailed(() => order.ApplyVerifiedSuccess(Attempt1Id, "   ", null, Now.AddMinutes(1)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(order.Version, Is.EqualTo(1));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
        });
    }

    [Test]
    public void ApplyVerifiedSuccess_InvalidOrderOrAttemptState_ThrowsPaymentInvalidState()
    {
        var succeededOrder = CreateSucceededOrder();
        AssertInvalidState(() => succeededOrder.ApplyVerifiedSuccess(Attempt1Id, "trx-2", null, Now.AddMinutes(3)));

        var cancelledOrder = CreateCancelledOrder();
        AssertInvalidState(() => cancelledOrder.ApplyVerifiedSuccess(Attempt1Id, "trx-2", null, Now.AddMinutes(3)));

        var expiredOrder = CreateExpiredOrder();
        AssertInvalidState(() => expiredOrder.ApplyVerifiedSuccess(Attempt1Id, "trx-2", null, Now.AddMinutes(16)));

        var failedOrder = CreateFailedOrder();
        AssertInvalidState(() => failedOrder.ApplyVerifiedSuccess(Attempt1Id, "trx-2", null, Now.AddMinutes(3)));

        var activeOrder = CreateOrder();
        AssertInvalidState(() => activeOrder.ApplyVerifiedSuccess("99999999999999999999999999999999", "trx", null, Now.AddMinutes(1)));
        activeOrder.RecordAttemptTerminalFailure(Attempt1Id, "DECLINED", Now.AddMinutes(1));
        AssertInvalidState(() => activeOrder.ApplyVerifiedSuccess(Attempt1Id, "trx", null, Now.AddMinutes(2)));

        Assert.Multiple(() =>
        {
            Assert.That(activeOrder.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(activeOrder.Version, Is.EqualTo(1));
            Assert.That(activeOrder.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Failed));
        });
    }

    // ----------------------------------------------------------------- RecordAttemptTerminalFailure

    [Test]
    public void RecordAttemptTerminalFailure_FirstAttempt_OnlyMarksAttemptFailedAndLeavesOrderUnchanged()
    {
        var order = CreateOrder();

        order.RecordAttemptTerminalFailure(Attempt1Id, "  PROVIDER_DECLINED  ", Now.AddMinutes(1));

        Assert.Multiple(() =>
        {
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(order.Attempts[0].FailureCode, Is.EqualTo("PROVIDER_DECLINED"));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(order.FailedAtUtc, Is.Null);
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now));
            Assert.That(order.Version, Is.EqualTo(1));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("1"));
            Assert.That(order.AttemptCount, Is.EqualTo(1));
        });

        // BR-PAY-07: the hold continues and the student may retry.
        var secondAttempt = order.CreateNextAttempt(Attempt2Id, TokenHash2, Now.AddMinutes(6), Now.AddMinutes(2));
        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.AttemptCount, Is.EqualTo(2));
            Assert.That(order.Version, Is.EqualTo(2));
            Assert.That(secondAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
        });
    }

    [Test]
    public void RecordAttemptTerminalFailure_SecondAttempt_LeavesOrderPendingAndAllowsThirdAttempt()
    {
        var order = CreatePendingOrderWithTwoOpenAttempts();

        order.RecordAttemptTerminalFailure(Attempt2Id, "DECLINED_2", Now.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.FailedAtUtc, Is.Null);
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.Version, Is.EqualTo(3));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("3"));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(order.Attempts[0].LaunchedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.Null);
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(order.Attempts[1].FailureCode, Is.EqualTo("DECLINED_2"));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
        });

        var thirdAttempt = order.CreateNextAttempt(Attempt3Id, TokenHash3, Now.AddMinutes(8), Now.AddMinutes(4));
        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.AttemptCount, Is.EqualTo(3));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(thirdAttempt.AttemptNumber, Is.EqualTo(3));
        });
    }

    [Test]
    public void RecordAttemptTerminalFailure_ThirdAttempt_FailsOrderAndExpiresOtherOpenAttempts()
    {
        var order = CreateLaunchedOrder(Now.AddMinutes(1));
        order.CreateNextAttempt(Attempt2Id, TokenHash2, Now.AddMinutes(7), Now.AddMinutes(2));
        order.CreateNextAttempt(Attempt3Id, TokenHash3, Now.AddMinutes(8), Now.AddMinutes(3));

        order.RecordAttemptTerminalFailure(Attempt3Id, "FINAL_FAILED", Now.AddMinutes(4));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Failed));
            Assert.That(order.FailedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Version, Is.EqualTo(5));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("5"));
            Assert.That(order.SucceededAtUtc, Is.Null);
            Assert.That(order.AttemptCount, Is.EqualTo(3));
            Assert.That(order.Attempts, Has.Count.EqualTo(3));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Attempts[2].Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(order.Attempts[2].FailureCode, Is.EqualTo("FINAL_FAILED"));
            Assert.That(order.Attempts[2].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
        });
    }

    [Test]
    public void RecordAttemptTerminalFailure_InvalidState_ThrowsPaymentInvalidState()
    {
        var order = CreateOrder();
        AssertInvalidState(() => order.RecordAttemptTerminalFailure("99999999999999999999999999999999", "FAIL", Now.AddMinutes(1)));

        order.RecordAttemptTerminalFailure(Attempt1Id, "DECLINED", Now.AddMinutes(1));
        AssertInvalidState(() => order.RecordAttemptTerminalFailure(Attempt1Id, "DECLINED_AGAIN", Now.AddMinutes(2)));

        var succeededOrder = CreateSucceededOrder();
        AssertInvalidState(() => succeededOrder.RecordAttemptTerminalFailure(Attempt1Id, "FAIL", Now.AddMinutes(3)));

        var failedOrder = CreateFailedOrder();
        AssertInvalidState(() => failedOrder.RecordAttemptTerminalFailure(Attempt1Id, "FAIL", Now.AddMinutes(3)));

        var cancelledOrder = CreateCancelledOrder();
        AssertInvalidState(() => cancelledOrder.RecordAttemptTerminalFailure(Attempt1Id, "FAIL", Now.AddMinutes(3)));

        var expiredOrder = CreateExpiredOrder();
        AssertInvalidState(() => expiredOrder.RecordAttemptTerminalFailure(Attempt1Id, "FAIL", Now.AddMinutes(16)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(order.Version, Is.EqualTo(1));
            Assert.That(order.Attempts[0].FailureCode, Is.EqualTo("DECLINED"));
            Assert.That(succeededOrder.Version, Is.EqualTo(3));
            Assert.That(failedOrder.Version, Is.EqualTo(2));
            Assert.That(cancelledOrder.Version, Is.EqualTo(3));
            Assert.That(expiredOrder.Version, Is.EqualTo(3));
        });
    }

    // ----------------------------------------------------------------- RecordOrderTerminalFailure

    [Test]
    public void RecordOrderTerminalFailure_WithMatchedAttempt_MarksOrderAndMatchedAttemptFailedAndExpiresOthers()
    {
        var order = CreatePendingOrderWithTwoOpenAttempts();

        order.RecordOrderTerminalFailure(Attempt2Id, "  ORDER_DECLINED  ", Now.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Failed));
            Assert.That(order.FailedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("4"));
            Assert.That(order.SucceededAtUtc, Is.Null);
            Assert.That(order.AttemptCount, Is.EqualTo(2));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(order.Attempts[1].FailureCode, Is.EqualTo("ORDER_DECLINED"));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
        });
    }

    [Test]
    public void RecordOrderTerminalFailure_WithoutMatchedAttempt_ExpiresOpenAttemptsAndKeepsFailedHistory()
    {
        var order = CreatePendingOrderWithTwoOpenAttempts();
        order.RecordAttemptTerminalFailure(Attempt2Id, "ATTEMPT_FAILED", Now.AddMinutes(3));

        order.RecordOrderTerminalFailure(matchedAttemptId: null, "ORDER_TERMINAL", Now.AddMinutes(4));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Failed));
            Assert.That(order.FailedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(order.Attempts[1].FailureCode, Is.EqualTo("ATTEMPT_FAILED"));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
        });
    }

    [Test]
    public void RecordOrderTerminalFailure_InvalidMatchedAttemptOrState_ThrowsPaymentInvalidState()
    {
        var order = CreateOrder();
        AssertInvalidState(() => order.RecordOrderTerminalFailure("99999999999999999999999999999999", "FAIL", Now.AddMinutes(1)));
        AssertInvalidState(() => order.RecordOrderTerminalFailure("", "FAIL", Now.AddMinutes(1)));
        AssertInvalidState(() => order.RecordOrderTerminalFailure("   ", "FAIL", Now.AddMinutes(1)));

        order.RecordAttemptTerminalFailure(Attempt1Id, "DECLINED", Now.AddMinutes(1));
        AssertInvalidState(() => order.RecordOrderTerminalFailure(Attempt1Id, "FAIL", Now.AddMinutes(2)));
        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(order.FailedAtUtc, Is.Null);
            Assert.That(order.Version, Is.EqualTo(1));
        });

        var succeededOrder = CreateSucceededOrder();
        AssertInvalidState(() => succeededOrder.RecordOrderTerminalFailure(Attempt1Id, "FAIL", Now.AddMinutes(3)));
        AssertInvalidState(() => succeededOrder.RecordOrderTerminalFailure(null, "FAIL", Now.AddMinutes(3)));
        Assert.That(succeededOrder.Version, Is.EqualTo(3));
    }

    // ----------------------------------------------------------------- Cancel / Expire

    [Test]
    public void Cancel_ActiveOrder_CancelsOrderAndExpiresOpenAttempts()
    {
        var order = CreatePendingOrderWithTwoOpenAttempts();

        order.Cancel(Now.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
            Assert.That(order.CancelledAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("4"));
            Assert.That(order.SucceededAtUtc, Is.Null);
            Assert.That(order.ExpiredAtUtc, Is.Null);
            Assert.That(order.FailedAtUtc, Is.Null);
            Assert.That(order.AttemptCount, Is.EqualTo(2));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
        });
    }

    [Test]
    public void Cancel_CreatedOrder_CancelsAndExpiresFirstAttempt()
    {
        var order = CreateOrder();

        order.Cancel(Now.AddMinutes(1));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
            Assert.That(order.CancelledAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.Version, Is.EqualTo(2));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
        });
    }

    [Test]
    public void Cancel_TerminalOrder_ThrowsPaymentInvalidState()
    {
        var succeededOrder = CreateSucceededOrder();
        AssertInvalidState(() => succeededOrder.Cancel(Now.AddMinutes(3)));

        var expiredOrder = CreateExpiredOrder();
        AssertInvalidState(() => expiredOrder.Cancel(ExpiresAt));

        var failedOrder = CreateFailedOrder();
        AssertInvalidState(() => failedOrder.Cancel(Now.AddMinutes(3)));

        var cancelledOrder = CreateCancelledOrder();
        AssertInvalidState(() => cancelledOrder.Cancel(Now.AddMinutes(3)));

        Assert.Multiple(() =>
        {
            Assert.That(succeededOrder.Version, Is.EqualTo(3));
            Assert.That(expiredOrder.Version, Is.EqualTo(3));
            Assert.That(failedOrder.Version, Is.EqualTo(2));
            Assert.That(cancelledOrder.Version, Is.EqualTo(3));
        });
    }

    [Test]
    public void Expire_ActiveOrderAtExactExpiryBoundary_ExpiresOrderAndOpenAttempts()
    {
        var order = CreatePendingOrderWithTwoOpenAttempts();

        order.Expire(ExpiresAt);

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Expired));
            Assert.That(order.ExpiredAtUtc, Is.EqualTo(ExpiresAt));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(ExpiresAt));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("4"));
            Assert.That(order.SucceededAtUtc, Is.Null);
            Assert.That(order.CancelledAtUtc, Is.Null);
            Assert.That(order.FailedAtUtc, Is.Null);
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(ExpiresAt));
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.EqualTo(ExpiresAt));
        });
    }

    [Test]
    public void Expire_BeforeExpiry_ThrowsPaymentInvalidState()
    {
        var order = CreateLaunchedOrder(Now.AddMinutes(1));

        AssertInvalidState(() => order.Expire(ExpiresAt.AddTicks(-1)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.ExpiredAtUtc, Is.Null);
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.Version, Is.EqualTo(2));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.Null);
        });
    }

    [Test]
    public void Expire_TerminalOrder_ThrowsPaymentInvalidState()
    {
        var succeededOrder = CreateSucceededOrder();
        AssertInvalidState(() => succeededOrder.Expire(ExpiresAt.AddMinutes(1)));

        var cancelledOrder = CreateCancelledOrder();
        AssertInvalidState(() => cancelledOrder.Expire(ExpiresAt));

        var expiredOrder = CreateExpiredOrder();
        AssertInvalidState(() => expiredOrder.Expire(ExpiresAt.AddMinutes(1)));

        var failedOrder = CreateFailedOrder();
        AssertInvalidState(() => failedOrder.Expire(ExpiresAt));

        Assert.Multiple(() =>
        {
            Assert.That(succeededOrder.Version, Is.EqualTo(3));
            Assert.That(cancelledOrder.Version, Is.EqualTo(3));
            Assert.That(expiredOrder.Version, Is.EqualTo(3));
            Assert.That(failedOrder.Version, Is.EqualTo(2));
        });
    }

    // ----------------------------------------------------------------- FlagRequiresReview

    [Test]
    public void FlagRequiresReview_FromCreatedOrder_SetsReasonAndFreezesAttempts()
    {
        var order = CreateOrder();

        order.FlagRequiresReview(PaymentReviewReasonCode.AmountMismatch, Now.AddMinutes(1));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.AmountMismatch));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.Version, Is.EqualTo(2));
            Assert.That(order.ReviewedByUserId, Is.Null);
            Assert.That(order.ReviewedAtUtc, Is.Null);
            Assert.That(order.ReviewResolutionNote, Is.Null);
            Assert.That(order.SucceededAtUtc, Is.Null);
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.Null);
        });
    }

    [Test]
    public void FlagRequiresReview_FromPendingOrder_FreezesLaunchedAndInitiatedAttempts()
    {
        var order = CreatePendingOrderWithTwoOpenAttempts();

        order.FlagRequiresReview(PaymentReviewReasonCode.CurrencyMismatch, Now.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.CurrencyMismatch));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(order.Attempts[0].LaunchedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.Null);
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.Null);
        });
    }

    [Test]
    public void FlagRequiresReview_FromExpiredOrder_RetainsExpiredHistory()
    {
        var order = CreateExpiredOrder();

        order.FlagRequiresReview(PaymentReviewReasonCode.LatePayment, ExpiresAt.AddMinutes(1));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.LatePayment));
            Assert.That(order.ExpiredAtUtc, Is.EqualTo(ExpiresAt));
            Assert.That(order.SucceededAtUtc, Is.Null);
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(ExpiresAt.AddMinutes(1)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(ExpiresAt));
        });
    }

    [Test]
    public void FlagRequiresReview_FromCancelledOrder_RetainsCancelledHistory()
    {
        var order = CreateCancelledOrder();

        order.FlagRequiresReview(PaymentReviewReasonCode.LatePayment, Now.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.LatePayment));
            Assert.That(order.CancelledAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(2)));
        });
    }

    [Test]
    public void FlagRequiresReview_FromFailedOrder_RetainsFailedHistory()
    {
        var order = CreateFailedOrder();

        order.FlagRequiresReview(PaymentReviewReasonCode.ContradictoryEvidence, Now.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.ContradictoryEvidence));
            Assert.That(order.FailedAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Version, Is.EqualTo(3));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(order.Attempts[0].FailureCode, Is.EqualTo("DECLINED"));
        });
    }

    [Test]
    public void FlagRequiresReview_FromSucceededWithTransactionVoid_RetainsSuccessAndAttempts()
    {
        var order = CreateSucceededOrder();

        order.FlagRequiresReview(PaymentReviewReasonCode.TransactionVoid, Now.AddMinutes(3));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.TransactionVoid));
            Assert.That(order.SucceededAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.ReviewedByUserId, Is.Null);
            Assert.That(order.Attempts, Has.Count.EqualTo(1));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(order.Attempts[0].ProviderTransactionRef, Is.EqualTo("trx-1"));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(2)));
        });
    }

    [Test]
    public void FlagRequiresReview_UndefinedReason_ThrowsValidationFailed()
    {
        var order = CreateOrder();

        AssertValidationFailed(() => order.FlagRequiresReview((PaymentReviewReasonCode)99, Now.AddMinutes(1)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(order.ReviewReasonCode, Is.Null);
            Assert.That(order.Version, Is.EqualTo(1));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now));
        });
    }

    [Test]
    public void FlagRequiresReview_FromSucceededWithNonVoidReason_ThrowsPaymentInvalidState()
    {
        var order = CreateSucceededOrder();

        PaymentReviewReasonCode[] nonVoidReasons =
        [
            PaymentReviewReasonCode.AmountMismatch,
            PaymentReviewReasonCode.CurrencyMismatch,
            PaymentReviewReasonCode.LatePayment,
            PaymentReviewReasonCode.RoomUnavailable,
            PaymentReviewReasonCode.UnmatchedReference,
            PaymentReviewReasonCode.ContradictoryEvidence
        ];
        foreach (var reason in nonVoidReasons)
        {
            AssertInvalidState(() => order.FlagRequiresReview(reason, Now.AddMinutes(3)));
        }

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(order.ReviewReasonCode, Is.Null);
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.Version, Is.EqualTo(3));
            Assert.That(order.SucceededAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
        });
    }

    [Test]
    public void FlagRequiresReview_FromRequiresReviewOrResolvedOffline_ThrowsPaymentInvalidState()
    {
        var reviewOrder = CreateActiveReviewOrder();
        AssertInvalidState(() => reviewOrder.FlagRequiresReview(PaymentReviewReasonCode.LatePayment, Now.AddMinutes(4)));
        Assert.Multiple(() =>
        {
            Assert.That(reviewOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(reviewOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.AmountMismatch));
            Assert.That(reviewOrder.Version, Is.EqualTo(4));
            Assert.That(reviewOrder.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
        });

        var resolvedOrder = CreateOfflineResolvedOrder();
        AssertInvalidState(() => resolvedOrder.FlagRequiresReview(PaymentReviewReasonCode.TransactionVoid, Now.AddMinutes(5)));
        Assert.Multiple(() =>
        {
            Assert.That(resolvedOrder.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(resolvedOrder.Version, Is.EqualTo(5));
            Assert.That(resolvedOrder.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
        });
    }

    // ----------------------------------------------------------------- ConfirmReviewSucceeded

    [Test]
    public void ConfirmReviewSucceeded_FromActiveMismatchReview_MarksSucceededAndExpiresOtherOpenAttempts()
    {
        var order = CreateActiveReviewOrder(PaymentReviewReasonCode.AmountMismatch);

        order.ConfirmReviewSucceeded(
            Attempt1Id,
            "trx-confirmed",
            "  admin-1  ",
            "  Verified manually  ",
            Now.AddMinutes(4));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(order.SucceededAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Version, Is.EqualTo(5));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("5"));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.AmountMismatch));
            Assert.That(order.ReviewedByUserId, Is.EqualTo("admin-1"));
            Assert.That(order.ReviewedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.ReviewResolutionNote, Is.EqualTo("Verified manually"));
            Assert.That(order.FailedAtUtc, Is.Null);
            Assert.That(order.AttemptCount, Is.EqualTo(2));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(order.Attempts[0].ProviderTransactionRef, Is.EqualTo("trx-confirmed"));
            Assert.That(order.Attempts[0].ProviderInternalOrderId, Is.Null);
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
        });
    }

    [Test]
    public void ConfirmReviewSucceeded_WhitespaceNoteAndTransactionRef_NormalizeToNull()
    {
        var order = CreateActiveReviewOrder();

        order.ConfirmReviewSucceeded(Attempt1Id, "   ", "admin-1", "   ", Now.AddMinutes(4));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(order.ReviewResolutionNote, Is.Null);
            Assert.That(order.ReviewedByUserId, Is.EqualTo("admin-1"));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(order.Attempts[0].ProviderTransactionRef, Is.Null);
            Assert.That(order.Attempts[0].ProviderInternalOrderId, Is.Null);
        });
    }

    [Test]
    public void ConfirmReviewSucceeded_FromExpiredLateReview_AllowsExpiredAttemptToSucceed()
    {
        var order = CreateOrder();
        order.Expire(ExpiresAt);
        order.FlagRequiresReview(PaymentReviewReasonCode.LatePayment, ExpiresAt.AddMinutes(1));

        order.ConfirmReviewSucceeded(
            Attempt1Id,
            "trx-late",
            "admin-1",
            null,
            ExpiresAt.AddMinutes(2));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(order.SucceededAtUtc, Is.EqualTo(ExpiresAt.AddMinutes(2)));
            Assert.That(order.ExpiredAtUtc, Is.EqualTo(ExpiresAt));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(ExpiresAt.AddMinutes(2)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.LatePayment));
            Assert.That(order.ReviewedByUserId, Is.EqualTo("admin-1"));
            Assert.That(order.ReviewedAtUtc, Is.EqualTo(ExpiresAt.AddMinutes(2)));
            Assert.That(order.ReviewResolutionNote, Is.Null);
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(order.Attempts[0].ProviderTransactionRef, Is.EqualTo("trx-late"));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(ExpiresAt.AddMinutes(2)));
        });
    }

    [Test]
    public void ConfirmReviewSucceeded_FromFailedAttemptReview_AllowsFailedAttemptToSucceed()
    {
        var order = CreateFailedOrder();
        order.FlagRequiresReview(PaymentReviewReasonCode.ContradictoryEvidence, Now.AddMinutes(3));

        order.ConfirmReviewSucceeded(Attempt1Id, "trx-review", "admin-1", "ok note", Now.AddMinutes(4));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(order.SucceededAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.FailedAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.ContradictoryEvidence));
            Assert.That(order.ReviewedByUserId, Is.EqualTo("admin-1"));
            Assert.That(order.ReviewedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.ReviewResolutionNote, Is.EqualTo("ok note"));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(order.Attempts[0].FailureCode, Is.Null);
            Assert.That(order.Attempts[0].ProviderTransactionRef, Is.EqualTo("trx-review"));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
        });
    }

    [Test]
    public void ConfirmReviewSucceeded_InvalidAdminOrLongNote_ThrowsValidationFailedWithoutMutation()
    {
        var order = CreateActiveReviewOrder();

        AssertValidationFailed(() => order.ConfirmReviewSucceeded(Attempt1Id, "trx", "   ", null, Now.AddMinutes(4)));
        AssertValidationFailed(() => order.ConfirmReviewSucceeded(Attempt1Id, "trx", null!, null, Now.AddMinutes(4)));
        AssertValidationFailed(() => order.ConfirmReviewSucceeded(
            Attempt1Id, "trx", "admin-1", new string('n', 501), Now.AddMinutes(4)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.ReviewedByUserId, Is.Null);
            Assert.That(order.ReviewedAtUtc, Is.Null);
            Assert.That(order.ReviewResolutionNote, Is.Null);
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
        });
    }

    [Test]
    public void ConfirmReviewSucceeded_MaxLengthNote500_IsAcceptedAndTrimmed()
    {
        var order = CreateActiveReviewOrder();
        var note500 = new string('n', 500);

        order.ConfirmReviewSucceeded(Attempt1Id, "trx", "admin-1", $"  {note500}  ", Now.AddMinutes(4));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(order.ReviewResolutionNote, Has.Length.EqualTo(500));
            Assert.That(order.ReviewResolutionNote, Is.EqualTo(note500));
            Assert.That(order.Version, Is.EqualTo(5));
        });
    }

    [Test]
    public void ConfirmReviewSucceeded_TransactionVoidReview_ThrowsPaymentInvalidStateEvenAfterSucceededAtUtc()
    {
        var order = CreateSucceededOrder();
        order.FlagRequiresReview(PaymentReviewReasonCode.TransactionVoid, Now.AddMinutes(3));

        AssertInvalidState(() => order.ConfirmReviewSucceeded(
            Attempt1Id, "trx-new", "admin-1", null, Now.AddMinutes(4)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.TransactionVoid));
            Assert.That(order.SucceededAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.ReviewedByUserId, Is.Null);
            Assert.That(order.ReviewedAtUtc, Is.Null);
            Assert.That(order.ReviewResolutionNote, Is.Null);
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(order.Attempts[0].ProviderTransactionRef, Is.EqualTo("trx-1"));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(2)));
        });
    }

    [Test]
    public void ConfirmReviewSucceeded_MatchedAttemptSucceededWithNonVoidReason_ThrowsPaymentInvalidState()
    {
        var succeededAttempt = CreateAttempt(
            Attempt1Id,
            1,
            PaymentAttemptStatus.Succeeded,
            launchedAtUtc: Now.AddMinutes(1),
            completedAtUtc: Now.AddMinutes(2),
            providerTransactionRef: "trx-1");
        var order = RehydrateSample(
            status: PaymentOrderStatus.RequiresReview,
            reviewReasonCode: PaymentReviewReasonCode.LatePayment,
            updatedAtUtc: Now.AddMinutes(3),
            version: 2,
            attempts: [succeededAttempt]);

        AssertInvalidState(() => order.ConfirmReviewSucceeded(
            Attempt1Id, "trx-2", "admin-1", null, Now.AddMinutes(4)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.Version, Is.EqualTo(2));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(order.Attempts[0].ProviderTransactionRef, Is.EqualTo("trx-1"));
        });
    }

    [Test]
    public void ConfirmReviewSucceeded_InvalidOrderOrAttemptReference_ThrowsPaymentInvalidState()
    {
        var createdOrder = CreateOrder();
        AssertInvalidState(() => createdOrder.ConfirmReviewSucceeded(Attempt1Id, "trx", "admin-1", null, Now.AddMinutes(1)));

        var succeededOrder = CreateSucceededOrder();
        AssertInvalidState(() => succeededOrder.ConfirmReviewSucceeded(Attempt1Id, "trx", "admin-1", null, Now.AddMinutes(3)));

        var resolvedOrder = CreateOfflineResolvedOrder();
        AssertInvalidState(() => resolvedOrder.ConfirmReviewSucceeded(Attempt1Id, "trx", "admin-1", null, Now.AddMinutes(5)));

        var reviewOrder = CreateActiveReviewOrder();
        AssertInvalidState(() => reviewOrder.ConfirmReviewSucceeded(
            "99999999999999999999999999999999", "trx", "admin-1", null, Now.AddMinutes(4)));
        AssertInvalidState(() => reviewOrder.ConfirmReviewSucceeded(
            "   ", "trx", "admin-1", null, Now.AddMinutes(4)));
        Assert.Multiple(() =>
        {
            Assert.That(reviewOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(reviewOrder.Version, Is.EqualTo(4));
            Assert.That(reviewOrder.ReviewedByUserId, Is.Null);
            Assert.That(reviewOrder.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
        });
    }

    // ----------------------------------------------------------------- ResolveReviewOffline

    [Test]
    public void ResolveReviewOffline_TransactionVoidReview_ResolvesWithoutChangingAttemptsOrSucceededAt()
    {
        var order = CreateSucceededOrder();
        order.FlagRequiresReview(PaymentReviewReasonCode.TransactionVoid, Now.AddMinutes(3));

        order.ResolveReviewOffline("  admin-1  ", "  Manual refund issued  ", Now.AddMinutes(4));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.TransactionVoid));
            Assert.That(order.ReviewedByUserId, Is.EqualTo("admin-1"));
            Assert.That(order.ReviewedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.ReviewResolutionNote, Is.EqualTo("Manual refund issued"));
            Assert.That(order.SucceededAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Version, Is.EqualTo(5));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("5"));
            Assert.That(order.CancelledAtUtc, Is.Null);
            Assert.That(order.ExpiredAtUtc, Is.Null);
            Assert.That(order.FailedAtUtc, Is.Null);
            Assert.That(order.AttemptCount, Is.EqualTo(1));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(order.Attempts[0].ProviderTransactionRef, Is.EqualTo("trx-1"));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(2)));
        });
    }

    [Test]
    public void ResolveReviewOffline_FromActiveReview_LeavesAttemptsAndSucceededAtUnchanged()
    {
        var order = CreateActiveReviewOrder(PaymentReviewReasonCode.AmountMismatch);

        order.ResolveReviewOffline("admin-1", "Manual review completed", Now.AddMinutes(4));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.AmountMismatch));
            Assert.That(order.SucceededAtUtc, Is.Null);
            Assert.That(order.ReviewedByUserId, Is.EqualTo("admin-1"));
            Assert.That(order.ReviewedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.ReviewResolutionNote, Is.EqualTo("Manual review completed"));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Version, Is.EqualTo(5));
            Assert.That(order.AttemptCount, Is.EqualTo(2));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(order.Attempts[0].LaunchedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.Null);
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(order.Attempts[1].CreatedAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.Null);
        });
    }

    [Test]
    public void ResolveReviewOffline_InvalidNoteOrAdmin_ThrowsValidationFailedWithoutMutation()
    {
        var order = CreateActiveReviewOrder();

        AssertValidationFailed(() => order.ResolveReviewOffline("admin-1", "1234", Now.AddMinutes(4)));
        AssertValidationFailed(() => order.ResolveReviewOffline("admin-1", new string('n', 501), Now.AddMinutes(4)));
        AssertValidationFailed(() => order.ResolveReviewOffline("admin-1", "     ", Now.AddMinutes(4)));
        AssertValidationFailed(() => order.ResolveReviewOffline("admin-1", null!, Now.AddMinutes(4)));
        AssertValidationFailed(() => order.ResolveReviewOffline("   ", "Valid note", Now.AddMinutes(4)));
        AssertValidationFailed(() => order.ResolveReviewOffline(null!, "Valid note", Now.AddMinutes(4)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.ReviewedByUserId, Is.Null);
            Assert.That(order.ReviewedAtUtc, Is.Null);
            Assert.That(order.ReviewResolutionNote, Is.Null);
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
        });

        order.ResolveReviewOffline("admin-1", "12345", Now.AddMinutes(4));
        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(order.ReviewResolutionNote, Is.EqualTo("12345"));
            Assert.That(order.Version, Is.EqualTo(5));
        });
    }

    [Test]
    public void ResolveReviewOffline_MaxLengthNote500_IsAcceptedAndTrimmed()
    {
        var order = CreateActiveReviewOrder();
        var note500 = new string('n', 500);

        order.ResolveReviewOffline("admin-1", $"  {note500}  ", Now.AddMinutes(4));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(order.ReviewResolutionNote, Has.Length.EqualTo(500));
            Assert.That(order.ReviewResolutionNote, Is.EqualTo(note500));
            Assert.That(order.Version, Is.EqualTo(5));
        });
    }

    [Test]
    public void ResolveReviewOffline_NotRequiresReview_ThrowsPaymentInvalidState()
    {
        var createdOrder = CreateOrder();
        AssertInvalidState(() => createdOrder.ResolveReviewOffline("admin-1", "Valid note", Now.AddMinutes(1)));

        var succeededOrder = CreateSucceededOrder();
        AssertInvalidState(() => succeededOrder.ResolveReviewOffline("admin-1", "Valid note", Now.AddMinutes(3)));

        var resolvedOrder = CreateOfflineResolvedOrder();
        AssertInvalidState(() => resolvedOrder.ResolveReviewOffline("admin-1", "Valid note", Now.AddMinutes(5)));

        Assert.Multiple(() =>
        {
            Assert.That(createdOrder.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(createdOrder.Version, Is.EqualTo(1));
            Assert.That(succeededOrder.Version, Is.EqualTo(3));
            Assert.That(resolvedOrder.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(resolvedOrder.Version, Is.EqualTo(5));
            Assert.That(resolvedOrder.ReviewResolutionNote, Is.EqualTo("Manual refund completed"));
        });
    }

    // ----------------------------------------------------------------- forbidden transitions / version integrity

    [Test]
    public void SucceededOrder_RejectsAllTransitionsExceptTransactionVoidReview()
    {
        var order = CreateSucceededOrder();

        AssertInvalidState(() => order.MarkAttemptLaunched(Attempt1Id, Now.AddMinutes(3)));
        AssertInvalidState(() => order.CreateNextAttempt(Attempt2Id, TokenHash2, Now.AddMinutes(8), Now.AddMinutes(3)));
        AssertInvalidState(() => order.ApplyVerifiedSuccess(Attempt1Id, "trx-2", null, Now.AddMinutes(3)));
        AssertInvalidState(() => order.RecordAttemptTerminalFailure(Attempt1Id, "FAIL", Now.AddMinutes(3)));
        AssertInvalidState(() => order.RecordOrderTerminalFailure(Attempt1Id, "FAIL", Now.AddMinutes(3)));
        AssertInvalidState(() => order.RecordOrderTerminalFailure(null, "FAIL", Now.AddMinutes(3)));
        AssertInvalidState(() => order.Cancel(Now.AddMinutes(3)));
        AssertInvalidState(() => order.Expire(Now.AddMinutes(3)));
        AssertInvalidState(() => order.FlagRequiresReview(PaymentReviewReasonCode.AmountMismatch, Now.AddMinutes(3)));
        AssertInvalidState(() => order.FlagRequiresReview(PaymentReviewReasonCode.LatePayment, Now.AddMinutes(3)));
        AssertInvalidState(() => order.ConfirmReviewSucceeded(Attempt1Id, "trx-2", "admin-1", null, Now.AddMinutes(3)));
        AssertInvalidState(() => order.ResolveReviewOffline("admin-1", "Valid note", Now.AddMinutes(3)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(order.SucceededAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.Version, Is.EqualTo(3));
            Assert.That(order.ReviewReasonCode, Is.Null);
            Assert.That(order.AttemptCount, Is.EqualTo(1));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(order.Attempts[0].ProviderTransactionRef, Is.EqualTo("trx-1"));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(2)));
        });

        order.FlagRequiresReview(PaymentReviewReasonCode.TransactionVoid, Now.AddMinutes(4));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.TransactionVoid));
            Assert.That(order.SucceededAtUtc, Is.EqualTo(Now.AddMinutes(2)));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
        });
    }

    [Test]
    public void ResolvedOfflineOrder_RejectsAllFurtherMutations()
    {
        var order = CreateOfflineResolvedOrder();

        AssertInvalidState(() => order.MarkAttemptLaunched(Attempt2Id, Now.AddMinutes(5)));
        AssertInvalidState(() => order.CreateNextAttempt(Attempt4Id, TokenHash4, Now.AddMinutes(10), Now.AddMinutes(5)));
        AssertInvalidState(() => order.ApplyVerifiedSuccess(Attempt1Id, "trx-2", null, Now.AddMinutes(5)));
        AssertInvalidState(() => order.RecordAttemptTerminalFailure(Attempt1Id, "FAIL", Now.AddMinutes(5)));
        AssertInvalidState(() => order.RecordOrderTerminalFailure(null, "FAIL", Now.AddMinutes(5)));
        AssertInvalidState(() => order.Cancel(Now.AddMinutes(5)));
        AssertInvalidState(() => order.Expire(ExpiresAt));
        AssertInvalidState(() => order.FlagRequiresReview(PaymentReviewReasonCode.TransactionVoid, Now.AddMinutes(5)));
        AssertInvalidState(() => order.ConfirmReviewSucceeded(Attempt1Id, "trx-2", "admin-2", null, Now.AddMinutes(5)));
        AssertInvalidState(() => order.ResolveReviewOffline("admin-2", "Another note", Now.AddMinutes(5)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.LatePayment));
            Assert.That(order.ReviewedByUserId, Is.EqualTo("admin-1"));
            Assert.That(order.ReviewedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.ReviewResolutionNote, Is.EqualTo("Manual refund completed"));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Version, Is.EqualTo(5));
            Assert.That(order.AttemptCount, Is.EqualTo(2));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.Null);
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.Null);
        });
    }

    [Test]
    public void RequiresReviewOrder_FreezesAttempts_RejectsNonReviewTransitions()
    {
        var order = CreateActiveReviewOrder(PaymentReviewReasonCode.AmountMismatch);

        AssertInvalidState(() => order.MarkAttemptLaunched(Attempt2Id, Now.AddMinutes(4)));
        AssertInvalidState(() => order.CreateNextAttempt(Attempt4Id, TokenHash4, Now.AddMinutes(9), Now.AddMinutes(4)));
        AssertInvalidState(() => order.ApplyVerifiedSuccess(Attempt1Id, "trx-2", null, Now.AddMinutes(4)));
        AssertInvalidState(() => order.RecordAttemptTerminalFailure(Attempt1Id, "FAIL", Now.AddMinutes(4)));
        AssertInvalidState(() => order.RecordOrderTerminalFailure(null, "FAIL", Now.AddMinutes(4)));
        AssertInvalidState(() => order.Cancel(Now.AddMinutes(4)));
        AssertInvalidState(() => order.Expire(ExpiresAt));
        AssertInvalidState(() => order.FlagRequiresReview(PaymentReviewReasonCode.LatePayment, Now.AddMinutes(4)));

        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.AmountMismatch));
            Assert.That(order.ReviewedByUserId, Is.Null);
            Assert.That(order.ReviewedAtUtc, Is.Null);
            Assert.That(order.ReviewResolutionNote, Is.Null);
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.AttemptCount, Is.EqualTo(2));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(order.Attempts[0].LaunchedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
            Assert.That(order.Attempts[0].CompletedAtUtc, Is.Null);
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.Null);
        });
    }

    [Test]
    public void OrderMutations_IncrementVersionExactlyOncePerOrderMutation_AndConcurrencyTokenTracksVersion()
    {
        var order = CreateOrder();
        Assert.Multiple(() =>
        {
            Assert.That(order.Version, Is.EqualTo(1));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("1"));
        });

        Assert.That(order.MarkAttemptLaunched(Attempt1Id, Now.AddMinutes(1)), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(order.Version, Is.EqualTo(2));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("2"));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(1)));
        });

        order.CreateNextAttempt(Attempt2Id, TokenHash2, Now.AddMinutes(7), Now.AddMinutes(2));
        Assert.Multiple(() =>
        {
            Assert.That(order.Version, Is.EqualTo(3));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("3"));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(2)));
        });

        Assert.That(order.MarkAttemptLaunched(Attempt2Id, Now.AddMinutes(3)), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("4"));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
        });

        // BR-PAY-07: an attempt-only terminal failure leaves the order row/Version/UpdatedAtUtc unchanged.
        order.RecordAttemptTerminalFailure(Attempt2Id, "DECLINED", Now.AddMinutes(4));
        Assert.Multiple(() =>
        {
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(order.Attempts[1].CompletedAtUtc, Is.EqualTo(Now.AddMinutes(4)));
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(order.Version, Is.EqualTo(4));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("4"));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(3)));
        });

        order.FlagRequiresReview(PaymentReviewReasonCode.AmountMismatch, Now.AddMinutes(5));
        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(order.Version, Is.EqualTo(5));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("5"));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(5)));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Failed));
        });

        order.ResolveReviewOffline("admin-1", "Manual refund completed", Now.AddMinutes(6));
        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(order.Version, Is.EqualTo(6));
            Assert.That(order.ConcurrencyToken, Is.EqualTo("6"));
            Assert.That(order.UpdatedAtUtc, Is.EqualTo(Now.AddMinutes(6)));
            Assert.That(order.LoadedVersion, Is.EqualTo(1));
            Assert.That(order.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(order.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Failed));
        });

        order.MarkPersisted();
        Assert.That(order.LoadedVersion, Is.EqualTo(6));
    }

    [Test]
    public void PaymentOrder_HasNoPublicConstructors_AndExposesConcurrencyTokenString()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                typeof(PaymentOrder).GetConstructors(BindingFlags.Public | BindingFlags.Instance),
                Is.Empty,
                "PaymentOrder must only expose public factories, not public constructors.");
            var concurrencyProperty = typeof(PaymentOrder).GetProperty("ConcurrencyToken", BindingFlags.Public | BindingFlags.Instance);
            Assert.That(concurrencyProperty, Is.Not.Null);
            Assert.That(concurrencyProperty!.PropertyType, Is.EqualTo(typeof(string)));
        });
    }
}
