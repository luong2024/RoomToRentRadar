using System.Globalization;
using System.Net;
using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.Deposits;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.ViewModels.Deposits;
using static RoomToRentRadarUnitTests.Features.Deposits.DepositAttemptStoreAndCallbackTests;

namespace RoomToRentRadarUnitTests.Features.Deposits;

[TestFixture]
public sealed class DepositCheckoutViewModelTests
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

    [Test]
    public async Task LoadCheckout_ValidEligibleRoom_DistinguishesMonthlyRentAndDepositAmount()
    {
        var ctx = CreateContext(BuildEligibleRoom(price: 3_500_000m, deposit: 1_500_000m));
        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();

        await ctx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.HasSummary, Is.True);
            Assert.That(ctx.ViewModel.IsRoomEligible, Is.True);
            Assert.That(ctx.ViewModel.CanConfirmPayment, Is.True);
            Assert.That(ctx.ViewModel.MonthlyRentDisplay, Does.Contain("3,500,000"));
            Assert.That(ctx.ViewModel.DepositAmountDisplay, Does.Contain("1,500,000"));
            Assert.That(ctx.ViewModel.TotalAmountDisplay, Is.EqualTo(ctx.ViewModel.DepositAmountDisplay));
            Assert.That(ctx.ViewModel.MonthlyRentDisplay, Is.Not.EqualTo(ctx.ViewModel.DepositAmountDisplay));
            Assert.That(ctx.ViewModel.Summary!.StudentEmail, Is.EqualTo("student@ictu.edu.vn"));
            Assert.That(ctx.ViewModel.Summary.ProviderDisplayName, Is.EqualTo("MoMo"));
        });

        // Verify LoadCheckout / OnAppearing never auto-submits payment!
        ctx.PaymentService.Verify(
            s => s.CreateDepositTransactionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task LoadCheckout_NonStudentRoleOrMissingRoomOrIneligibleRoom_BlocksCheckout()
    {
        // Landlord role blocked
        var landlordCtx = CreateContext(
            BuildEligibleRoom(),
            user: new AuthUser(LandlordId, "landlord@ictu.edu.vn", UserRoleConstants.Landlord, "Local", true));
        landlordCtx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        landlordCtx.ViewModel.Activate();
        await landlordCtx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(landlordCtx.ViewModel.HasLoadError, Is.True);
            Assert.That(landlordCtx.ViewModel.CanConfirmPayment, Is.False);
        });

        // Missing room
        var missingCtx = CreateContext(room: null);
        missingCtx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-404" });
        missingCtx.ViewModel.Activate();
        await missingCtx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(missingCtx.ViewModel.HasLoadError, Is.True);
            Assert.That(missingCtx.ViewModel.CanConfirmPayment, Is.False);
        });

        // Zero / invalid deposit amount
        var invalidDepositCtx = CreateContext(BuildEligibleRoom(deposit: 500m));
        invalidDepositCtx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        invalidDepositCtx.ViewModel.Activate();
        await invalidDepositCtx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(invalidDepositCtx.ViewModel.IsRoomEligible, Is.False);
            Assert.That(invalidDepositCtx.ViewModel.HasEligibilityWarning, Is.True);
            Assert.That(invalidDepositCtx.ViewModel.CanConfirmPayment, Is.False);
        });

        // Unavailable room (AvailableRoomCount == 0)
        var fullRoom = BuildEligibleRoom();
        fullRoom.AvailableRoomCount = 0;
        var fullCtx = CreateContext(fullRoom);
        fullCtx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        fullCtx.ViewModel.Activate();
        await fullCtx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);
        Assert.That(fullCtx.ViewModel.CanConfirmPayment, Is.False);
    }

    [Test]
    public async Task LoadCheckout_StorageUnavailable_BlocksCreationUntilRetrySucceeds()
    {
        var ctx = CreateContext(BuildEligibleRoom());
        ctx.PaymentService.SetupSequence(s => s.GetActiveDepositAsync("room-101", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DepositApiException(HttpStatusCode.ServiceUnavailable, "deposit_storage_unavailable"))
            .ReturnsAsync((DepositSummaryDto?)null);
        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();

        await ctx.ViewModel.LoadCheckoutAsync();
        Assert.That(ctx.ViewModel.LoadError, Is.EqualTo(LocalizationResourceManager.Instance["Deposit_Error_ServiceUnavailable"]));
        Assert.That(ctx.ViewModel.CanConfirmPayment, Is.False);
        await ctx.ViewModel.ConfirmAndPayAsync();

        await ctx.ViewModel.LoadCheckoutAsync();
        Assert.That(ctx.ViewModel.HasLoadError, Is.False);
        Assert.That(ctx.ViewModel.CanConfirmPayment, Is.True);
        ctx.PaymentService.Verify(s => s.CreateDepositTransactionAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task LoadCheckout_ResumesServerDepositWithoutLocalAttemptOrNewCreate()
    {
        var ctx = CreateContext(BuildEligibleRoom());
        var transaction = BuildTx("Pending");
        var active = new DepositSummaryDto(transaction.TransactionId, transaction.TransactionCode,
            transaction.RoomId, transaction.RoomTitle, transaction.AmountVnd, transaction.Currency,
            transaction.Status, transaction.FailureCode, transaction.CreatedAtUtc, transaction.ExpiresAtUtc, null);
        ctx.PaymentService.Setup(s => s.GetActiveDepositAsync("room-101", It.IsAny<CancellationToken>()))
            .ReturnsAsync(active);

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutAsync();

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.HasActiveTransactionToResume, Is.True);
            Assert.That(ctx.ViewModel.CanConfirmPayment, Is.False);
            Assert.That(ctx.ViewModel.CanOpenExistingResult, Is.True);
        });
        await ctx.ViewModel.ConfirmAndPayAsync();
        await ctx.ViewModel.OpenExistingResultAsync();

        ctx.PaymentService.Verify(s => s.CreateDepositTransactionAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        ctx.NavigationService.Verify(s => s.GoToAsync(
            $"../{AppRoutes.DepositPaymentResult}?transactionId={TxId:D}", It.IsAny<IDictionary<string, object>>()), Times.Once);
    }

    [Test]
    public async Task ConfirmAndPay_DoubleClick_SubmitsOnlyOneCreateRequest()
    {
        var gate = new TaskCompletionSource<CreateDepositResponse>();
        var ctx = CreateContext(BuildEligibleRoom());
        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(gate.Task);

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);

        var first = ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);
        var second = ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);

        Assert.That(ctx.ViewModel.IsSubmitting, Is.True);
        Assert.That(ctx.ViewModel.ShouldBlockNavigation(), Is.True);

        gate.SetResult(new CreateDepositResponse(BuildTx(status: "Pending"), false, false));
        await Task.WhenAll(first, second);

        ctx.PaymentService.Verify(
            s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);
        ctx.BrowserLauncher.Verify(
            b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()),
            Times.Never);
        ctx.NavigationService.Verify(
            n => n.GoToAsync(
                It.Is<string>(r => r.StartsWith($"../{AppRoutes.DepositPaymentResult}?transactionId={TxId:D}", StringComparison.Ordinal)),
                It.IsAny<IDictionary<string, object>>()),
            Times.Once);
        Assert.That(ctx.ViewModel.ShouldBlockNavigation(), Is.False);
    }

    [Test]
    public async Task ConfirmAndPay_AppShellGuard_AllowsOnlyTheInternalResultHandoffDuringSubmit()
    {
        var ctx = CreateContext(BuildEligibleRoom());
        var response = new TaskCompletionSource<CreateDepositResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resultRoute = $"../{AppRoutes.DepositPaymentResult}?transactionId={TxId:D}";
        var page = new Microsoft.Maui.Controls.ContentPage { BindingContext = ctx.ViewModel };

        bool IsCancelled(string route)
        {
            var target = new Microsoft.Maui.Controls.ShellNavigationState(route);
            return global::RoomToRentRadar.AppShell.ShouldCancelNavigationForActiveSubmission(
                page, isRedirecting: false, isAuthenticated: true, target.Location.OriginalString);
        }

        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(response.Task);
        ctx.NavigationService
            .Setup(s => s.GoToAsync(resultRoute, It.IsAny<IDictionary<string, object>>()))
            .Returns(() =>
            {
                Assert.That(ctx.ViewModel.IsSubmitting, Is.True);
                Assert.That(IsCancelled(".."), Is.True);
                Assert.That(IsCancelled($"//{AppRoutes.Profile}"), Is.True);
                Assert.That(IsCancelled($"../{AppRoutes.DepositPaymentResult}?transactionId={Guid.Empty:D}"), Is.True);
                Assert.That(IsCancelled(resultRoute), Is.False);
                return Task.CompletedTask;
            });

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutAsync();

        var submit = ctx.ViewModel.ConfirmAndPayAsync();
        Assert.That(IsCancelled(resultRoute), Is.True);
        response.SetResult(new CreateDepositResponse(BuildTx(status: "Pending"), false, false));
        await submit;

        ctx.NavigationService.Verify(s => s.GoToAsync(resultRoute, It.IsAny<IDictionary<string, object>>()), Times.Once);
        Assert.That(IsCancelled(".."), Is.False);
    }

    [Test]
    public async Task ConfirmAndPay_WhenBackendAmountDiffers_RequiresExplicitReconfirmationWithoutCreatingDuplicate()
    {
        var ctx = CreateContext(BuildEligibleRoom(deposit: 1_500_000m));
        var updatedTx = BuildTx(status: "Pending", amountVnd: 2_000_000m);
        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateDepositResponse(updatedTx, false, false));

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);

        // First submit receives updated amount -> must stop and ask user to reconfirm!
        await ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.RequiresAmountReconfirmation, Is.True);
            Assert.That(ctx.ViewModel.Summary!.DepositAmountVnd, Is.EqualTo(2_000_000m));
            Assert.That(ctx.ViewModel.Summary.ProviderDisplayName, Is.EqualTo("MoMo"));
            Assert.That(ctx.ViewModel.AmountDriftWarningMessage, Does.Contain("1,500,000").And.Contain("2,000,000"));
            Assert.That(ctx.ViewModel.AmountDriftWarningMessage, Does.Not.Contain("Sandbox").IgnoreCase);
            Assert.That(ctx.ViewModel.CanConfirmPayment, Is.True);
        });
        ctx.BrowserLauncher.Verify(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()), Times.Never);

        Assert.That(ctx.ViewModel.CanOpenExistingResult, Is.False);
        Assert.That(ctx.ViewModel.CanReopenSandboxPayment, Is.False);
        await ctx.ViewModel.OpenExistingResultAsync();
        await ctx.ViewModel.ReopenSandboxPaymentAsync();
        ctx.NavigationService.Verify(n => n.GoToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>()), Times.Never);

        var stored = await ctx.AttemptStore.GetAttemptByTransactionIdAsync(StudentId, TxId);
        Assert.That(stored?.AwaitingAmountReconfirmation, Is.True);
        ctx.Storage.FailWrites = true;
        await ctx.ViewModel.ConfirmAndPayAsync();
        Assert.That(ctx.ViewModel.RequiresAmountReconfirmation, Is.True);
        Assert.That(ctx.ViewModel.CanOpenExistingResult, Is.False);
        ctx.BrowserLauncher.Verify(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()), Times.Never);

        ctx.Storage.FailWrites = false;
        await ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);
        stored = await ctx.AttemptStore.GetAttemptByTransactionIdAsync(StudentId, TxId);
        Assert.That(stored?.AwaitingAmountReconfirmation, Is.False);

        ctx.PaymentService.Verify(
            s => s.CreateDepositTransactionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Once);
        ctx.BrowserLauncher.Verify(
            b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task ConfirmAndPay_WhenSecureStorageWriteFails_SkipsPostUntilTheSameKeyIsDurable()
    {
        var ctx = CreateContext(BuildEligibleRoom());
        ctx.Storage.FailWrites = true;
        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutAsync();

        await ctx.ViewModel.ConfirmAndPayAsync();

        var originalKey = ctx.ViewModel.ActiveAttempt?.IdempotencyKey;
        Assert.That(originalKey, Is.Not.Null.And.Not.Empty);
        Assert.That(ctx.ViewModel.SubmissionError, Does.Contain("saved deposit attempt"));
        Assert.That(await ctx.AttemptStore.GetActiveAttemptForRoomAsync(StudentId, "room-101"), Is.Null);
        ctx.PaymentService.Verify(
            s => s.CreateDepositTransactionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);

        ctx.Storage.FailWrites = false;
        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", originalKey!, It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                using var restartedStore = new SecureDepositAttemptStore(ctx.Storage, ctx.Session, ctx.Clock);
                var persisted = await restartedStore.GetActiveAttemptForRoomAsync(StudentId, "room-101");
                Assert.That(persisted?.IdempotencyKey, Is.EqualTo(originalKey));
                return new CreateDepositResponse(BuildTx(status: "Pending"), false, false);
            });

        await ctx.ViewModel.ConfirmAndPayAsync();
        ctx.PaymentService.Verify(
            s => s.CreateDepositTransactionAsync("room-101", originalKey!, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Test]
    public async Task ConfirmAndPay_WhenRoomBecomesIneligible_ReplaysOnlyTheExistingKeyAndChecksOriginalAmount()
    {
        var room = BuildEligibleRoom(deposit: 2_000_000m);
        room.AvailableRoomCount = 0;
        var ctx = CreateContext(room);
        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutAsync();
        Assert.That(ctx.ViewModel.CanConfirmPayment, Is.False);
        await ctx.ViewModel.ConfirmAndPayAsync();
        ctx.PaymentService.Verify(
            s => s.CreateDepositTransactionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);

        const string originalKey = "preexisting-key";
        var now = ctx.Clock.GetUtcNow();
        await ctx.AttemptStore.SaveAttemptAsync(new DepositAttemptRecord(
            StudentId, "room-101", originalKey, null, null, null, null, 1_500_000m, now, null, now));
        await ctx.ViewModel.LoadCheckoutAsync();

        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", originalKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateDepositResponse(BuildTx(status: "Pending", amountVnd: 2_000_000m), true, false));

        Assert.That(ctx.ViewModel.IsRoomEligible, Is.False);
        Assert.That(ctx.ViewModel.CanConfirmPayment, Is.True);
        await ctx.ViewModel.ConfirmAndPayAsync();

        ctx.PaymentService.Verify(
            s => s.CreateDepositTransactionAsync("room-101", originalKey, It.IsAny<CancellationToken>()), Times.Once);
        ctx.PaymentService.Verify(
            s => s.GetActiveDepositAsync("room-101", It.IsAny<CancellationToken>()), Times.Once);
        ctx.PaymentService.VerifyNoOtherCalls();
        Assert.That(ctx.ViewModel.RequiresAmountReconfirmation, Is.True);
        ctx.BrowserLauncher.Verify(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Retry_WhenReplayedAmountMatchesStoredAttemptButDiffersFromDisplayedAmount_RequiresReconfirmation()
    {
        var ctx = CreateContext(BuildEligibleRoom(deposit: 1_500_000m));
        const string originalKey = "existing-retry-key";
        var now = ctx.Clock.GetUtcNow();
        await ctx.AttemptStore.SaveAttemptAsync(new DepositAttemptRecord(
            StudentId, "room-101", originalKey, null, null, null, null, 2_000_000m, now, null, now));
        var replay = BuildTx(status: "Pending", amountVnd: 2_000_000m);
        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", originalKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateDepositResponse(replay, IsIdempotentReplay: true, IsUncertainAccepted: false));
        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutAsync();

        Assert.That(ctx.ViewModel.Summary?.DepositAmountVnd, Is.EqualTo(1_500_000m));
        await ctx.ViewModel.ConfirmAndPayAsync();

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.RequiresAmountReconfirmation, Is.True);
            Assert.That(ctx.ViewModel.PreviousDisplayedAmountVnd, Is.EqualTo(1_500_000m));
            Assert.That(ctx.ViewModel.Summary?.DepositAmountVnd, Is.EqualTo(2_000_000m));
        });
        ctx.BrowserLauncher.Verify(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()), Times.Never);
        ctx.NavigationService.Verify(n => n.GoToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>()), Times.Never);

        await ctx.ViewModel.ConfirmAndPayAsync();

        ctx.PaymentService.Verify(s => s.CreateDepositTransactionAsync("room-101", originalKey, It.IsAny<CancellationToken>()), Times.Once);
        ctx.BrowserLauncher.Verify(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()), Times.Never);
        ctx.NavigationService.Verify(n => n.GoToAsync(
            $"../{AppRoutes.DepositPaymentResult}?transactionId={TxId:D}", It.IsAny<IDictionary<string, object>>()), Times.Once);
    }

    [TestCase("Pending", 1, true)]
    [TestCase("Pending", 0, false)]
    [TestCase("Pending", -1, false)]
    [TestCase("Pending", null, false)]
    [TestCase("Unknown", 1, false)]
    public async Task ReopenPayment_UsesPersistedStatusAndStrictExpirationBoundary(
        string status, int? secondsUntilExpiration, bool shouldOpen)
    {
        var ctx = CreateContext(BuildEligibleRoom());
        var now = ctx.Clock.GetUtcNow();
        var expiry = secondsUntilExpiration.HasValue ? now.AddSeconds(secondsUntilExpiration.Value) : (DateTimeOffset?)null;
        await ctx.AttemptStore.SaveAttemptAsync(new DepositAttemptRecord(
            StudentId, "room-101", "idem-1", TxId, "DEP123", ValidPayUrl, status, 1_500_000m, now, expiry, now));

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutAsync();

        Assert.That(ctx.ViewModel.CanOpenExistingResult, Is.True);
        Assert.That(ctx.ViewModel.CanReopenSandboxPayment, Is.EqualTo(shouldOpen));
        await ctx.ViewModel.ReopenSandboxPaymentAsync();
        ctx.BrowserLauncher.Verify(
            b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()),
            shouldOpen ? Times.Once() : Times.Never());
    }

    [Test]
    public async Task ConfirmAndPay_WhenPendingSessionIsAlreadyExpired_OnlyOpensResult()
    {
        var ctx = CreateContext(BuildEligibleRoom());
        var expired = BuildTx(status: "Pending") with { ExpiresAtUtc = ctx.Clock.GetUtcNow() };
        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateDepositResponse(expired, true, false));

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutAsync();
        await ctx.ViewModel.ConfirmAndPayAsync();

        Assert.That(ctx.ViewModel.CanReopenSandboxPayment, Is.False);
        ctx.BrowserLauncher.Verify(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()), Times.Never);
        ctx.NavigationService.Verify(s => s.GoToAsync(
            $"../{AppRoutes.DepositPaymentResult}?transactionId={TxId:D}", It.IsAny<IDictionary<string, object>>()), Times.Once);
    }

    [Test]
    public async Task ConfirmAndPay_WhenCreateTimesOut_RetryPreservesExactIdempotencyKey()
    {
        var sentKeys = new List<string>();
        var call = 0;
        var ctx = CreateContext(BuildEligibleRoom());
        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>((_, key, _) =>
            {
                sentKeys.Add(key);
                call++;
                if (call == 1)
                {
                    throw new TimeoutException("Timed out");
                }

                return Task.FromResult(new CreateDepositResponse(BuildTx("Pending"), IsIdempotentReplay: true, IsUncertainAccepted: false));
            });

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);

        await ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.IsUncertainCreateState, Is.True);
            Assert.That(ctx.ViewModel.HasSubmissionError, Is.True);
            Assert.That(ctx.ViewModel.CanConfirmPayment, Is.True);
        });

        // Retry safely -> must send the EXACT same Idempotency-Key!
        await ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(sentKeys, Has.Count.EqualTo(2));
            Assert.That(sentKeys[1], Is.EqualTo(sentKeys[0]));
            Assert.That(ctx.ViewModel.IsUncertainCreateState, Is.False);
        });
    }

    [Test]
    public async Task ConfirmAndPay_WhenNonSandboxPaymentUrlReturned_BlocksBrowserAndPreservesTransaction()
    {
        var ctx = CreateContext(BuildEligibleRoom());
        var maliciousTx = BuildTx("Pending", paymentUrl: "https://payment.momo.vn/live-checkout");
        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateDepositResponse(maliciousTx, false, false));

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);

        await ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);

        ctx.BrowserLauncher.Verify(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.CanReopenSandboxPayment, Is.False);
            Assert.That(ctx.ViewModel.CanConfirmPayment, Is.False);
            Assert.That(ctx.ViewModel.CanOpenExistingResult, Is.True);
        });
    }

    [Test]
    public async Task ConfirmAndPay_WhenBrowserLaunchOrNavigationFails_PreservesTransactionAndDisablesDuplicateCreate()
    {
        // Browser launch fails after the user explicitly requests it.
        var browserFailCtx = CreateContext(BuildEligibleRoom(), browserOpenResult: false);
        browserFailCtx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateDepositResponse(BuildTx("Pending"), false, false));
        browserFailCtx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        browserFailCtx.ViewModel.Activate();
        await browserFailCtx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);

        await browserFailCtx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);
        await browserFailCtx.ViewModel.ReopenSandboxPaymentAsync();

        Assert.Multiple(() =>
        {
            Assert.That(browserFailCtx.ViewModel.HasSubmissionError, Is.True);
            Assert.That(browserFailCtx.ViewModel.CanConfirmPayment, Is.False);
            Assert.That(browserFailCtx.ViewModel.CanReopenSandboxPayment, Is.True);
            Assert.That(browserFailCtx.ViewModel.CanOpenExistingResult, Is.True);
        });

        // Navigation fails after successful creation.
        var navFailCtx = CreateContext(BuildEligibleRoom());
        navFailCtx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateDepositResponse(BuildTx("Pending"), false, false));
        navFailCtx.NavigationService
            .Setup(n => n.GoToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>()))
            .ThrowsAsync(new InvalidOperationException("Shell unavailable"));

        navFailCtx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        navFailCtx.ViewModel.Activate();
        await navFailCtx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);

        await navFailCtx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(navFailCtx.ViewModel.HasPendingResultNavigation, Is.True);
            Assert.That(navFailCtx.ViewModel.CanConfirmPayment, Is.False);
            Assert.That(navFailCtx.ViewModel.CanOpenExistingResult, Is.True);
        });
    }

    [Test]
    public async Task ConfirmAndPay_WhenLogoutOccursInFlight_CancelsAndClearsCheckoutState()
    {
        var requestStarted = new TaskCompletionSource();
        var ctx = CreateContext(BuildEligibleRoom());
        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(async (_, _, ct) =>
            {
                requestStarted.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return new CreateDepositResponse(BuildTx("Pending"), false, false);
            });

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);

        var submitTask = ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);
        await requestStarted.Task;

        ctx.Session.SignOut();
        await submitTask;

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.Summary, Is.Null);
            Assert.That(ctx.ViewModel.CreatedTransaction, Is.Null);
            Assert.That(ctx.ViewModel.IsSubmitting, Is.False);
            Assert.That(ctx.ViewModel.ShouldBlockNavigation(), Is.False);
        });
        ctx.BrowserLauncher.Verify(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task LoadCheckout_WhenActivePersistedTransactionExists_PreventsNewCreateAndEnablesResume()
    {
        var ctx = CreateContext(BuildEligibleRoom());
        var now = ctx.Clock.GetUtcNow();
        await ctx.AttemptStore.SaveAttemptAsync(new DepositAttemptRecord(
            StudentId, "room-101", "idem-existing", TxId, "DEP2026EXIST", ValidPayUrl, "Pending", 1_500_000m,
            now, now.AddMinutes(15), now, BrowserLaunched: true));

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.HasActiveTransactionToResume, Is.True);
            Assert.That(ctx.ViewModel.CanConfirmPayment, Is.False);
            Assert.That(ctx.ViewModel.CanOpenExistingResult, Is.True);
            Assert.That(ctx.ViewModel.CanReopenSandboxPayment, Is.True);
            Assert.That(ctx.ViewModel.ActiveAttemptStatusNotice, Does.Contain("DEP2026EXIST"));
        });
    }

    [Test]
    public async Task ConfirmAndPay_When202AcceptedUnknown_NavigatesToResultWithoutLaunchingBrowser()
    {
        var ctx = CreateContext(BuildEligibleRoom());
        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreateDepositResponse(BuildTx("Unknown", paymentUrl: null), IsIdempotentReplay: false, IsUncertainAccepted: true));

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);
        await ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);

        ctx.BrowserLauncher.Verify(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()), Times.Never);
        ctx.NavigationService.Verify(
            n => n.GoToAsync(
                It.Is<string>(r => r.StartsWith($"../{AppRoutes.DepositPaymentResult}?transactionId={TxId:D}", StringComparison.Ordinal)),
                It.IsAny<IDictionary<string, object>>()),
            Times.Once);
    }

    [Test]
    public async Task ConfirmAndPay_When409RequestInProgress_RespectsCooldownAndReusesIdempotencyKey()
    {
        var keys = new List<string>();
        var call = 0;
        var ctx = CreateContext(BuildEligibleRoom());
        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>((_, key, _) =>
            {
                keys.Add(key);
                if (++call == 1)
                {
                    throw new DepositApiException(HttpStatusCode.Conflict, "request_in_progress", TimeSpan.FromSeconds(5));
                }

                return Task.FromResult(new CreateDepositResponse(BuildTx("Pending"), IsIdempotentReplay: true, IsUncertainAccepted: false));
            });

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);

        await ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);
        Assert.That(ctx.ViewModel.IsUncertainCreateState, Is.True);

        // Attempt before cooldown finishes is blocked client-side without hitting API.
        await ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);
        Assert.That(keys, Has.Count.EqualTo(1));

        // After cooldown elapses, retry sends exact same Idempotency-Key!
        ctx.Clock.Advance(TimeSpan.FromSeconds(6));
        await ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(keys, Has.Count.EqualTo(2));
            Assert.That(keys[1], Is.EqualTo(keys[0]));
        });
    }

    [Test]
    public async Task ConfirmAndPay_When409ActiveDepositExists_ShowsClearErrorAndRemovesUncreatedAttempt()
    {
        var ctx = CreateContext(BuildEligibleRoom());
        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DepositApiException(HttpStatusCode.Conflict, "active_deposit_already_exists"));

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);
        await ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);

        var remaining = await ctx.AttemptStore.GetActiveAttemptForRoomAsync(StudentId, "room-101");
        Assert.Multiple(() =>
        {
            Assert.That(ctx.ViewModel.HasSubmissionError, Is.True);
            Assert.That(ctx.ViewModel.IsUncertainCreateState, Is.False);
            Assert.That(remaining, Is.Null);
        });
    }

    [Test]
    public async Task ConfirmAndPay_WhenHttp500_PreservesExactIdempotencyKeyForSafeRetry()
    {
        var keys = new List<string>();
        var call = 0;
        var ctx = CreateContext(BuildEligibleRoom());
        ctx.PaymentService
            .Setup(s => s.CreateDepositTransactionAsync("room-101", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>((_, key, _) =>
            {
                keys.Add(key);
                if (++call == 1)
                {
                    throw new DepositApiException(HttpStatusCode.InternalServerError);
                }

                return Task.FromResult(new CreateDepositResponse(BuildTx("Pending"), IsIdempotentReplay: true, IsUncertainAccepted: false));
            });

        ctx.ViewModel.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-101" });
        ctx.ViewModel.Activate();
        await ctx.ViewModel.LoadCheckoutCommand.ExecuteAsync(null);

        await ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);
        Assert.That(ctx.ViewModel.IsUncertainCreateState, Is.True);

        await ctx.ViewModel.ConfirmAndPayCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(keys, Has.Count.EqualTo(2));
            Assert.That(keys[1], Is.EqualTo(keys[0]));
        });
    }

    private static RoomDetailModel BuildEligibleRoom(decimal price = 3_500_000m, decimal? deposit = 1_500_000m) =>
        new()
        {
            Id = "room-101",
            Title = "Bright Studio Near ICTU Campus With Very Long Descriptive Title For Wrapping Verification",
            UnitLabel = "P204",
            Address = "123 Z115 Street, Thai Nguyen",
            Price = price,
            Deposit = deposit,
            Status = ListingStatus.Available,
            IsAvailable = true,
            AvailableRoomCount = 2,
            LandlordName = "Nguyen Van A",
            ImageUrls = ["https://cdn.example.com/room-101.jpg"]
        };

    private static DepositTransactionDto BuildTx(
        string status,
        decimal amountVnd = 1_500_000m,
        string? paymentUrl = ValidPayUrl) =>
        new(
            TransactionId: TxId,
            TransactionCode: "DEP20261216100000D1A4C9F81234",
            StudentId: StudentId,
            LandlordId: LandlordId,
            RoomId: "room-101",
            RoomTitle: "Bright Studio Near ICTU",
            AmountVnd: amountVnd,
            Currency: "VND",
            Provider: "MoMo",
            Environment: "Sandbox",
            ProviderOrderId: "DEP20261216100000D1A4C9F81234",
            ProviderTransactionId: null,
            PaymentUrl: paymentUrl,
            Status: status,
            FailureCode: null,
            FailureReason: null,
            ManualReviewReason: null,
            CreatedAtUtc: DateTimeOffset.Parse("2026-12-16T10:00:00Z"),
            UpdatedAtUtc: DateTimeOffset.Parse("2026-12-16T10:00:01Z"),
            ExpiresAtUtc: DateTimeOffset.Parse("2026-12-16T10:15:00Z"),
            PaidAtUtc: null,
            LastReconciledAtUtc: null,
            ReconciliationAttempts: 0);

    private static CheckoutTestContext CreateContext(
        RoomDetailModel? room,
        AuthUser? user = null,
        bool browserOpenResult = true)
    {
        var clock = new AdjustableTimeProvider(DateTimeOffset.Parse("2026-12-16T10:00:00Z"));
        var authUser = user ?? new AuthUser(StudentId, "student@ictu.edu.vn", UserRoleConstants.Student, "Local", true);
        var session = new FakeSessionState(authUser, epoch: 1);
        var storage = new InMemorySecureStorage();
        var attemptStore = new SecureDepositAttemptStore(storage, session, clock);
        var callbackCoordinator = new DepositPaymentCallbackCoordinator(session, clock);

        var roomService = new Mock<IRoomDetailService>();
        roomService
            .Setup(s => s.GetRoomDetailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(room);

        var paymentService = new Mock<IDepositPaymentService>();
        var browserLauncher = new Mock<IPaymentBrowserLauncher>();
        browserLauncher
            .Setup(b => b.OpenSandboxPaymentAsync(It.IsAny<Uri>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(browserOpenResult);

        var navigationService = new Mock<INavigationService>();
        navigationService
            .Setup(n => n.GoToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>()))
            .Returns(Task.CompletedTask);
        navigationService
            .Setup(n => n.GoToAsync(It.IsAny<string>()))
            .Returns(Task.CompletedTask);

        var vm = new DepositCheckoutViewModel(
            roomService.Object,
            paymentService.Object,
            attemptStore,
            new SandboxPaymentUrlValidator(),
            browserLauncher.Object,
            callbackCoordinator,
            navigationService.Object,
            session,
            clock);

        return new CheckoutTestContext(vm, paymentService, browserLauncher, navigationService, attemptStore, callbackCoordinator, session, clock, storage);
    }

    private sealed record CheckoutTestContext(
        DepositCheckoutViewModel ViewModel,
        Mock<IDepositPaymentService> PaymentService,
        Mock<IPaymentBrowserLauncher> BrowserLauncher,
        Mock<INavigationService> NavigationService,
        SecureDepositAttemptStore AttemptStore,
        DepositPaymentCallbackCoordinator CallbackCoordinator,
        FakeSessionState Session,
        AdjustableTimeProvider Clock,
        InMemorySecureStorage Storage);
}
