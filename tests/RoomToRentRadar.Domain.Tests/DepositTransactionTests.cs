using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Tests;

[TestFixture]
public sealed class DepositTransactionTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    private static DepositTransaction CreateSampleInitiating(
        Guid? id = null,
        Guid? studentId = null,
        Guid? landlordId = null,
        decimal amount = 1_500_000m,
        string currency = "VND",
        string environment = DepositTransaction.SandboxEnvironment)
    {
        var txId = id ?? Guid.NewGuid();
        return DepositTransaction.CreateInitiating(
            id: txId,
            transactionCode: DepositTransaction.GenerateTransactionCode(txId, BaseTime),
            studentId: studentId ?? Guid.NewGuid(),
            landlordId: landlordId ?? Guid.NewGuid(),
            roomId: "room-001",
            roomTitleSnapshot: "Cozy Studio Near ICTU",
            depositAmountVnd: amount,
            currency: currency,
            provider: "MoMo",
            environment: environment,
            idempotencyKeyHash: "abc123",
            utcNow: BaseTime,
            expiresAtUtc: BaseTime.AddMinutes(15));
    }

    [Test]
    public void CreateInitiating_ValidInputs_SetsImmutableSnapshotAndInitialState()
    {
        var txId = Guid.NewGuid();
        var studentId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();

        var tx = CreateSampleInitiating(txId, studentId, landlordId, 2_000_000m);

        Assert.Multiple(() =>
        {
            Assert.That(tx.Id, Is.EqualTo(txId));
            Assert.That(tx.StudentId, Is.EqualTo(studentId));
            Assert.That(tx.LandlordId, Is.EqualTo(landlordId));
            Assert.That(tx.RoomId, Is.EqualTo("room-001"));
            Assert.That(tx.DepositAmount.Amount, Is.EqualTo(2_000_000m));
            Assert.That(tx.DepositAmount.Currency, Is.EqualTo("VND"));
            Assert.That(tx.Provider, Is.EqualTo("MoMo"));
            Assert.That(tx.Environment, Is.EqualTo(DepositTransaction.SandboxEnvironment));
            Assert.That(tx.ProviderOrderId, Is.EqualTo(tx.TransactionCode));
            Assert.That(tx.Status, Is.EqualTo(DepositTransactionStatus.Initiating));
            Assert.That(tx.IsActiveInFlight, Is.True);
            Assert.That(tx.IsHoldingRoomCapacity, Is.True);
            Assert.That(tx.IsTerminal, Is.False);
        });
    }

    [Test]
    public void CancelPending_RejectsInitiatingAndClearsCheckoutDetailsWhenPending()
    {
        var transaction = CreateSampleInitiating();
        Assert.Throws<InvalidDepositStateTransitionException>(() => transaction.CancelPending(BaseTime));
        transaction.ApplyInitiationPaymentUrl(transaction.TransactionCode,
            "https://test-payment.momo.vn/payment", "0", null, BaseTime, "qr-payload");

        transaction.CancelPending(BaseTime.AddMinutes(1));

        Assert.Multiple(() =>
        {
            Assert.That(transaction.Status, Is.EqualTo(DepositTransactionStatus.Failed));
            Assert.That(transaction.IsCancelledByStudent, Is.True);
            Assert.That(transaction.IsHoldingRoomCapacity, Is.False);
            Assert.That(transaction.ProviderPayUrl, Is.Null);
            Assert.That(transaction.PaymentQrPayload, Is.Null);
        });
    }

    [TestCase(0)]
    [TestCase(-500000)]
    [TestCase(1500000.5)]
    public void CreateInitiating_InvalidVndAmount_ThrowsInvalidDepositTransactionException(decimal invalidAmount)
    {
        var ex = Assert.Throws<InvalidDepositTransactionException>(() =>
            CreateSampleInitiating(amount: invalidAmount));

        Assert.That(ex!.Code, Is.EqualTo("invalid_deposit_amount"));
    }

    [Test]
    public void CreateInitiating_ProductionEnvironment_ThrowsSandboxEnvironmentRequired()
    {
        var ex = Assert.Throws<InvalidDepositTransactionException>(() =>
            CreateSampleInitiating(environment: "Production"));

        Assert.That(ex!.Code, Is.EqualTo("sandbox_environment_required"));
    }

    [Test]
    public void CreateInitiating_StudentEqualsLandlord_ThrowsSelfDepositForbidden()
    {
        var sameUser = Guid.NewGuid();
        var ex = Assert.Throws<InvalidDepositTransactionException>(() =>
            CreateSampleInitiating(studentId: sameUser, landlordId: sameUser));

        Assert.That(ex!.Code, Is.EqualTo("self_deposit_forbidden"));
    }

    [Test]
    public void MarkPending_ValidHttpsUrl_TransitionsFromInitiatingToPending()
    {
        var tx = CreateSampleInitiating();
        var now = BaseTime.AddSeconds(2);

        tx.MarkPending(tx.TransactionCode, "https://test-payment.momo.vn/pay/abc", "0", "Successful.", now);

        Assert.Multiple(() =>
        {
            Assert.That(tx.Status, Is.EqualTo(DepositTransactionStatus.Pending));
            Assert.That(tx.ProviderPayUrl, Is.EqualTo("https://test-payment.momo.vn/pay/abc"));
            Assert.That(tx.ProviderResponseCode, Is.EqualTo("0"));
            Assert.That(tx.UpdatedAtUtc, Is.EqualTo(now));
        });
    }

    [Test]
    public void MarkPending_NonHttpsUrl_ThrowsInvalidDepositTransactionException()
    {
        var tx = CreateSampleInitiating();

        var ex = Assert.Throws<InvalidDepositTransactionException>(() =>
            tx.MarkPending(tx.TransactionCode, "http://test-payment.momo.vn/pay/abc", "0", "ok", BaseTime.AddSeconds(1)));

        Assert.That(ex!.Code, Is.EqualTo("invalid_payment_url"));
    }

    [Test]
    public void ApplyVerifiedSuccess_FromPendingWithMatchingAmountAndCurrency_TransitionsToSucceeded()
    {
        var tx = CreateSampleInitiating(amount: 1_500_000m);
        tx.MarkPending(tx.TransactionCode, "https://test-payment.momo.vn/pay/abc", "0", "ok", BaseTime.AddSeconds(1));
        var paidAt = BaseTime.AddMinutes(3);

        var outcome = tx.ApplyVerifiedSuccess("momo-tx-999", 1_500_000m, "VND", paidAt, "0", "Success", paidAt);

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(DepositSuccessTransitionOutcome.TransitionedToSucceeded));
            Assert.That(tx.Status, Is.EqualTo(DepositTransactionStatus.Succeeded));
            Assert.That(tx.ProviderTransactionId, Is.EqualTo("momo-tx-999"));
            Assert.That(tx.PaidAtUtc, Is.EqualTo(paidAt));
            Assert.That(tx.IsTerminal, Is.True);
            Assert.That(tx.IsHoldingRoomCapacity, Is.True);
        });
    }

    [Test]
    public void ApplyVerifiedSuccess_WrongAmount_ThrowsAndLeavesStatusUnchanged()
    {
        var tx = CreateSampleInitiating(amount: 1_500_000m);
        tx.MarkPending(tx.TransactionCode, "https://test-payment.momo.vn/pay/abc", "0", "ok", BaseTime.AddSeconds(1));

        Assert.Throws<DepositAmountMismatchException>(() =>
            tx.ApplyVerifiedSuccess("momo-tx-999", 1_000_000m, "VND", BaseTime.AddMinutes(2), "0", "Success", BaseTime.AddMinutes(2)));

        Assert.Multiple(() =>
        {
            Assert.That(tx.Status, Is.EqualTo(DepositTransactionStatus.Pending));
            Assert.That(tx.ProviderTransactionId, Is.Null);
            Assert.That(tx.PaidAtUtc, Is.Null);
        });
    }

    [Test]
    public void ApplyVerifiedSuccess_WrongCurrency_ThrowsAndLeavesStatusUnchanged()
    {
        var tx = CreateSampleInitiating(amount: 1_500_000m, currency: "VND");
        tx.MarkPending(tx.TransactionCode, "https://test-payment.momo.vn/pay/abc", "0", "ok", BaseTime.AddSeconds(1));

        Assert.Throws<DepositAmountMismatchException>(() =>
            tx.ApplyVerifiedSuccess("momo-tx-999", 1_500_000m, "USD", BaseTime.AddMinutes(2), "0", "Success", BaseTime.AddMinutes(2)));

        Assert.That(tx.Status, Is.EqualTo(DepositTransactionStatus.Pending));
    }

    [Test]
    public void SucceededTransaction_NeverTransitionsBackwardOnFailureExpirationUnknownOrPending()
    {
        var tx = CreateSampleInitiating();
        tx.MarkPending(tx.TransactionCode, "https://test-payment.momo.vn/pay/abc", "0", "ok", BaseTime.AddSeconds(1));
        tx.ApplyVerifiedSuccess("momo-tx-1", 1_500_000m, "VND", BaseTime.AddMinutes(2), "0", "Success", BaseTime.AddMinutes(2));

        var duplicateSuccess = tx.ApplyVerifiedSuccess("momo-tx-1", 1_500_000m, "VND", BaseTime.AddMinutes(3), "0", "Success", BaseTime.AddMinutes(3));
        var lateFailure = tx.ApplyVerifiedFailure("1006", "User cancelled", "1006", "Cancelled", BaseTime.AddMinutes(4));
        var lateExpiration = tx.MarkExpired("1005", "Expired", BaseTime.AddMinutes(20));

        Assert.Multiple(() =>
        {
            Assert.That(duplicateSuccess, Is.EqualTo(DepositSuccessTransitionOutcome.AlreadySucceededIdempotent));
            Assert.That(lateFailure, Is.EqualTo(DepositFailureTransitionOutcome.IgnoredBecauseAlreadySucceeded));
            Assert.That(lateExpiration, Is.EqualTo(DepositExpirationTransitionOutcome.IgnoredBecauseAlreadySucceeded));
            Assert.That(tx.Status, Is.EqualTo(DepositTransactionStatus.Succeeded));
            Assert.Throws<InvalidDepositStateTransitionException>(() => tx.MarkUnknown("timeout", "timeout", null, null, BaseTime.AddMinutes(5)));
            Assert.Throws<InvalidDepositStateTransitionException>(() => tx.MarkPendingConfirmedByProvider("1000", "pending", BaseTime.AddMinutes(5)));
        });
    }

    [Test]
    public void ApplyVerifiedSuccess_AfterExpiredOrFailed_FlagsRequiresManualReview()
    {
        var expiredTx = CreateSampleInitiating();
        expiredTx.MarkPending(expiredTx.TransactionCode, "https://test-payment.momo.vn/pay/abc", "0", "ok", BaseTime.AddSeconds(1));
        expiredTx.MarkExpired("1005", "Expired", BaseTime.AddMinutes(20));

        var expiredOutcome = expiredTx.ApplyVerifiedSuccess("momo-late-1", 1_500_000m, "VND", BaseTime.AddMinutes(25), "0", "Success", BaseTime.AddMinutes(25));

        var failedTx = CreateSampleInitiating();
        failedTx.ApplyVerifiedFailure("1006", "Cancelled", "1006", "Cancelled", BaseTime.AddMinutes(2));
        var failedOutcome = failedTx.ApplyVerifiedSuccess("momo-late-2", 1_500_000m, "VND", BaseTime.AddMinutes(5), "0", "Success", BaseTime.AddMinutes(5));

        Assert.Multiple(() =>
        {
            Assert.That(expiredOutcome, Is.EqualTo(DepositSuccessTransitionOutcome.FlaggedLateSuccessForManualReview));
            Assert.That(expiredTx.Status, Is.EqualTo(DepositTransactionStatus.RequiresManualReview));
            Assert.That(expiredTx.ProviderTransactionId, Is.EqualTo("momo-late-1"));
            Assert.That(expiredTx.ManualReviewReason, Does.Contain("Expired"));

            Assert.That(failedOutcome, Is.EqualTo(DepositSuccessTransitionOutcome.FlaggedLateSuccessForManualReview));
            Assert.That(failedTx.Status, Is.EqualTo(DepositTransactionStatus.RequiresManualReview));
            Assert.That(failedTx.ProviderTransactionId, Is.EqualTo("momo-late-2"));
            Assert.That(failedTx.ManualReviewReason, Does.Contain("Failed"));
        });
    }

    [Test]
    public void MarkUnknown_ThenReconciledToPendingAndSucceeded_SucceedsCleanly()
    {
        var tx = CreateSampleInitiating();
        tx.MarkUnknown("gateway_timeout", "Gateway request timed out.", null, null, BaseTime.AddSeconds(15));
        tx.RecordReconciliationAttempt(BaseTime.AddSeconds(30));
        tx.MarkPendingConfirmedByProvider("1000", "Pending confirmation", BaseTime.AddSeconds(31));
        var outcome = tx.ApplyVerifiedSuccess("momo-recovered-1", 1_500_000m, "VND", BaseTime.AddMinutes(2), "0", "Success", BaseTime.AddMinutes(2));

        Assert.Multiple(() =>
        {
            Assert.That(tx.ReconciliationAttempts, Is.EqualTo(1));
            Assert.That(tx.LastReconciledAtUtc, Is.EqualTo(BaseTime.AddSeconds(30)));
            Assert.That(outcome, Is.EqualTo(DepositSuccessTransitionOutcome.TransitionedToSucceeded));
            Assert.That(tx.Status, Is.EqualTo(DepositTransactionStatus.Succeeded));
        });
    }

    [Test]
    public void ApplyInitiationPaymentUrl_BackfillsMissingUrlOnPendingOrUnknownAndNeverRegressesTerminal()
    {
        var pendingNoUrl = CreateSampleInitiating();
        pendingNoUrl.MarkPendingConfirmedByProvider("1000", "Pending", BaseTime.AddSeconds(1));
        Assert.That(pendingNoUrl.ProviderPayUrl, Is.Null);

        var backfilled = pendingNoUrl.ApplyInitiationPaymentUrl(
            pendingNoUrl.TransactionCode,
            "https://test-payment.momo.vn/v2/gateway/pay?t=backfill",
            "0",
            "Successful.",
            BaseTime.AddSeconds(2));
        var secondApply = pendingNoUrl.ApplyInitiationPaymentUrl(
            pendingNoUrl.TransactionCode,
            "https://test-payment.momo.vn/v2/gateway/pay?t=other",
            "0",
            "Successful.",
            BaseTime.AddSeconds(3));

        var unknownTx = CreateSampleInitiating();
        unknownTx.MarkUnknown("gateway_timeout", "Timed out", null, null, BaseTime.AddSeconds(1));
        var promoted = unknownTx.ApplyInitiationPaymentUrl(
            unknownTx.TransactionCode,
            "https://test-payment.momo.vn/v2/gateway/pay?t=promoted",
            "0",
            "Successful.",
            BaseTime.AddSeconds(2));

        var succeededTx = CreateSampleInitiating();
        succeededTx.ApplyVerifiedSuccess("momo-done", 1_500_000m, "VND", BaseTime.AddSeconds(2), "0", "Success", BaseTime.AddSeconds(2));
        var touchedTerminal = succeededTx.ApplyInitiationPaymentUrl(
            succeededTx.TransactionCode,
            "https://test-payment.momo.vn/v2/gateway/pay?t=late",
            "0",
            "Successful.",
            BaseTime.AddSeconds(3));

        Assert.Multiple(() =>
        {
            Assert.That(backfilled, Is.True);
            Assert.That(secondApply, Is.False);
            Assert.That(pendingNoUrl.Status, Is.EqualTo(DepositTransactionStatus.Pending));
            Assert.That(pendingNoUrl.ProviderPayUrl, Is.EqualTo("https://test-payment.momo.vn/v2/gateway/pay?t=backfill"));

            Assert.That(promoted, Is.True);
            Assert.That(unknownTx.Status, Is.EqualTo(DepositTransactionStatus.Pending));
            Assert.That(unknownTx.ProviderPayUrl, Is.EqualTo("https://test-payment.momo.vn/v2/gateway/pay?t=promoted"));

            Assert.That(touchedTerminal, Is.False);
            Assert.That(succeededTx.Status, Is.EqualTo(DepositTransactionStatus.Succeeded));
            Assert.That(succeededTx.ProviderPayUrl, Is.Null);
        });
    }

    [Test]
    public void RecordReconciliationDeferred_SetsExponentialBackoffAndPreservesStatus()
    {
        var tx = CreateSampleInitiating();
        tx.MarkPending(tx.TransactionCode, "https://test-payment.momo.vn/pay/abc", "0", "ok", BaseTime.AddSeconds(1));

        var d1 = DepositTransaction.ComputeReconciliationBackoff(1);
        var d2 = DepositTransaction.ComputeReconciliationBackoff(2);
        var d3 = DepositTransaction.ComputeReconciliationBackoff(3);
        var capped = DepositTransaction.ComputeReconciliationBackoff(20);

        var t1 = BaseTime.AddMinutes(1);
        tx.RecordReconciliationDeferred(t1, t1.Add(d1));

        Assert.Multiple(() =>
        {
            Assert.That(d1, Is.EqualTo(TimeSpan.FromSeconds(30)));
            Assert.That(d2, Is.EqualTo(TimeSpan.FromSeconds(60)));
            Assert.That(d3, Is.EqualTo(TimeSpan.FromSeconds(120)));
            Assert.That(capped, Is.EqualTo(TimeSpan.FromMinutes(30)));
            Assert.That(tx.Status, Is.EqualTo(DepositTransactionStatus.Pending));
            Assert.That(tx.ReconciliationAttempts, Is.EqualTo(1));
            Assert.That(tx.NextReconcileAtUtc, Is.EqualTo(t1.AddSeconds(30)));
        });
    }
}
