using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Application.UseCases.Payments;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Datastore.Sqlite.Transactions;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Application.Payments;

/// <summary>
/// US15/T15.2 payment attempt, cancellation and checkout launcher use cases (UC-54, BR-PAY-05/07/08/12)
/// against real SQLite repositories, a BEGIN IMMEDIATE unit of work, a fixed clock and a deterministic
/// in-memory payment provider fake.
/// </summary>
[TestFixture]
public class PaymentAttemptCancelAndLauncherUseCasesTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
    private const string PayerId = "student-payer";
    private const string OtherPayerId = "student-other";
    private const string LandlordId = "landlord-owner";
    private const string AdminId = "admin-reviewer";
    private const string PublicBaseUrl = "https://demo.example.com/";
    private const string CheckoutFormActionUrl = "https://pay-sandbox.sepay.vn/v1/checkout/init";
    private const string CheckoutFormOrigin = "https://pay-sandbox.sepay.vn";

    private InMemorySqliteTestDatabase _db = null!;
    private IUserRepository _users = null!;
    private IRoomRepository _rooms = null!;
    private IPaymentOrderRepository _orders = null!;
    private IUnitOfWork _unitOfWork = null!;
    private FixedClock _clock = null!;
    private FakePaymentProvider _provider = null!;
    private CreatePaymentAttemptUseCase _createAttempt = null!;
    private CancelPaymentOrderUseCase _cancel = null!;
    private RenderPaymentCheckoutFormUseCase _renderCheckout = null!;

    [SetUp]
    public void SetUp()
    {
        _db = new InMemorySqliteTestDatabase();
        _users = new SqliteUserRepository(_db.DbContext);
        _rooms = new SqliteRoomRepository(_db.DbContext);
        _orders = new SqlitePaymentOrderRepository(_db.DbContext);
        _unitOfWork = new SqliteUnitOfWork(_db.DbContext);
        _clock = new FixedClock { UtcNow = FixedNow };
        _provider = new FakePaymentProvider();
        _createAttempt = new CreatePaymentAttemptUseCase(_users, _orders, _unitOfWork, _clock);
        _cancel = new CancelPaymentOrderUseCase(_users, _orders, _unitOfWork, _provider, _clock);
        _renderCheckout = new RenderPaymentCheckoutFormUseCase(_orders, _unitOfWork, _provider, _clock);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task ExecuteAsync_CreatedOrder_CreatesSecondAttemptWithFreshOneTimeLaunchAction()
    {
        var (_, order, firstRawToken) = await SeedCreatedOrderAsync();
        var orderId = order.Id;

        var result = await _createAttempt.ExecuteAsync(
            new CreatePaymentAttemptCommand(PayerId, orderId, "\"1\"", PublicBaseUrl));

        var checkoutAction = result.Data.CheckoutAction;
        Assert.That(checkoutAction, Is.Not.Null);
        var secondRawToken = ExtractLaunchToken(checkoutAction!.LaunchUrl);
        Assert.That(secondRawToken, Does.Match("^[A-Za-z0-9_-]{43}$"));
        Assert.That(secondRawToken, Is.Not.EqualTo(firstRawToken));

        var persisted = (await _orders.GetByIdAsync(orderId))!;
        var firstAttempt = persisted.Attempts.Single(a => a.AttemptNumber == 1);
        var secondAttempt = persisted.Attempts.Single(a => a.AttemptNumber == 2);
        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(2));
            Assert.That(result.Data.PaymentOrderId, Is.EqualTo(orderId));
            Assert.That(result.Data.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(result.Data.AttemptCount, Is.EqualTo(2));
            Assert.That(checkoutAction.LaunchType, Is.EqualTo("ServerLandingPage"));
            Assert.That(checkoutAction.LaunchUrl, Does.StartWith("https://demo.example.com/api/payments/checkout/"));
            Assert.That(checkoutAction.ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(5)));
            Assert.That(persisted.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(persisted.Version, Is.EqualTo(2));
            Assert.That(persisted.AttemptCount, Is.EqualTo(2));
            Assert.That(persisted.Attempts, Has.Count.EqualTo(2));
            Assert.That(firstAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(firstAttempt.LaunchTokenHash, Is.EqualTo(Sha256Hex(firstRawToken)));
            Assert.That(firstAttempt.ProviderOrderRef, Is.EqualTo($"RTR-{orderId[..12]}-A1"));
            Assert.That(firstAttempt.LaunchedAtUtc, Is.Null);
            Assert.That(secondAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(secondAttempt.ProviderOrderRef, Is.EqualTo($"RTR-{orderId[..12]}-A2"));
            Assert.That(secondAttempt.LaunchTokenHash, Is.EqualTo(Sha256Hex(secondRawToken)));
            Assert.That(secondAttempt.LaunchedAtUtc, Is.Null);
            Assert.That(secondAttempt.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(
                _db.ExecuteScalar<long>(
                    """
                    SELECT COUNT(1) FROM PaymentAttempts
                    WHERE Id = @raw OR PaymentOrderId = @raw OR ProviderOrderRef = @raw OR LaunchTokenHash = @raw;
                    """,
                    ("@raw", secondRawToken)),
                Is.Zero);
            Assert.That(_provider.BuildRequests, Is.Empty);
            Assert.That(_provider.LookupRequests, Is.Empty);
        });
    }

    [TestCase(null)]
    [TestCase("   ")]
    public async Task ExecuteAsync_MissingIfMatch_ThrowsIfMatchRequiredWithoutPersisting(string? ifMatch)
    {
        var (_, order, _) = await SeedCreatedOrderAsync();

        Assert.ThrowsAsync<IfMatchRequiredException>(async () =>
            await _createAttempt.ExecuteAsync(
                new CreatePaymentAttemptCommand(PayerId, order.Id, ifMatch, PublicBaseUrl)));

        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Created, version: 1, attemptCount: 1);
    }

    [TestCase("W/\"1\"")]
    [TestCase("abc")]
    [TestCase("\"0\"")]
    public async Task ExecuteAsync_WeakOrMalformedIfMatch_ThrowsEtagMismatch(string ifMatch)
    {
        var (_, order, _) = await SeedCreatedOrderAsync();

        Assert.ThrowsAsync<EtagMismatchException>(async () =>
            await _createAttempt.ExecuteAsync(
                new CreatePaymentAttemptCommand(PayerId, order.Id, ifMatch, PublicBaseUrl)));

        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Created, version: 1, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_StaleIfMatch_ThrowsEtagMismatch()
    {
        var (_, order, _) = await SeedCreatedOrderAsync();

        Assert.ThrowsAsync<EtagMismatchException>(async () =>
            await _createAttempt.ExecuteAsync(
                new CreatePaymentAttemptCommand(PayerId, order.Id, "\"2\"", PublicBaseUrl)));

        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Created, version: 1, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_OrderWithThreeAttempts_ThrowsAttemptLimitReachedAndDoesNotPersistFourth()
    {
        var (_, order, _) = await SeedCreatedOrderAsync();
        for (var index = 0; index < 2; index++)
        {
            order.CreateNextAttempt(
                Guid.NewGuid().ToString("N"),
                UniqueSha256Hex(),
                PaymentLaunchTokenService.ComputeLaunchTokenExpiry(FixedNow, order.ExpiresAtUtc),
                FixedNow);
        }

        await _orders.UpdateAsync(order);
        Assert.That(order.Version, Is.EqualTo(3));

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _createAttempt.ExecuteAsync(
                new CreatePaymentAttemptCommand(PayerId, order.Id, "\"3\"", PublicBaseUrl)));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentAttemptLimitReached));
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Pending, version: 3, attemptCount: 3);
    }

    [Test]
    public async Task ExecuteAsync_ExpiredOrder_ThrowsPaymentInvalidState()
    {
        var (_, order, _) = await SeedCreatedOrderAsync();
        _clock.UtcNow = FixedNow.AddMinutes(15);

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _createAttempt.ExecuteAsync(
                new CreatePaymentAttemptCommand(PayerId, order.Id, "\"1\"", PublicBaseUrl)));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Created, version: 1, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_CancelledOrder_ThrowsPaymentInvalidState()
    {
        var (_, order, _) = await SeedCreatedOrderAsync();
        order.Cancel(FixedNow.AddMinutes(1));
        await _orders.UpdateAsync(order);

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _createAttempt.ExecuteAsync(
                new CreatePaymentAttemptCommand(PayerId, order.Id, "\"2\"", PublicBaseUrl)));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Cancelled, version: 2, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_SucceededOrder_ThrowsPaymentInvalidState()
    {
        var (_, order, _) = await SeedCreatedOrderAsync();
        order.ApplyVerifiedSuccess(order.Attempts[0].Id, "TXN-1", null, FixedNow.AddMinutes(1));
        await _orders.UpdateAsync(order);

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _createAttempt.ExecuteAsync(
                new CreatePaymentAttemptCommand(PayerId, order.Id, "\"2\"", PublicBaseUrl)));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Succeeded, version: 2, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_NonOwner_ThrowsNotFound()
    {
        await SeedUserAsync(OtherPayerId, UserRole.Student);
        var (_, order, _) = await SeedCreatedOrderAsync();

        var exception = Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await _createAttempt.ExecuteAsync(
                new CreatePaymentAttemptCommand(OtherPayerId, order.Id, "\"1\"", PublicBaseUrl)));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.NotFound));
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Created, version: 1, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_LandlordOrLockedPayer_IsRejectedBeforeAttemptCreation()
    {
        var (_, order, _) = await SeedCreatedOrderAsync();
        const string lockedStudentId = "student-locked";
        await SeedUserAsync(lockedStudentId, UserRole.Student);
        var lockedStudent = (await _users.GetByIdAsync(lockedStudentId))!;
        lockedStudent.LockByAdmin(AdminId, "Fraud confirmed", FixedNow);
        await _users.UpdateAsync(lockedStudent);

        var landlordException = Assert.ThrowsAsync<PaymentNotAllowedException>(async () =>
            await _createAttempt.ExecuteAsync(
                new CreatePaymentAttemptCommand(LandlordId, order.Id, "\"1\"", PublicBaseUrl)));
        var lockedException = Assert.ThrowsAsync<AccountLockedException>(async () =>
            await _createAttempt.ExecuteAsync(
                new CreatePaymentAttemptCommand(lockedStudentId, order.Id, "\"1\"", PublicBaseUrl)));

        Assert.Multiple(() =>
        {
            Assert.That(landlordException!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentNotAllowed));
            Assert.That(lockedException!.IsLockedByAdmin, Is.True);
        });
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Created, version: 1, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_BlankCommandIds_ThrowsValidationFailed()
    {
        var (_, order, _) = await SeedCreatedOrderAsync();

        var blankPayer = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _createAttempt.ExecuteAsync(
                new CreatePaymentAttemptCommand("   ", order.Id, "\"1\"", PublicBaseUrl)));
        var blankOrder = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _createAttempt.ExecuteAsync(
                new CreatePaymentAttemptCommand(PayerId, "   ", "\"1\"", PublicBaseUrl)));

        Assert.Multiple(() =>
        {
            Assert.That(blankPayer!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(blankOrder!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        });
    }

    [Test]
    public async Task ExecuteAsync_ProviderNotCaptured_CancelsOrderAndExpiresOpenAttempts()
    {
        var order = await SeedOrderWithTwoAttemptsAsync();
        var refA1 = AttemptRef(order, 1);
        var refA2 = AttemptRef(order, 2);
        _provider.LookupOutcome = reference => reference.EndsWith("-A1", StringComparison.Ordinal)
            ? PaymentProviderLookupOutcome.Pending
            : PaymentProviderLookupOutcome.NotFoundAtProvider;

        var result = await _cancel.ExecuteAsync(
            new CancelPaymentOrderCommand(PayerId, order.Id, "\"2\""));

        var persisted = (await _orders.GetByIdAsync(order.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(3));
            Assert.That(result.Data.Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
            Assert.That(result.Data.CancelledAtUtc, Is.EqualTo(FixedNow));
            Assert.That(result.Data.CheckoutAction, Is.Null);
            Assert.That(persisted.Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
            Assert.That(persisted.Version, Is.EqualTo(3));
            Assert.That(persisted.CancelledAtUtc, Is.EqualTo(FixedNow));
            Assert.That(persisted.Attempts, Has.Count.EqualTo(2));
            Assert.That(persisted.Attempts.All(a => a.Status == PaymentAttemptStatus.Expired), Is.True);
            Assert.That(persisted.Attempts.All(a => a.CompletedAtUtc == FixedNow), Is.True);
            Assert.That(_provider.LookupRequests, Is.EqualTo(new[] { refA1, refA2 }));
        });
    }

    [Test]
    public async Task ExecuteAsync_SecondAttemptCaptured_ThrowsPaymentInvalidStateAndKeepsOrderActive()
    {
        var order = await SeedOrderWithTwoAttemptsAsync();
        var refA1 = AttemptRef(order, 1);
        var refA2 = AttemptRef(order, 2);
        _provider.LookupOutcome = reference => reference.EndsWith("-A2", StringComparison.Ordinal)
            ? PaymentProviderLookupOutcome.Captured
            : PaymentProviderLookupOutcome.Pending;

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _cancel.ExecuteAsync(new CancelPaymentOrderCommand(PayerId, order.Id, "\"2\"")));

        var persisted = (await _orders.GetByIdAsync(order.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
            Assert.That(persisted.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(persisted.Version, Is.EqualTo(2));
            Assert.That(persisted.CancelledAtUtc, Is.Null);
            Assert.That(persisted.Attempts.All(a => a.Status == PaymentAttemptStatus.Initiated), Is.True);
            Assert.That(_provider.LookupRequests, Is.EqualTo(new[] { refA1, refA2 }));
        });
    }

    [Test]
    public async Task ExecuteAsync_ProviderContradictory_ThrowsPaymentInvalidStateAndKeepsOrderActive()
    {
        var order = await SeedOrderWithTwoAttemptsAsync();
        _provider.LookupOutcome = _ => PaymentProviderLookupOutcome.Contradictory;

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _cancel.ExecuteAsync(new CancelPaymentOrderCommand(PayerId, order.Id, "\"2\"")));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Pending, version: 2, attemptCount: 2);
    }

    [Test]
    public async Task ExecuteAsync_ProviderUnavailable_PropagatesAndKeepsOrderActive()
    {
        var order = await SeedOrderWithTwoAttemptsAsync();
        _provider.LookupException = new PaymentProviderUnavailableException();

        Assert.ThrowsAsync<PaymentProviderUnavailableException>(async () =>
            await _cancel.ExecuteAsync(new CancelPaymentOrderCommand(PayerId, order.Id, "\"2\"")));

        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Pending, version: 2, attemptCount: 2);
        Assert.That(_provider.LookupRequests, Is.Not.Empty);
    }

    [TestCase(null)]
    [TestCase("   ")]
    public async Task ExecuteAsync_MissingIfMatch_ThrowsIfMatchRequiredWithoutProviderLookup(string? ifMatch)
    {
        var order = await SeedOrderWithTwoAttemptsAsync();

        Assert.ThrowsAsync<IfMatchRequiredException>(async () =>
            await _cancel.ExecuteAsync(new CancelPaymentOrderCommand(PayerId, order.Id, ifMatch)));

        Assert.That(_provider.LookupRequests, Is.Empty);
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Pending, version: 2, attemptCount: 2);
    }

    [TestCase("W/\"2\"")]
    [TestCase("abc")]
    [TestCase("\"0\"")]
    public async Task ExecuteAsync_WeakOrMalformedIfMatch_ThrowsEtagMismatchWithoutProviderLookup(string ifMatch)
    {
        var order = await SeedOrderWithTwoAttemptsAsync();

        Assert.ThrowsAsync<EtagMismatchException>(async () =>
            await _cancel.ExecuteAsync(new CancelPaymentOrderCommand(PayerId, order.Id, ifMatch)));

        Assert.That(_provider.LookupRequests, Is.Empty);
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Pending, version: 2, attemptCount: 2);
    }

    [Test]
    public async Task ExecuteAsync_StaleIfMatch_ThrowsEtagMismatchWithoutProviderLookup()
    {
        var order = await SeedOrderWithTwoAttemptsAsync();

        Assert.ThrowsAsync<EtagMismatchException>(async () =>
            await _cancel.ExecuteAsync(new CancelPaymentOrderCommand(PayerId, order.Id, "\"1\"")));

        Assert.That(_provider.LookupRequests, Is.Empty);
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Pending, version: 2, attemptCount: 2);
    }

    [Test]
    public async Task ExecuteAsync_NonOwner_ThrowsNotFoundWithoutProviderLookup()
    {
        await SeedUserAsync(OtherPayerId, UserRole.Student);
        var order = await SeedOrderWithTwoAttemptsAsync();

        var exception = Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await _cancel.ExecuteAsync(new CancelPaymentOrderCommand(OtherPayerId, order.Id, "\"2\"")));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.NotFound));
        Assert.That(_provider.LookupRequests, Is.Empty);
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Pending, version: 2, attemptCount: 2);
    }

    [Test]
    public async Task ExecuteAsync_TerminalOrder_ThrowsPaymentInvalidStateWithoutProviderLookup()
    {
        var (_, order, _) = await SeedCreatedOrderAsync();
        order.Cancel(FixedNow.AddMinutes(1));
        await _orders.UpdateAsync(order);

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _cancel.ExecuteAsync(new CancelPaymentOrderCommand(PayerId, order.Id, "\"2\"")));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
            Assert.That(_provider.LookupRequests, Is.Empty);
        });
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Cancelled, version: 2, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_CancelBlankCommandIds_ThrowsValidationFailed()
    {
        var order = await SeedOrderWithTwoAttemptsAsync();

        var blankPayer = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _cancel.ExecuteAsync(new CancelPaymentOrderCommand("   ", order.Id, "\"2\"")));
        var blankOrder = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _cancel.ExecuteAsync(new CancelPaymentOrderCommand(PayerId, "   ", "\"2\"")));

        Assert.Multiple(() =>
        {
            Assert.That(blankPayer!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(blankOrder!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(_provider.LookupRequests, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_ValidLaunchToken_FirstGetLaunchesAttemptAndAdvancesOrderToPending()
    {
        var (_, order, rawLaunchToken) = await SeedCreatedOrderAsync();
        var attemptRef = AttemptRef(order, 1);

        var result = await _renderCheckout.ExecuteAsync(
            new RenderPaymentCheckoutFormQuery(rawLaunchToken, PublicBaseUrl));

        var persisted = (await _orders.GetByIdAsync(order.Id))!;
        var attempt = persisted.Attempts[0];
        var build = _provider.BuildRequests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.Html, Does.StartWith("<!DOCTYPE html>"));
            Assert.That(result.Html, Does.Contain("method=\"post\""));
            Assert.That(result.Html, Does.Contain($"action=\"{CheckoutFormActionUrl}\""));
            Assert.That(result.Html, Does.Contain($"name=\"order_invoice_number\" value=\"{attemptRef}\""));
            Assert.That(result.Html, Does.Contain("name=\"note\" value=\"&lt;&amp;&quot;x\""));
            Assert.That(result.Html, Does.Contain("document.forms[0].submit();"));
            Assert.That(result.FormActionOrigin, Is.EqualTo(CheckoutFormOrigin));
            Assert.That(persisted.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(persisted.Version, Is.EqualTo(2));
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(attempt.LaunchedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(attempt.LaunchTokenHash, Is.EqualTo(Sha256Hex(rawLaunchToken)));
            Assert.That(attempt.LaunchTokenExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(5)));
            Assert.That(_provider.BuildRequests, Has.Count.EqualTo(1));
            Assert.That(build.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(build.AttemptNumber, Is.EqualTo(1));
            Assert.That(build.ProviderOrderRef, Is.EqualTo(attemptRef));
            Assert.That(build.AmountVnd, Is.EqualTo(500_000));
            Assert.That(build.Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(
                build.ReturnUrl,
                Is.EqualTo(new Uri($"https://demo.example.com/api/payments/return?orderId={order.Id}")));
        });
    }

    [Test]
    public async Task ExecuteAsync_SecondGetWithinTtl_RerendersWithoutBumpingVersion()
    {
        var (_, order, rawLaunchToken) = await SeedCreatedOrderAsync();
        var query = new RenderPaymentCheckoutFormQuery(rawLaunchToken, PublicBaseUrl);

        var first = await _renderCheckout.ExecuteAsync(query);
        _clock.UtcNow = FixedNow.AddMinutes(2);
        var second = await _renderCheckout.ExecuteAsync(query);

        var persisted = (await _orders.GetByIdAsync(order.Id))!;
        var attempt = persisted.Attempts[0];
        Assert.Multiple(() =>
        {
            Assert.That(second.Html, Is.EqualTo(first.Html));
            Assert.That(second.FormActionOrigin, Is.EqualTo(CheckoutFormOrigin));
            Assert.That(persisted.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(persisted.Version, Is.EqualTo(2));
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(attempt.LaunchedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(_provider.BuildRequests, Has.Count.EqualTo(2));
        });
    }

    [TestCase("short")]
    [TestCase("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [TestCase("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [TestCase("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa!")]
    [TestCase("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa+a")]
    public async Task ExecuteAsync_InvalidLaunchTokenFormat_ThrowsLaunchTokenInvalid(string launchToken)
    {
        var (_, order, _) = await SeedCreatedOrderAsync();

        var exception = Assert.ThrowsAsync<PaymentLaunchTokenInvalidException>(async () =>
            await _renderCheckout.ExecuteAsync(new RenderPaymentCheckoutFormQuery(launchToken, PublicBaseUrl)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentLaunchTokenInvalid));
            Assert.That(_provider.BuildRequests, Is.Empty);
        });
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Created, version: 1, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_UnknownValidFormatToken_ThrowsLaunchTokenInvalid()
    {
        var (_, order, _) = await SeedCreatedOrderAsync();
        var unknownToken = PaymentLaunchTokenService.GenerateRawToken();

        var exception = Assert.ThrowsAsync<PaymentLaunchTokenInvalidException>(async () =>
            await _renderCheckout.ExecuteAsync(new RenderPaymentCheckoutFormQuery(unknownToken, PublicBaseUrl)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentLaunchTokenInvalid));
            Assert.That(_provider.BuildRequests, Is.Empty);
        });
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Created, version: 1, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_ExpiredLaunchToken_ThrowsLaunchTokenInvalidWithoutMutation()
    {
        var (_, order, rawLaunchToken) = await SeedCreatedOrderAsync();
        _clock.UtcNow = FixedNow.AddMinutes(5).AddSeconds(1);

        var exception = Assert.ThrowsAsync<PaymentLaunchTokenInvalidException>(async () =>
            await _renderCheckout.ExecuteAsync(
                new RenderPaymentCheckoutFormQuery(rawLaunchToken, PublicBaseUrl)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentLaunchTokenInvalid));
            Assert.That(_provider.BuildRequests, Is.Empty);
        });
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Created, version: 1, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_ExpiredOrder_ThrowsLaunchTokenInvalidWithoutMutation()
    {
        var (_, order, rawLaunchToken) = await SeedCreatedOrderAsync(
            firstLaunchTokenExpiresAtUtc: FixedNow.AddMinutes(15));
        _clock.UtcNow = FixedNow.AddMinutes(15);

        var exception = Assert.ThrowsAsync<PaymentLaunchTokenInvalidException>(async () =>
            await _renderCheckout.ExecuteAsync(
                new RenderPaymentCheckoutFormQuery(rawLaunchToken, PublicBaseUrl)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentLaunchTokenInvalid));
            Assert.That(_provider.BuildRequests, Is.Empty);
        });
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Created, version: 1, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_TerminalOrder_ThrowsLaunchTokenInvalidWithoutMutation()
    {
        var (_, order, rawLaunchToken) = await SeedCreatedOrderAsync();
        order.Cancel(FixedNow.AddMinutes(1));
        await _orders.UpdateAsync(order);
        _clock.UtcNow = FixedNow.AddMinutes(2);

        var exception = Assert.ThrowsAsync<PaymentLaunchTokenInvalidException>(async () =>
            await _renderCheckout.ExecuteAsync(
                new RenderPaymentCheckoutFormQuery(rawLaunchToken, PublicBaseUrl)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentLaunchTokenInvalid));
            Assert.That(_provider.BuildRequests, Is.Empty);
        });
        await AssertOrderUnchangedAsync(order.Id, PaymentOrderStatus.Cancelled, version: 2, attemptCount: 1);
    }

    [Test]
    public async Task ExecuteAsync_AlreadyLaunchedAttemptAfterLauncherTtl_StaysLaunchedAndOrderStaysPending()
    {
        var (_, order, rawLaunchToken) = await SeedCreatedOrderAsync();
        var query = new RenderPaymentCheckoutFormQuery(rawLaunchToken, PublicBaseUrl);
        await _renderCheckout.ExecuteAsync(query);

        _clock.UtcNow = FixedNow.AddMinutes(6);
        var exception = Assert.ThrowsAsync<PaymentLaunchTokenInvalidException>(async () =>
            await _renderCheckout.ExecuteAsync(query));

        var persisted = (await _orders.GetByIdAsync(order.Id))!;
        var attempt = persisted.Attempts[0];
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentLaunchTokenInvalid));
            Assert.That(persisted.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(persisted.Version, Is.EqualTo(2));
            Assert.That(persisted.ExpiredAtUtc, Is.Null);
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Launched));
            Assert.That(attempt.LaunchedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(attempt.CompletedAtUtc, Is.Null);
            Assert.That(_provider.BuildRequests, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_ProviderUnavailableDuringFormBuild_PropagatesAndRollsBackLaunchState()
    {
        var (_, order, rawLaunchToken) = await SeedCreatedOrderAsync();
        _provider.BuildException = new PaymentProviderUnavailableException();

        var exception = Assert.ThrowsAsync<PaymentProviderUnavailableException>(async () =>
            await _renderCheckout.ExecuteAsync(
                new RenderPaymentCheckoutFormQuery(rawLaunchToken, PublicBaseUrl)));

        var persisted = (await _orders.GetByIdAsync(order.Id))!;
        var attempt = persisted.Attempts[0];
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentProviderUnavailable));
            Assert.That(persisted.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(persisted.Version, Is.EqualTo(1));
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(attempt.LaunchedAtUtc, Is.Null);
            Assert.That(_provider.BuildRequests, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_InvalidPublicBaseUrl_ThrowsValidationFailedAndRollsBackLaunchState()
    {
        var (_, order, rawLaunchToken) = await SeedCreatedOrderAsync();

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _renderCheckout.ExecuteAsync(
                new RenderPaymentCheckoutFormQuery(rawLaunchToken, "ftp://demo.example.com")));

        var persisted = (await _orders.GetByIdAsync(order.Id))!;
        var attempt = persisted.Attempts[0];
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(persisted.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(persisted.Version, Is.EqualTo(1));
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(attempt.LaunchedAtUtc, Is.Null);
            Assert.That(_provider.BuildRequests, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_BlankPublicBaseUrl_UsesDefaultBaseUrl()
    {
        var (_, order, rawLaunchToken) = await SeedCreatedOrderAsync();

        var result = await _renderCheckout.ExecuteAsync(
            new RenderPaymentCheckoutFormQuery(rawLaunchToken, "   "));

        var build = _provider.BuildRequests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(
                build.ReturnUrl,
                Is.EqualTo(new Uri($"http://localhost:5000/api/payments/return?orderId={order.Id}")));
            Assert.That(result.Html, Does.Contain($"action=\"{CheckoutFormActionUrl}\""));
        });
    }

    [Test]
    public async Task ExecuteAsync_NullQuery_ThrowsArgumentNullException()
    {
        Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await _renderCheckout.ExecuteAsync(null!));
    }

    private async Task<(Room Room, PaymentOrder Order, string RawLaunchToken)> SeedCreatedOrderAsync(
        string payerUserId = PayerId,
        long depositVnd = 500_000,
        DateTime? createdAtUtc = null,
        DateTime? firstLaunchTokenExpiresAtUtc = null)
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        if (!string.Equals(payerUserId, PayerId, StringComparison.Ordinal))
        {
            await SeedUserAsync(payerUserId, UserRole.Student);
        }

        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId, depositVnd);
        var created = createdAtUtc ?? FixedNow;
        var rawLaunchToken = PaymentLaunchTokenService.GenerateRawToken();
        var order = PaymentOrder.CreateRoomDeposit(
            id: Guid.NewGuid().ToString("N"),
            payerUserId: payerUserId,
            roomId: room.Id,
            amountVnd: depositVnd,
            provider: PaymentProvider.SepayGateway,
            idempotencyKey: "idem-key-1",
            requestFingerprint: PaymentLaunchTokenService.ComputeRequestFingerprint(
                PaymentPurposeType.RoomDeposit,
                room.Id),
            firstAttemptId: Guid.NewGuid().ToString("N"),
            launchTokenHash: Sha256Hex(rawLaunchToken),
            launchTokenExpiresAtUtc: firstLaunchTokenExpiresAtUtc ?? created.AddMinutes(5),
            utcNow: created);
        await _orders.AddAsync(order);
        return (room, order, rawLaunchToken);
    }

    private async Task<PaymentOrder> SeedOrderWithTwoAttemptsAsync()
    {
        var (_, order, _) = await SeedCreatedOrderAsync();
        order.CreateNextAttempt(
            Guid.NewGuid().ToString("N"),
            UniqueSha256Hex(),
            PaymentLaunchTokenService.ComputeLaunchTokenExpiry(FixedNow, order.ExpiresAtUtc),
            FixedNow);
        await _orders.UpdateAsync(order);
        return order;
    }

    private static string AttemptRef(PaymentOrder order, int attemptNumber) =>
        $"RTR-{order.Id[..12]}-A{attemptNumber}";

    private static string ExtractLaunchToken(string launchUrl) =>
        launchUrl[(launchUrl.LastIndexOf('/') + 1)..];

    private async Task AssertOrderUnchangedAsync(
        string orderId,
        PaymentOrderStatus status,
        int version,
        int attemptCount)
    {
        var persisted = (await _orders.GetByIdAsync(orderId))!;
        Assert.Multiple(() =>
        {
            Assert.That(persisted.Status, Is.EqualTo(status));
            Assert.That(persisted.Version, Is.EqualTo(version));
            Assert.That(persisted.AttemptCount, Is.EqualTo(attemptCount));
            Assert.That(persisted.Attempts, Has.Count.EqualTo(attemptCount));
        });
    }

    private async Task<User> SeedUserAsync(
        string id,
        UserRole role,
        bool isVerified = true,
        bool lockedByAdmin = false)
    {
        var isLandlord = role == UserRole.Landlord;
        var user = User.Reconstitute(
            id: id,
            email: $"{id}@ictu.edu.vn",
            fullName: $"Test {id}",
            passwordHash: "hash",
            role: role,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: isLandlord ? "0912345678" : null,
            studentCode: null,
            isVerified: role == UserRole.Student || isVerified,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: FixedNow,
            updatedAtUtc: FixedNow,
            selectedCampusId: User.DefaultSelectedCampusId,
            preferredLanguage: User.DefaultPreferredLanguage,
            version: 1,
            termsAcceptedAtUtc: FixedNow,
            termsVersion: User.CurrentTermsVersion,
            landlordVerificationStatus: isLandlord
                ? (isVerified ? LandlordVerificationStatus.Approved : LandlordVerificationStatus.Pending)
                : null,
            isLockedByAdmin: lockedByAdmin,
            adminLockReason: lockedByAdmin ? "Policy violation" : null,
            adminLockedAtUtc: lockedByAdmin ? FixedNow : null,
            emailVerifiedAtUtc: FixedNow);
        await _users.AddAsync(user);
        return user;
    }

    private async Task<Room> SeedRoomAsync(string landlordId, long depositVnd)
    {
        var room = Room.Create(
            landlordId: landlordId,
            title: "Phòng trọ gần ICTU",
            roomType: RoomType.BoardingRoom,
            monthlyRentVnd: 2_000_000,
            depositVnd: depositVnd,
            areaM2: 20,
            addressLine: "12 Z115",
            ward: "Quyết Thắng",
            district: "TP. Thái Nguyên",
            latitude: 21.5855,
            longitude: 105.8070,
            utcNow: FixedNow);
        await _rooms.AddAsync(room);
        return room;
    }

    private static string Sha256Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string UniqueSha256Hex() => Sha256Hex(Guid.NewGuid().ToString("N"));

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; }
    }

    private sealed class FakePaymentProvider : IPaymentProviderPort
    {
        public PaymentProvider Provider => PaymentProvider.SepayGateway;

        public List<string> LookupRequests { get; } = [];

        public List<PaymentCheckoutFormBuildRequest> BuildRequests { get; } = [];

        public Func<string, PaymentProviderLookupOutcome> LookupOutcome { get; set; } =
            _ => PaymentProviderLookupOutcome.Pending;

        public Exception? LookupException { get; set; }

        public Exception? BuildException { get; set; }

        public PaymentSignedCheckoutForm BuildSignedCheckoutForm(PaymentCheckoutFormBuildRequest request)
        {
            BuildRequests.Add(request);
            if (BuildException is not null)
            {
                throw BuildException;
            }

            return new PaymentSignedCheckoutForm(
                new Uri(CheckoutFormActionUrl),
                CheckoutFormOrigin,
                new Dictionary<string, string>
                {
                    { "order_invoice_number", request.ProviderOrderRef },
                    { "note", "<&\"x" }
                });
        }

        public PaymentWebhookAuthResult AuthenticateAndNormalizeWebhook(
            ReadOnlySpan<byte> rawBodyUtf8,
            string? secretKeyHeader) =>
            throw new NotSupportedException("Webhook authentication is not used by these tests.");

        public Task<PaymentProviderOrderLookupResult> LookupOrderAsync(
            string providerOrderRef,
            CancellationToken ct = default)
        {
            LookupRequests.Add(providerOrderRef);
            if (LookupException is not null)
            {
                return Task.FromException<PaymentProviderOrderLookupResult>(LookupException);
            }

            return Task.FromResult(new PaymentProviderOrderLookupResult(
                LookupOutcome(providerOrderRef),
                providerOrderRef,
                ProviderOrderStatus: "PENDING",
                ProviderTransactionStatus: null,
                ProviderInternalOrderId: null,
                ProviderTransactionRef: null,
                ReportedAmountRaw: null,
                ReportedCurrency: null,
                NormalizedFailureCode: null));
        }
    }
}
