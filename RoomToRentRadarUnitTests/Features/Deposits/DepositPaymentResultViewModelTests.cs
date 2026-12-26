using System.Globalization;
using System.Net;
using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Services.Deposits;
using RoomToRentRadar.ViewModels.Deposits;
using static RoomToRentRadarUnitTests.Features.Deposits.DepositAttemptStoreAndCallbackTests;

namespace RoomToRentRadarUnitTests.Features.Deposits;

[TestFixture]
public sealed class DepositPaymentResultViewModelTests
{
    private static readonly Guid StudentId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid LandlordId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TxId = Guid.Parse("d1a4c9f8-1234-4a5b-9c0d-ef1234567890");
    private const string ValidPayUrl = "https://test-payment.momo.vn/v2/gateway/pay?t=valid123";

    private CultureInfo _originalCulture = null!;

    [SetUp]
    public void SetUp()
    {
        _originalCulture = LocalizationResourceManager.Instance.CurrentCulture;
        LocalizationResourceManager.Instance.SetCulture(new CultureInfo("en"));
    }

    [TearDown]
    public void TearDown()
    {
        LocalizationResourceManager.Instance.SetCulture(_originalCulture);
    }

    [TestCase("Succeeded", null, "Succeeded", false, false, true)]
    [TestCase("Pending", null, "Pending", true, false, false)]
    [TestCase("Initiating", null, "Pending", false, false, false)]
    [TestCase("Unknown", null, "Unknown", false, false, false)]
    [TestCase("Failed", "momo_1001", "Failed", false, true, false)]
    [TestCase("Failed", "momo_1006", "Cancelled", false, true, false)]
    [TestCase("Expired", null, "Expired", false, true, false)]
    [TestCase("RequiresManualReview", null, "ManualReview", false, false, false)]
    [TestCase("SomeFutureBackendStatus", null, "Unrecognized", false, false, false)]
    public async Task InitializeAndVerify_MapsEveryBackendStatusAndUnrecognizedFallbackAccurately(
        string rawStatus,
        string? failureCode,
        string expectedSemanticKey,
        bool expectContinuePayment,
        bool expectRetryNewDeposit,
        bool expectRentalNotConfirmedNote)
    {
        var ctx = CreateContext(pollingIntervals: []);
        var tx = BuildTx(rawStatus, failureCode: failureCode, failureReason: "raw-internal-stack-trace-must-not-appear");
        ctx.PaymentService
            .Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(tx);
        ctx.PaymentService
            .Setup(s => s.GetDepositTransactionAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(tx);

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId.ToString("D") });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.HasTransaction, Is.True);
            Assert.That(ctx.ViewModel.StatusSemanticKey, Is.EqualTo(expectedSemanticKey));
            Assert.That(ctx.ViewModel.ShowContinuePaymentButton, Is.EqualTo(expectContinuePayment));
            Assert.That(ctx.ViewModel.ShowRetryNewDepositButton, Is.EqualTo(expectRetryNewDeposit));
            Assert.That(ctx.ViewModel.ShowRentalNotConfirmedNotice, Is.EqualTo(expectRentalNotConfirmedNote));
            Assert.That(ctx.ViewModel.SafeFailureReason ?? string.Empty, Does.Not.Contain("raw-internal-stack-trace"));
            Assert.That(ctx.ViewModel.TransactionCodeDisplay, Is.EqualTo("DEP20261216100000D1A4C9F81234"));
            Assert.That(ctx.ViewModel.DepositAmountDisplay, Does.Contain("1,500,000"));
            Assert.That(ctx.ViewModel.ProviderDisplay, Is.EqualTo("MoMo"));
        });
    }

    [TestCase("demo-marker", true, true, "Demo")]
    [TestCase("https://demo.invalid/deposits/wrong", false, false, "Demo")]
    [TestCase("https://test-payment.momo.vn/gw_payment/s/sandbox-order", true, true)]
    [TestCase("https://payment.momo.vn/gw_payment/s/production-order", false, false)]
    public async Task LoadPaymentDetails_OnlyDisplaysSandboxQrAndSimulatedBank(
        string qrPayload, bool isSimulated, bool expectedVisible, string provider = "MoMo")
    {
        var ctx = CreateContext(pollingIntervals: []);
        var tx = BuildTx("Pending") with { Provider = provider };
        if (qrPayload == "demo-marker") qrPayload = $"https://demo.invalid/deposits/{TxId:D}";
        ctx.PaymentService.Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>())).ReturnsAsync(tx);
        ctx.PaymentService.Setup(s => s.GetPaymentDetailsAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DepositPaymentDetailsDto(TxId, tx.TransactionCode, tx.AmountVnd, tx.Currency,
                tx.Environment, tx.ExpiresAtUtc, tx.PaymentUrl, qrPayload,
                new SandboxBankDetailsDto("Test bank", "1234", "Sandbox", isSimulated)));

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyAsync();
        await ctx.ViewModel.LoadPaymentDetailsAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.PaymentQrPayload, Is.EqualTo(expectedVisible ? qrPayload : null));
            Assert.That(ctx.ViewModel.ShowSimulatedBankDetails, Is.EqualTo(expectedVisible));
            Assert.That(ctx.ViewModel.ShowContinuePaymentButton, Is.True);
        });

        ctx.ViewModel.Deactivate();
        Assert.That(ctx.ViewModel.PaymentQrPayload, Is.Null);
        Assert.That(ctx.ViewModel.SimulatedBankDetails, Is.Null);
    }

    [Test]
    public async Task LoadPaymentDetails_DemoTransactionKeepsQrWhenPaymentDetailsEndpointIsUnavailable()
    {
        var ctx = CreateContext(pollingIntervals: []);
        var tx = BuildTx("Pending") with { Provider = "Demo" };
        ctx.PaymentService.Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(tx);
        ctx.PaymentService.Setup(s => s.GetPaymentDetailsAsync(TxId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Cosmos emulator unavailable"));

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyAsync();
        await ctx.ViewModel.LoadPaymentDetailsAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.PaymentQrPayload,
                Is.EqualTo($"https://demo.invalid/deposits/{TxId:D}"));
            Assert.That(ctx.ViewModel.PaymentDetailsError, Is.Null);
        });
    }

    [Test]
    public async Task CancelPendingDeposit_DisablesPaymentAndCancelsOnlyOnceAfterServerConfirms()
    {
        var ctx = CreateContext(pollingIntervals: []);
        var pending = BuildTx("Pending");
        var response = new TaskCompletionSource<DepositSummaryDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.PaymentService.Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        ctx.PaymentService.Setup(s => s.CancelDepositAsync(TxId, It.IsAny<CancellationToken>()))
            .Returns(response.Task);
        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyAsync();

        var first = ctx.ViewModel.CancelPendingDepositAsync(TxId, CancellationToken.None);
        await ctx.ViewModel.CancelPendingDepositAsync(TxId, CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.IsCancelling, Is.True);
            Assert.That(ctx.ViewModel.ShowContinuePaymentButton, Is.False);
            Assert.That(ctx.ViewModel.ShowPaymentOptions, Is.False);
            Assert.That(ctx.ViewModel.StatusSemanticKey, Is.EqualTo("Pending"));
        });

        response.SetResult(new DepositSummaryDto(TxId, pending.TransactionCode, pending.RoomId,
            pending.RoomTitle, pending.AmountVnd, pending.Currency, "Failed",
            DepositTransactionDto.StudentCancelledFailureCode, pending.CreatedAtUtc, pending.ExpiresAtUtc, null));
        await first;

        ctx.PaymentService.Verify(s => s.CancelDepositAsync(TxId, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.StatusSemanticKey, Is.EqualTo("Cancelled"));
            Assert.That(ctx.ViewModel.CanCancelDeposit, Is.False);
            Assert.That(ctx.ViewModel.ShowContinuePaymentButton, Is.False);
        });
    }

    [Test]
    public async Task CancelPendingDeposit_WhenPaymentWinsConflict_RefreshesAndShowsPaid()
    {
        var ctx = CreateContext(pollingIntervals: []);
        var pending = BuildTx("Pending");
        var paid = pending with { Status = "Succeeded", UpdatedAtUtc = pending.UpdatedAtUtc.AddSeconds(1) };
        ctx.PaymentService.Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        ctx.PaymentService.Setup(s => s.CancelDepositAsync(TxId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DepositApiException(HttpStatusCode.Conflict, "deposit_cancellation_unavailable"));
        ctx.PaymentService.Setup(s => s.GetDepositTransactionAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(paid);
        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyAsync();

        await ctx.ViewModel.CancelPendingDepositAsync(TxId, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.StatusSemanticKey, Is.EqualTo("Succeeded"));
            Assert.That(ctx.ViewModel.CanCancelDeposit, Is.False);
            Assert.That(ctx.ViewModel.HasError, Is.False);
        });
        ctx.PaymentService.Verify(s => s.GetDepositTransactionAsync(TxId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task BoundedPolling_PendingTransitionsToSucceededAndStopsLoop()
    {
        var ctx = CreateContext(pollingIntervals: [TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)]);
        var pendingTx = BuildTx("Pending", updatedAtUtc: DateTimeOffset.Parse("2026-12-16T10:00:05Z"));
        var succeededTx = BuildTx("Succeeded", updatedAtUtc: DateTimeOffset.Parse("2026-12-16T10:01:00Z"), paidAtUtc: DateTimeOffset.Parse("2026-12-16T10:00:58Z"));

        ctx.PaymentService
            .Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pendingTx);

        var getCalls = 0;
        ctx.PaymentService
            .Setup(s => s.GetDepositTransactionAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ++getCalls >= 2 ? succeededTx : pendingTx);

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId.ToString("D") });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyCommand.ExecuteAsync(null);

        if (ctx.ViewModel.ActivePollingTask is not null)
        {
            await ctx.ViewModel.ActivePollingTask;
        }

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.ParsedStatus, Is.EqualTo(DepositTransactionStatus.Succeeded));
            Assert.That(ctx.ViewModel.IsPolling, Is.False);
            Assert.That(ctx.ViewModel.HasPaidAt, Is.True);
            Assert.That(getCalls, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task BoundedPolling_WindowExpiresWhilePending_DoesNotMarkFailedAndAllowsManualRefresh()
    {
        var ctx = CreateContext(pollingIntervals: [TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)]);
        var pendingTx = BuildTx("Pending");
        ctx.PaymentService
            .Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pendingTx);
        ctx.PaymentService
            .Setup(s => s.GetDepositTransactionAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pendingTx);

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId.ToString("D") });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyCommand.ExecuteAsync(null);

        if (ctx.ViewModel.ActivePollingTask is not null)
        {
            await ctx.ViewModel.ActivePollingTask;
        }

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.ParsedStatus, Is.EqualTo(DepositTransactionStatus.Pending));
            Assert.That(ctx.ViewModel.IsPolling, Is.False);
            Assert.That(ctx.ViewModel.HasPollingNotice, Is.True);
            Assert.That(ctx.ViewModel.ShowRefreshButton, Is.True);
            Assert.That(ctx.ViewModel.ShowRetryNewDepositButton, Is.False);
        });
    }

    [TestCase(HttpStatusCode.Unauthorized)]
    [TestCase(HttpStatusCode.Forbidden)]
    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.TooManyRequests)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    [TestCase(HttpStatusCode.GatewayTimeout)]
    [TestCase(HttpStatusCode.InternalServerError)]
    public async Task RefreshStatus_HttpErrorsAndTimeouts_NeverMarkPendingTransactionAsFailed(HttpStatusCode statusCode)
    {
        var ctx = CreateContext(pollingIntervals: []);
        var pendingTx = BuildTx("Pending");

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object>
        {
            ["transactionId"] = TxId.ToString("D"),
            [DepositNavigationKeys.InitialTransactionParameter] = pendingTx
        });
        ctx.PaymentService
            .Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DepositApiException(statusCode, retryAfter: statusCode == HttpStatusCode.TooManyRequests ? TimeSpan.FromSeconds(10) : null));
        ctx.PaymentService
            .Setup(s => s.GetDepositTransactionAsync(TxId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DepositApiException(statusCode));

        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.ParsedStatus, Is.EqualTo(DepositTransactionStatus.Pending));
            Assert.That(ctx.ViewModel.HasError, Is.True);
            Assert.That(ctx.ViewModel.ShowRetryNewDepositButton, Is.False);
        });
    }

    [Test]
    public void ShouldAcceptIncomingTransaction_StaleResponseNeverOverwritesNewerOrFinalizedState()
    {
        var t1 = DateTimeOffset.Parse("2026-12-16T10:00:05Z");
        var t2 = DateTimeOffset.Parse("2026-12-16T10:01:00Z");

        var succeeded = BuildTx("Succeeded", updatedAtUtc: t2);
        var stalePending = BuildTx("Pending", updatedAtUtc: t1);
        var newerPendingSameTime = BuildTx("Pending", updatedAtUtc: t2);
        var olderPending = BuildTx("Pending", updatedAtUtc: t1);

        Assert.Multiple(() =>
        {
            Assert.That(DepositPaymentResultViewModel.ShouldAcceptIncomingTransaction(succeeded, stalePending, 99, 5), Is.False);
            Assert.That(DepositPaymentResultViewModel.ShouldAcceptIncomingTransaction(succeeded, newerPendingSameTime, 99, 5), Is.False);
            Assert.That(DepositPaymentResultViewModel.ShouldAcceptIncomingTransaction(newerPendingSameTime, olderPending, 99, 5), Is.False);
            Assert.That(DepositPaymentResultViewModel.ShouldAcceptIncomingTransaction(newerPendingSameTime, newerPendingSameTime, 3, 5), Is.False);
            Assert.That(DepositPaymentResultViewModel.ShouldAcceptIncomingTransaction(olderPending, succeeded, 6, 5), Is.True);
        });
    }

    [Test]
    public async Task DeactivateAndLogout_StopsActivePollingAndClearsSessionData()
    {
        var delayStarted = new TaskCompletionSource();
        var delayCancelled = new TaskCompletionSource<bool>();
        var ctx = CreateContext(
            pollingIntervals: [TimeSpan.FromSeconds(30)],
            delayAsync: async (_, ct) =>
            {
                delayStarted.TrySetResult();
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), ct);
                }
                catch (OperationCanceledException)
                {
                    delayCancelled.TrySetResult(true);
                    throw;
                }
            });

        ctx.PaymentService
            .Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildTx("Pending"));

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId.ToString("D") });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyCommand.ExecuteAsync(null);
        await delayStarted.Task;

        Assert.That(ctx.ViewModel.IsPolling, Is.True);

        // Logout stops polling and wipes Transaction in memory!
        ctx.Session.SignOut();
        var cancelled = await delayCancelled.Task;
        if (ctx.ViewModel.ActivePollingTask is not null)
        {
            await ctx.ViewModel.ActivePollingTask;
        }

        Assert.Multiple(() =>
        {
            Assert.That(cancelled, Is.True);
            Assert.That(ctx.ViewModel.IsPolling, Is.False);
            Assert.That(ctx.ViewModel.Transaction, Is.Null);
        });
    }

    [Test]
    public async Task RetryNewDeposit_WhenFailed_ClearsOldAttemptAndNavigatesToFreshCheckout()
    {
        var ctx = CreateContext(pollingIntervals: []);
        var failedTx = BuildTx("Failed", failureCode: "momo_1001");
        ctx.PaymentService
            .Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(failedTx);

        var now = ctx.Clock.GetUtcNow();
        await ctx.AttemptStore.SaveAttemptAsync(new DepositAttemptRecord(
            StudentId, "room-101", "idem-old", TxId, "DEP2026", ValidPayUrl, "Pending", 1_500_000m,
            now, now.AddMinutes(15), now));

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId.ToString("D") });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyCommand.ExecuteAsync(null);

        Assert.That(ctx.ViewModel.ShowRetryNewDepositButton, Is.True);
        await ctx.ViewModel.RetryNewDepositCommand.ExecuteAsync(null);

        var remaining = await ctx.AttemptStore.GetActiveAttemptForRoomAsync(StudentId, "room-101");
        Assert.That(remaining, Is.Null);
        ctx.NavigationService.Verify(
            n => n.GoToAsync($"../{AppRoutes.DepositCheckout}?roomId=room-101&fresh=true"),
            Times.Once);
    }

    [Test]
    public async Task ReturnSignalFromCallbackCoordinator_TriggersBackendReconciliationOnlyForActiveMatchingSession()
    {
        var ctx = CreateContext(pollingIntervals: []);
        var pendingTx = BuildTx("Pending", updatedAtUtc: DateTimeOffset.Parse("2026-12-16T10:00:05Z"));
        var succeededTx = BuildTx("Succeeded", updatedAtUtc: DateTimeOffset.Parse("2026-12-16T10:01:00Z"));
        var reconcileCalls = 0;

        ctx.PaymentService
            .Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ++reconcileCalls == 1 ? pendingTx : succeededTx);

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId.ToString("D") });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyCommand.ExecuteAsync(null);

        ctx.CallbackCoordinator.MarkBrowserPaymentLaunched(TxId, "DEP20261216100000D1A4C9F81234", "room-101");
        var handled = ctx.CallbackCoordinator.NotifyAppResumed();

        // Give the fire-and-forget reconciliation dispatch a brief moment to complete in-process.
        await Task.Delay(50);

        Assert.Multiple(() =>
        {
            Assert.That(handled, Is.True);
            Assert.That(reconcileCalls, Is.EqualTo(2));
            Assert.That(ctx.ViewModel.ParsedStatus, Is.EqualTo(DepositTransactionStatus.Succeeded));
        });

        // After deactivation, signals must no longer invoke reconciliation (verifies event unsubscription).
        ctx.ViewModel.Deactivate();
        ctx.Clock.Advance(TimeSpan.FromSeconds(10));
        ctx.CallbackCoordinator.MarkBrowserPaymentLaunched(TxId, "DEP20261216100000D1A4C9F81234", "room-101");
        ctx.CallbackCoordinator.NotifyAppResumed();
        await Task.Delay(30);

        Assert.That(reconcileCalls, Is.EqualTo(2));
    }

    [Test]
    public async Task RefreshStatus_WhenNetworkTimeout_PreservesUnknownStatusWithoutMarkingFailed()
    {
        var ctx = CreateContext(pollingIntervals: []);
        var unknownTx = BuildTx("Unknown");
        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object>
        {
            ["transactionId"] = TxId.ToString("D"),
            [DepositNavigationKeys.InitialTransactionParameter] = unknownTx
        });
        ctx.PaymentService
            .Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("Network timed out"));

        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.ParsedStatus, Is.EqualTo(DepositTransactionStatus.Unknown));
            Assert.That(ctx.ViewModel.HasError, Is.True);
            Assert.That(ctx.ViewModel.ShowRetryNewDepositButton, Is.False);
            Assert.That(ctx.ViewModel.ShowRefreshButton, Is.True);
        });
    }

    [Test]
    public async Task Deactivate_WhilePolling_StopsLoopCleanlyAndDiscardsLateResponse()
    {
        var delayStarted = new TaskCompletionSource();
        var delayCancelled = new TaskCompletionSource<bool>();
        var ctx = CreateContext(
            pollingIntervals: [TimeSpan.FromSeconds(30)],
            delayAsync: async (_, ct) =>
            {
                delayStarted.TrySetResult();
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), ct);
                }
                catch (OperationCanceledException)
                {
                    delayCancelled.TrySetResult(true);
                    throw;
                }
            });

        ctx.PaymentService
            .Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildTx("Pending"));

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId.ToString("D") });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyCommand.ExecuteAsync(null);
        await delayStarted.Task;

        ctx.ViewModel.Deactivate();
        Assert.That(await delayCancelled.Task, Is.True);
        if (ctx.ViewModel.ActivePollingTask is not null)
        {
            await ctx.ViewModel.ActivePollingTask;
        }

        Assert.That(ctx.ViewModel.IsPolling, Is.False);
    }

    [Test]
    public async Task ContinueSandboxPayment_WhenPendingAndUnexpired_OpensValidatedBrowser()
    {
        var ctx = CreateContext(pollingIntervals: []);
        var pendingTx = BuildTx("Pending");
        ctx.PaymentService
            .Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pendingTx);

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId.ToString("D") });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyCommand.ExecuteAsync(null);

        Assert.That(ctx.ViewModel.ShowContinuePaymentButton, Is.True);
        await ctx.ViewModel.ContinueSandboxPaymentCommand.ExecuteAsync(null);

        ctx.BrowserLauncher.Verify(
            b => b.OpenSandboxPaymentAsync(It.Is<Uri>(u => u.AbsoluteUri == ValidPayUrl), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [TestCase("Pending", 1, true)]
    [TestCase("Pending", 0, false)]
    [TestCase("Pending", -1, false)]
    [TestCase("Unknown", 1, false)]
    public async Task ContinuePayment_UsesBackendStatusAndStrictExpirationBoundary(string status, int secondsUntilExpiration, bool shouldOpen)
    {
        var ctx = CreateContext(pollingIntervals: []);
        var snapshot = BuildTx(status) with
        {
            PaymentUrl = ValidPayUrl,
            ExpiresAtUtc = ctx.Clock.GetUtcNow().AddSeconds(secondsUntilExpiration)
        };
        ctx.PaymentService.Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshot);

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId.ToString("D") });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyAsync();

        Assert.That(ctx.ViewModel.HasTransaction, Is.True);
        Assert.That(ctx.ViewModel.ShowContinuePaymentButton, Is.EqualTo(shouldOpen));
        await ctx.ViewModel.ContinueSandboxPaymentAsync();
        ctx.BrowserLauncher.Verify(
            b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()),
            shouldOpen ? Times.Once() : Times.Never());
    }

    [Test]
    public async Task DirectResult_WhenAmountRequiresReconfirmation_RefreshPreservesFlagAndPaymentStaysBlocked()
    {
        var ctx = CreateContext(pollingIntervals: []);
        var pending = BuildTx("Pending");
        var now = ctx.Clock.GetUtcNow();
        await ctx.AttemptStore.SaveAttemptAsync(new DepositAttemptRecord(
            StudentId, pending.RoomId, "idem-1", TxId, pending.TransactionCode, pending.PaymentUrl,
            pending.Status, pending.AmountVnd, now, pending.ExpiresAtUtc, now, AwaitingAmountReconfirmation: true));
        ctx.PaymentService.Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId.ToString("D") });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyAsync();

        var refreshed = pending with { UpdatedAtUtc = pending.UpdatedAtUtc.AddSeconds(1), ReconciliationAttempts = 2 };
        ctx.PaymentService.Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(refreshed);
        await ctx.ViewModel.RefreshStatusAsync();

        Assert.That(ctx.ViewModel.Transaction, Is.EqualTo(refreshed));
        Assert.That(ctx.ViewModel.ShowContinuePaymentButton, Is.False);
        Assert.That(ctx.ViewModel.ShowConfirmUpdatedAmountButton, Is.True);
        await ctx.ViewModel.ContinueSandboxPaymentAsync();
        await ctx.ViewModel.ConfirmUpdatedAmountCommand.ExecuteAsync(null);
        ctx.BrowserLauncher.Verify(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()), Times.Never);
        ctx.NavigationService.Verify(n => n.GoToAsync($"../{AppRoutes.DepositCheckout}?roomId=room-101"), Times.Once);
        var stored = await ctx.AttemptStore.GetAttemptByTransactionIdAsync(StudentId, TxId);
        Assert.That(stored?.AwaitingAmountReconfirmation, Is.True);
    }

    [TestCase("Pending", false)]
    [TestCase("Pending", true)]
    [TestCase("Succeeded", false)]
    [TestCase("Failed", false)]
    public async Task Refresh_WhenAttemptStorageFails_ShowsBackendSnapshotAndBlocksPaymentActions(
        string backendStatus, bool awaitingReconfirmation)
    {
        var ctx = CreateContext(pollingIntervals: []);
        var pending = BuildTx("Pending");
        var now = ctx.Clock.GetUtcNow();
        await ctx.AttemptStore.SaveAttemptAsync(new DepositAttemptRecord(
            StudentId, pending.RoomId, "idem-1", TxId, pending.TransactionCode, pending.PaymentUrl,
            pending.Status, pending.AmountVnd, now, pending.ExpiresAtUtc, now,
            AwaitingAmountReconfirmation: awaitingReconfirmation));
        ctx.PaymentService.Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["transactionId"] = TxId.ToString("D") });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.InitializeAndVerifyAsync();

        Assert.That(ctx.ViewModel.ShowContinuePaymentButton, Is.EqualTo(!awaitingReconfirmation));
        Assert.That(ctx.ViewModel.ShowConfirmUpdatedAmountButton, Is.EqualTo(awaitingReconfirmation));
        ctx.Storage.FailWrites = true;
        var updatedAt = pending.UpdatedAtUtc.AddMinutes(1);
        var snapshot = BuildTx(backendStatus, updatedAtUtc: updatedAt,
            paidAtUtc: backendStatus == "Succeeded" ? updatedAt : null);
        ctx.PaymentService.Setup(s => s.ReconcilePaymentAsync(TxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshot);
        await ctx.ViewModel.RefreshStatusAsync();

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.Transaction, Is.EqualTo(snapshot));
            Assert.That(ctx.ViewModel.StatusSemanticKey, Is.EqualTo(backendStatus));
            Assert.That(ctx.ViewModel.ShowContinuePaymentButton, Is.False);
            Assert.That(ctx.ViewModel.ShowConfirmUpdatedAmountButton, Is.False);
            Assert.That(ctx.ViewModel.ShowRetryNewDepositButton, Is.False);
            Assert.That(ctx.ViewModel.ErrorMessage, Does.Contain("saved deposit attempt"));
        });
        await ctx.ViewModel.ContinueSandboxPaymentAsync();
        await ctx.ViewModel.ConfirmUpdatedAmountCommand.ExecuteAsync(null);
        await ctx.ViewModel.RetryNewDepositAsync();
        ctx.BrowserLauncher.Verify(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()), Times.Never);
        ctx.NavigationService.Verify(n => n.GoToAsync(It.IsAny<string>()), Times.Never);

        if (backendStatus == "Pending")
        {
            ctx.Storage.FailWrites = false;
            await ctx.ViewModel.RefreshStatusAsync();
            Assert.That(ctx.ViewModel.ErrorMessage, Is.Null);
            Assert.That(ctx.ViewModel.ShowContinuePaymentButton, Is.EqualTo(!awaitingReconfirmation));
            Assert.That(ctx.ViewModel.ShowConfirmUpdatedAmountButton, Is.EqualTo(awaitingReconfirmation));
        }
    }

    private static DepositTransactionDto BuildTx(
        string status,
        string? failureCode = null,
        string? failureReason = null,
        DateTimeOffset? updatedAtUtc = null,
        DateTimeOffset? paidAtUtc = null) =>
        new(
            TransactionId: TxId,
            TransactionCode: "DEP20261216100000D1A4C9F81234",
            StudentId: StudentId,
            LandlordId: LandlordId,
            RoomId: "room-101",
            RoomTitle: "Bright Studio Near ICTU",
            AmountVnd: 1_500_000m,
            Currency: "VND",
            Provider: "MoMo",
            Environment: "Sandbox",
            ProviderOrderId: "DEP20261216100000D1A4C9F81234",
            ProviderTransactionId: status == "Succeeded" ? "99887766" : null,
            PaymentUrl: status == "Pending" ? ValidPayUrl : null,
            Status: status,
            FailureCode: failureCode,
            FailureReason: failureReason,
            ManualReviewReason: null,
            CreatedAtUtc: DateTimeOffset.Parse("2026-12-16T10:00:00Z"),
            UpdatedAtUtc: updatedAtUtc ?? DateTimeOffset.Parse("2026-12-16T10:00:05Z"),
            ExpiresAtUtc: DateTimeOffset.Parse("2026-12-16T10:15:00Z"),
            PaidAtUtc: paidAtUtc,
            LastReconciledAtUtc: DateTimeOffset.Parse("2026-12-16T10:00:06Z"),
            ReconciliationAttempts: 1);

    private static ResultTestContext CreateContext(
        IReadOnlyList<TimeSpan> pollingIntervals,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        var clock = new AdjustableTimeProvider(DateTimeOffset.Parse("2026-12-16T10:00:00Z"));
        var session = new FakeSessionState(new AuthUser(StudentId, "student@ictu.edu.vn", UserRoleConstants.Student, "Local", true), epoch: 1);
        var storage = new InMemorySecureStorage();
        var attemptStore = new SecureDepositAttemptStore(storage, session, clock);
        var callbackCoordinator = new DepositPaymentCallbackCoordinator(session, clock);

        var paymentService = new Mock<IDepositPaymentService>();
        var browserLauncher = new Mock<IPaymentBrowserLauncher>();
        browserLauncher
            .Setup(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var navigationService = new Mock<INavigationService>();
        navigationService.Setup(n => n.GoToAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        var vm = new DepositPaymentResultViewModel(
            paymentService.Object,
            attemptStore,
            new SandboxPaymentUrlValidator(),
            browserLauncher.Object,
            callbackCoordinator,
            navigationService.Object,
            session,
            clock,
            pollingIntervals,
            delayAsync);

        return new ResultTestContext(vm, paymentService, browserLauncher, navigationService, attemptStore, callbackCoordinator, session, clock, storage);
    }

    private sealed record ResultTestContext(
        DepositPaymentResultViewModel ViewModel,
        Mock<IDepositPaymentService> PaymentService,
        Mock<IPaymentBrowserLauncher> BrowserLauncher,
        Mock<INavigationService> NavigationService,
        SecureDepositAttemptStore AttemptStore,
        DepositPaymentCallbackCoordinator CallbackCoordinator,
        FakeSessionState Session,
        AdjustableTimeProvider Clock,
        InMemorySecureStorage Storage);
}
