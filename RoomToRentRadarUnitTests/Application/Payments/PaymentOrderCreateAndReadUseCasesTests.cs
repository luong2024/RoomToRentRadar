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
/// US15/T15.2 core payment use cases (UC-53/UC-54, BR-PAY-01..06/15) against real SQLite repositories and a
/// unit of work: order creation, idempotent replay, holds, payer eligibility, and owned read scoping.
/// </summary>
[TestFixture]
public class PaymentOrderCreateAndReadUseCasesTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
    private const string PayerId = "student-payer";
    private const string OtherPayerId = "student-other";
    private const string LandlordId = "landlord-owner";
    private const string AdminId = "admin-reviewer";
    private const string PublicBaseUrl = "https://demo.example.com/";

    private InMemorySqliteTestDatabase _db = null!;
    private IUserRepository _users = null!;
    private IRoomRepository _rooms = null!;
    private IPaymentOrderRepository _orders = null!;
    private IUnitOfWork _unitOfWork = null!;
    private FixedClock _clock = null!;
    private StubPaymentProvider _provider = null!;
    private CreatePaymentOrderUseCase _createUseCase = null!;
    private ListMyPaymentOrdersUseCase _listUseCase = null!;
    private GetMyPaymentOrderUseCase _getUseCase = null!;

    [SetUp]
    public void SetUp()
    {
        _db = new InMemorySqliteTestDatabase();
        _users = new SqliteUserRepository(_db.DbContext);
        _rooms = new SqliteRoomRepository(_db.DbContext);
        _orders = new SqlitePaymentOrderRepository(_db.DbContext);
        _unitOfWork = new SqliteUnitOfWork(_db.DbContext);
        _clock = new FixedClock { UtcNow = FixedNow };
        _provider = new StubPaymentProvider();
        _createUseCase = new CreatePaymentOrderUseCase(_users, _rooms, _orders, _unitOfWork, _provider, _clock);
        _listUseCase = new ListMyPaymentOrdersUseCase(_users, _orders, _clock);
        _getUseCase = new GetMyPaymentOrderUseCase(_users, _orders, _clock);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task ExecuteAsync_ValidRequest_CreatesOrderWithAttemptAndOneTimeLaunchAction()
    {
        var room = await SeedPayerAndDepositableRoomAsync(depositVnd: 500_000);
        var command = Command(PayerId, room.Id, idempotencyKey: "  idem-happy-1  ");

        var result = await _createUseCase.ExecuteAsync(command);

        var order = result.Order;
        var checkoutAction = order.CheckoutAction;
        Assert.That(result.IsIdempotentReplay, Is.False);
        Assert.That(result.Version, Is.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(order.PaymentOrderId, Does.Match("^[0-9a-f]{32}$"));
            Assert.That(order.RoomId, Is.EqualTo(room.Id));
            Assert.That(order.PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(order.AmountVnd, Is.EqualTo(500_000));
            Assert.That(order.Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(order.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(order.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(order.AttemptCount, Is.EqualTo(1));
            Assert.That(order.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(order.ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(15)));
            Assert.That(order.ReviewReasonCode, Is.Null);
            Assert.That(checkoutAction, Is.Not.Null);
            Assert.That(checkoutAction!.LaunchType, Is.EqualTo("ServerLandingPage"));
            Assert.That(checkoutAction.ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(5)));
            Assert.That(
                checkoutAction.LaunchUrl,
                Does.StartWith("https://demo.example.com/api/payments/checkout/"));
        });

        var rawLaunchToken = checkoutAction!.LaunchUrl[(checkoutAction.LaunchUrl.LastIndexOf('/') + 1)..];
        Assert.That(rawLaunchToken, Does.Match("^[A-Za-z0-9_-]{43}$"));

        var persisted = (await _orders.GetByIdAsync(order.PaymentOrderId))!;
        var storedHash = _db.ExecuteScalar<string>("SELECT LaunchTokenHash FROM PaymentAttempts;");
        var roomAfter = await _rooms.GetByIdAsync(room.Id);
        Assert.Multiple(() =>
        {
            Assert.That(CountRows("PaymentOrders"), Is.EqualTo(1));
            Assert.That(CountRows("PaymentAttempts"), Is.EqualTo(1));
            Assert.That(persisted.IdempotencyKey, Is.EqualTo("idem-happy-1"));
            Assert.That(persisted.Version, Is.EqualTo(1));
            Assert.That(persisted.Attempts, Has.Count.EqualTo(1));
            var attempt = persisted.Attempts[0];
            Assert.That(attempt.AttemptNumber, Is.EqualTo(1));
            Assert.That(attempt.ProviderOrderRef, Is.EqualTo($"RTR-{order.PaymentOrderId[..12]}-A1"));
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(attempt.LaunchTokenHash, Is.EqualTo(Sha256Hex(rawLaunchToken)));
            Assert.That(attempt.LaunchTokenHash, Is.Not.EqualTo(rawLaunchToken));
            Assert.That(storedHash, Is.EqualTo(Sha256Hex(rawLaunchToken)));
            Assert.That(storedHash, Is.Not.EqualTo(rawLaunchToken));
            Assert.That(
                _db.ExecuteScalar<long>(
                    """
                    SELECT COUNT(1) FROM PaymentAttempts
                    WHERE Id = @raw OR PaymentOrderId = @raw OR ProviderOrderRef = @raw OR LaunchTokenHash = @raw;
                    """,
                    ("@raw", rawLaunchToken)),
                Is.Zero);
            Assert.That(attempt.LaunchTokenExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(5)));
            Assert.That(attempt.LaunchedAtUtc, Is.Null);
            Assert.That(roomAfter!.Status, Is.EqualTo(ListingStatus.Available));
        });
    }

    [Test]
    public void CreatePaymentOrderRequest_ExposesOnlyPurposeTypeAndRoomId()
    {
        var propertyNames = typeof(CreatePaymentOrderRequest)
            .GetProperties()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.That(propertyNames, Is.EqualTo(new[] { "PurposeType", "RoomId" }));
    }

    [Test]
    public async Task ExecuteAsync_ValidRequest_SnapshotsServerDepositAndCommandPayer()
    {
        var room = await SeedPayerAndDepositableRoomAsync(depositVnd: 750_000);
        var command = Command(PayerId, room.Id, publicBaseUrl: "https://demo.example.com");

        var result = await _createUseCase.ExecuteAsync(command);
        var persisted = (await _orders.GetByIdAsync(result.Order.PaymentOrderId))!;

        Assert.Multiple(() =>
        {
            Assert.That(result.Order.AmountVnd, Is.EqualTo(room.DepositVnd));
            Assert.That(result.Order.AmountVnd, Is.EqualTo(750_000));
            Assert.That(result.Order.Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(persisted.PayerUserId, Is.EqualTo(command.PayerUserId));
            Assert.That(persisted.AmountVnd, Is.EqualTo(750_000));
            Assert.That(
                persisted.RequestFingerprint,
                Is.EqualTo(PaymentLaunchTokenService.ComputeRequestFingerprint(
                    PaymentPurposeType.RoomDeposit,
                    room.Id)));
            Assert.That(
                result.Order.CheckoutAction!.LaunchUrl,
                Does.StartWith("https://demo.example.com/api/payments/checkout/"));
        });
    }

    [TestCase("Deposit")]
    [TestCase("1")]
    [TestCase("")]
    [TestCase("roomdeposit")]
    [TestCase("2")]
    public async Task ExecuteAsync_InvalidPurposeType_ThrowsPaymentInvalidPurpose(string purposeType)
    {
        var room = await SeedPayerAndDepositableRoomAsync();

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _createUseCase.ExecuteAsync(Command(PayerId, room.Id, purposeType: purposeType)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidPurpose));
            Assert.That(CountRows("PaymentOrders"), Is.Zero);
        });
    }

    [TestCase(0)]
    [TestCase(65)]
    public async Task ExecuteAsync_InvalidIdempotencyKeyLength_ThrowsValidationFailed(int keyLength)
    {
        var room = await SeedPayerAndDepositableRoomAsync();
        var key = keyLength == 0 ? "   " : new string('k', keyLength);

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _createUseCase.ExecuteAsync(Command(PayerId, room.Id, idempotencyKey: key)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(CountRows("PaymentOrders"), Is.Zero);
        });
    }

    [Test]
    public async Task ExecuteAsync_MissingPayerRequestOrRoom_ThrowsValidationFailed()
    {
        var room = await SeedPayerAndDepositableRoomAsync();

        var missingPayer = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _createUseCase.ExecuteAsync(Command("   ", room.Id)));
        var missingRequest = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _createUseCase.ExecuteAsync(
                new CreatePaymentOrderCommand(PayerId, "idem-1", null!, PublicBaseUrl)));
        var missingRoom = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _createUseCase.ExecuteAsync(Command(PayerId, "   ")));

        Assert.Multiple(() =>
        {
            Assert.That(missingPayer!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(missingRequest!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(missingRoom!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(CountRows("PaymentOrders"), Is.Zero);
        });
    }

    [Test]
    public async Task ExecuteAsync_UnknownRoom_ThrowsRoomNotDepositable()
    {
        await SeedUserAsync(PayerId, UserRole.Student);

        await AssertRoomNotDepositableAsync("missing-room-1");
    }

    [Test]
    public async Task ExecuteAsync_RentedRoom_ThrowsRoomNotDepositable()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId, rented: true);

        await AssertRoomNotDepositableAsync(room.Id);
    }

    [Test]
    public async Task ExecuteAsync_ZeroDepositRoom_ThrowsRoomNotDepositable()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId, depositVnd: 0);

        await AssertRoomNotDepositableAsync(room.Id);
    }

    [Test]
    public async Task ExecuteAsync_UnverifiedLandlord_ThrowsRoomNotDepositable()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord, isVerified: false);
        var room = await SeedRoomAsync(LandlordId);

        await AssertRoomNotDepositableAsync(room.Id);
    }

    [Test]
    public async Task ExecuteAsync_LockedLandlord_ThrowsRoomNotDepositable()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord, lockedByAdmin: true);
        var room = await SeedRoomAsync(LandlordId);

        await AssertRoomNotDepositableAsync(room.Id);
    }

    [Test]
    public async Task ExecuteAsync_UnknownPayer_ThrowsInvalidTokenException()
    {
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);

        Assert.ThrowsAsync<InvalidTokenException>(async () =>
            await _createUseCase.ExecuteAsync(Command("missing-payer", room.Id)));
        Assert.That(CountRows("PaymentOrders"), Is.Zero);
    }

    [Test]
    public async Task ExecuteAsync_LandlordPayer_ThrowsPaymentNotAllowedException()
    {
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);

        var exception = Assert.ThrowsAsync<PaymentNotAllowedException>(async () =>
            await _createUseCase.ExecuteAsync(Command(LandlordId, room.Id)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentNotAllowed));
            Assert.That(CountRows("PaymentOrders"), Is.Zero);
        });
    }

    [Test]
    public async Task ExecuteAsync_AdminLockedStudent_ThrowsAccountLockedException()
    {
        var room = await SeedPayerAndDepositableRoomAsync();
        var student = (await _users.GetByIdAsync(PayerId))!;
        student.LockByAdmin(AdminId, "Fraud confirmed", FixedNow);
        await _users.UpdateAsync(student);

        var exception = Assert.ThrowsAsync<AccountLockedException>(async () =>
            await _createUseCase.ExecuteAsync(Command(PayerId, room.Id)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.IsLockedByAdmin, Is.True);
            Assert.That(exception.LockReason, Is.EqualTo("Fraud confirmed"));
            Assert.That(CountRows("PaymentOrders"), Is.Zero);
        });
    }

    [Test]
    public async Task ExecuteAsync_AdminPayer_IsAllowed()
    {
        await SeedUserAsync(AdminId, UserRole.Admin);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId, depositVnd: 600_000);

        var result = await _createUseCase.ExecuteAsync(Command(AdminId, room.Id));
        var persisted = (await _orders.GetByIdAsync(result.Order.PaymentOrderId))!;

        Assert.Multiple(() =>
        {
            Assert.That(result.IsIdempotentReplay, Is.False);
            Assert.That(result.Order.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(result.Order.AmountVnd, Is.EqualTo(600_000));
            Assert.That(persisted.PayerUserId, Is.EqualTo(AdminId));
        });
    }

    [Test]
    public async Task ExecuteAsync_SamePayerKeyAndRoom_ReplaysExistingOrderWithoutLaunchAction()
    {
        var room = await SeedPayerAndDepositableRoomAsync();
        var command = Command(PayerId, room.Id, idempotencyKey: "idem-replay-1");

        var first = await _createUseCase.ExecuteAsync(command);
        var replay = await _createUseCase.ExecuteAsync(command);

        Assert.Multiple(() =>
        {
            Assert.That(first.IsIdempotentReplay, Is.False);
            Assert.That(first.Order.CheckoutAction, Is.Not.Null);
            Assert.That(replay.IsIdempotentReplay, Is.True);
            Assert.That(replay.Order.PaymentOrderId, Is.EqualTo(first.Order.PaymentOrderId));
            Assert.That(replay.Order.CheckoutAction, Is.Null);
            Assert.That(replay.Order.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(replay.Version, Is.EqualTo(first.Version));
            Assert.That(replay.Version, Is.EqualTo(1));
            Assert.That(CountRows("PaymentOrders"), Is.EqualTo(1));
            Assert.That(CountRows("PaymentAttempts"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_SamePayerKeyDifferentRoom_ThrowsPaymentIdempotencyConflict()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var firstRoom = await SeedRoomAsync(LandlordId);
        var secondRoom = await SeedRoomAsync(LandlordId);
        await _createUseCase.ExecuteAsync(Command(PayerId, firstRoom.Id, idempotencyKey: "idem-conflict"));

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _createUseCase.ExecuteAsync(Command(PayerId, secondRoom.Id, idempotencyKey: "idem-conflict")));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentIdempotencyConflict));
            Assert.That(CountRows("PaymentOrders"), Is.EqualTo(1));
            Assert.That(CountRows("PaymentAttempts"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_DifferentPayerSameIdempotencyKey_CreatesSeparateOrders()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(OtherPayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var firstRoom = await SeedRoomAsync(LandlordId);
        var secondRoom = await SeedRoomAsync(LandlordId);

        var first = await _createUseCase.ExecuteAsync(
            Command(PayerId, firstRoom.Id, idempotencyKey: "shared-key"));
        var second = await _createUseCase.ExecuteAsync(
            Command(OtherPayerId, secondRoom.Id, idempotencyKey: "shared-key"));

        Assert.Multiple(() =>
        {
            Assert.That(second.IsIdempotentReplay, Is.False);
            Assert.That(second.Order.PaymentOrderId, Is.Not.EqualTo(first.Order.PaymentOrderId));
            Assert.That(second.Order.CheckoutAction, Is.Not.Null);
            Assert.That(CountRows("PaymentOrders"), Is.EqualTo(2));
            Assert.That(CountRows("PaymentAttempts"), Is.EqualTo(2));
        });
    }

    [Test]
    public async Task ExecuteAsync_SecondPayerSameRoom_ThrowsRoomDepositInProgress()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(OtherPayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        await _createUseCase.ExecuteAsync(Command(PayerId, room.Id, idempotencyKey: "idem-hold-1"));

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _createUseCase.ExecuteAsync(Command(OtherPayerId, room.Id, idempotencyKey: "idem-hold-2")));
        var roomAfter = await _rooms.GetByIdAsync(room.Id);

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.RoomDepositInProgress));
            Assert.That(CountRows("PaymentOrders"), Is.EqualTo(1));
            Assert.That(roomAfter!.Status, Is.EqualTo(ListingStatus.Available));
        });
    }

    [Test]
    public async Task ExecuteAsync_SamePayerSecondRoom_ThrowsActivePaymentOrderExists()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var firstRoom = await SeedRoomAsync(LandlordId);
        var secondRoom = await SeedRoomAsync(LandlordId);
        await _createUseCase.ExecuteAsync(Command(PayerId, firstRoom.Id, idempotencyKey: "idem-payer-1"));

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _createUseCase.ExecuteAsync(Command(PayerId, secondRoom.Id, idempotencyKey: "idem-payer-2")));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ActivePaymentOrderExists));
            Assert.That(CountRows("PaymentOrders"), Is.EqualTo(1));
            Assert.That(CountRows("PaymentAttempts"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_GetMy_Owner_ReturnsVersionedDetailWithoutCheckoutAction()
    {
        var room = await SeedPayerAndDepositableRoomAsync(depositVnd: 850_000);
        var created = await _createUseCase.ExecuteAsync(Command(PayerId, room.Id));

        var result = await _getUseCase.ExecuteAsync(
            new GetMyPaymentOrderQuery(PayerId, created.Order.PaymentOrderId));

        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(1));
            Assert.That(result.Data.PaymentOrderId, Is.EqualTo(created.Order.PaymentOrderId));
            Assert.That(result.Data.RoomId, Is.EqualTo(room.Id));
            Assert.That(result.Data.PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(result.Data.AmountVnd, Is.EqualTo(850_000));
            Assert.That(result.Data.Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(result.Data.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(result.Data.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(result.Data.AttemptCount, Is.EqualTo(1));
            Assert.That(result.Data.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(result.Data.ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(15)));
            Assert.That(result.Data.CheckoutAction, Is.Null);
        });
    }

    [Test]
    public async Task ExecuteAsync_GetMy_OtherPayerOrUnknownOrder_ThrowsGenericNotFound()
    {
        var room = await SeedPayerAndDepositableRoomAsync();
        await SeedUserAsync(OtherPayerId, UserRole.Student);
        var created = await _createUseCase.ExecuteAsync(Command(PayerId, room.Id));

        var otherPayerException = Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await _getUseCase.ExecuteAsync(
                new GetMyPaymentOrderQuery(OtherPayerId, created.Order.PaymentOrderId)));
        var unknownOrderException = Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await _getUseCase.ExecuteAsync(new GetMyPaymentOrderQuery(PayerId, "missing-order-id")));

        Assert.Multiple(() =>
        {
            Assert.That(otherPayerException!.ErrorCode, Is.EqualTo(ProblemCodes.NotFound));
            Assert.That(unknownOrderException!.ErrorCode, Is.EqualTo(ProblemCodes.NotFound));
            Assert.That(otherPayerException.Message, Is.EqualTo(unknownOrderException.Message));
        });
    }

    [Test]
    public async Task ExecuteAsync_GetMy_LandlordOrLockedStudent_IsRejectedByPayerEligibility()
    {
        await SeedPayerAndDepositableRoomAsync();
        const string lockedStudentId = "student-locked";
        await SeedUserAsync(lockedStudentId, UserRole.Student);
        var lockedStudent = (await _users.GetByIdAsync(lockedStudentId))!;
        lockedStudent.LockByAdmin(AdminId, "Fraud confirmed", FixedNow);
        await _users.UpdateAsync(lockedStudent);

        var landlordException = Assert.ThrowsAsync<PaymentNotAllowedException>(async () =>
            await _getUseCase.ExecuteAsync(new GetMyPaymentOrderQuery(LandlordId, "order-1")));
        var lockedException = Assert.ThrowsAsync<AccountLockedException>(async () =>
            await _getUseCase.ExecuteAsync(new GetMyPaymentOrderQuery(lockedStudentId, "order-1")));

        Assert.Multiple(() =>
        {
            Assert.That(landlordException!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentNotAllowed));
            Assert.That(lockedException!.IsLockedByAdmin, Is.True);
        });
    }

    [Test]
    public async Task ExecuteAsync_GetMy_BlankIds_ThrowsValidationFailed()
    {
        await SeedPayerAndDepositableRoomAsync();

        var blankPayer = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _getUseCase.ExecuteAsync(new GetMyPaymentOrderQuery("   ", "order-1")));
        var blankOrder = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _getUseCase.ExecuteAsync(new GetMyPaymentOrderQuery(PayerId, "   ")));

        Assert.Multiple(() =>
        {
            Assert.That(blankPayer!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(blankOrder!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        });
    }

    [Test]
    public async Task ExecuteAsync_ListMy_ReturnsOnlyCallersOrdersNewestFirst()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(OtherPayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var olderRoom = await SeedRoomAsync(LandlordId);
        var newerRoom = await SeedRoomAsync(LandlordId);
        var otherRoom = await SeedRoomAsync(LandlordId);

        var olderOrder = await SeedOrderAsync(
            PayerId, olderRoom.Id, "key-older", FixedNow.AddMinutes(-20), cancel: true);
        var newerOrder = await SeedOrderAsync(PayerId, newerRoom.Id, "key-newer", FixedNow.AddMinutes(-5));
        var otherPayerOrder = await SeedOrderAsync(OtherPayerId, otherRoom.Id, "key-other", FixedNow);

        var result = await _listUseCase.ExecuteAsync(new ListMyPaymentOrdersQuery(PayerId, 1, 10));

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalCount, Is.EqualTo(2));
            Assert.That(result.PageNumber, Is.EqualTo(1));
            Assert.That(result.PageSize, Is.EqualTo(10));
            Assert.That(result.Items, Has.Count.EqualTo(2));
            Assert.That(result.Items[0].PaymentOrderId, Is.EqualTo(newerOrder.Id));
            Assert.That(result.Items[0].RoomId, Is.EqualTo(newerRoom.Id));
            Assert.That(result.Items[0].Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(result.Items[0].PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(result.Items[0].AmountVnd, Is.EqualTo(2_000_000));
            Assert.That(result.Items[0].Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(result.Items[0].Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(result.Items[0].CreatedAtUtc, Is.EqualTo(FixedNow.AddMinutes(-5)));
            Assert.That(result.Items[0].ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(10)));
            Assert.That(result.Items[1].PaymentOrderId, Is.EqualTo(olderOrder.Id));
            Assert.That(result.Items[1].Status, Is.EqualTo(PaymentOrderStatus.Cancelled));
            Assert.That(
                result.Items.Select(item => item.PaymentOrderId),
                Does.Not.Contain(otherPayerOrder.Id));
        });
    }

    [Test]
    public async Task ExecuteAsync_ListMy_PaginatesItemsWithTotalCount()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var olderRoom = await SeedRoomAsync(LandlordId);
        var newerRoom = await SeedRoomAsync(LandlordId);
        var olderOrder = await SeedOrderAsync(
            PayerId, olderRoom.Id, "key-older", FixedNow.AddMinutes(-20), cancel: true);
        var newerOrder = await SeedOrderAsync(PayerId, newerRoom.Id, "key-newer", FixedNow.AddMinutes(-5));

        var firstPage = await _listUseCase.ExecuteAsync(new ListMyPaymentOrdersQuery(PayerId, 1, 1));
        var secondPage = await _listUseCase.ExecuteAsync(new ListMyPaymentOrdersQuery(PayerId, 2, 1));

        Assert.Multiple(() =>
        {
            Assert.That(firstPage.TotalCount, Is.EqualTo(2));
            Assert.That(firstPage.Items, Has.Count.EqualTo(1));
            Assert.That(firstPage.Items[0].PaymentOrderId, Is.EqualTo(newerOrder.Id));
            Assert.That(firstPage.PageNumber, Is.EqualTo(1));
            Assert.That(firstPage.PageSize, Is.EqualTo(1));
            Assert.That(secondPage.TotalCount, Is.EqualTo(2));
            Assert.That(secondPage.Items, Has.Count.EqualTo(1));
            Assert.That(secondPage.Items[0].PaymentOrderId, Is.EqualTo(olderOrder.Id));
            Assert.That(secondPage.PageNumber, Is.EqualTo(2));
            Assert.That(secondPage.PageSize, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_ListMy_LandlordOrLockedStudent_IsRejectedByPayerEligibility()
    {
        await SeedPayerAndDepositableRoomAsync();
        const string lockedStudentId = "student-locked";
        await SeedUserAsync(lockedStudentId, UserRole.Student);
        var locked = (await _users.GetByIdAsync(lockedStudentId))!;
        locked.LockByAdmin(AdminId, "Fraud confirmed", FixedNow);
        await _users.UpdateAsync(locked);

        var landlordException = Assert.ThrowsAsync<PaymentNotAllowedException>(async () =>
            await _listUseCase.ExecuteAsync(new ListMyPaymentOrdersQuery(LandlordId, 1, 20)));
        var lockedException = Assert.ThrowsAsync<AccountLockedException>(async () =>
            await _listUseCase.ExecuteAsync(new ListMyPaymentOrdersQuery(lockedStudentId, 1, 20)));

        Assert.Multiple(() =>
        {
            Assert.That(landlordException!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentNotAllowed));
            Assert.That(lockedException!.IsLockedByAdmin, Is.True);
        });
    }

    [TestCase(1, 51)]
    [TestCase(0, 20)]
    [TestCase(1, 0)]
    public async Task ExecuteAsync_ListMy_InvalidPaging_ThrowsValidationFailed(int pageNumber, int pageSize)
    {
        await SeedPayerAndDepositableRoomAsync();

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _listUseCase.ExecuteAsync(new ListMyPaymentOrdersQuery(PayerId, pageNumber, pageSize)));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_ListMy_BlankPayer_ThrowsValidationFailed()
    {
        await SeedUserAsync(PayerId, UserRole.Student);

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _listUseCase.ExecuteAsync(new ListMyPaymentOrdersQuery("   ", 1, 20)));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    private static CreatePaymentOrderCommand Command(
        string payerUserId,
        string roomId,
        string purposeType = "RoomDeposit",
        string idempotencyKey = "idem-key-1",
        string publicBaseUrl = PublicBaseUrl) =>
        new(
            payerUserId,
            idempotencyKey,
            new CreatePaymentOrderRequest(purposeType, roomId),
            publicBaseUrl);

    private async Task<Room> SeedPayerAndDepositableRoomAsync(long depositVnd = 2_000_000)
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        return await SeedRoomAsync(LandlordId, depositVnd);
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

    private async Task<Room> SeedRoomAsync(
        string landlordId,
        long depositVnd = 2_000_000,
        bool rented = false)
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
        if (rented)
        {
            room.MarkRented();
        }

        await _rooms.AddAsync(room);
        return room;
    }

    private async Task AssertRoomNotDepositableAsync(string roomId)
    {
        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _createUseCase.ExecuteAsync(Command(PayerId, roomId)));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotDepositable));
            Assert.That(CountRows("PaymentOrders"), Is.Zero);
            Assert.That(CountRows("PaymentAttempts"), Is.Zero);
        });
    }

    private async Task<PaymentOrder> SeedOrderAsync(
        string payerUserId,
        string roomId,
        string idempotencyKey,
        DateTime createdAtUtc,
        bool cancel = false)
    {
        var order = PaymentOrder.CreateRoomDeposit(
            id: Guid.NewGuid().ToString("N"),
            payerUserId: payerUserId,
            roomId: roomId,
            amountVnd: 2_000_000,
            provider: PaymentProvider.SepayGateway,
            idempotencyKey: idempotencyKey,
            requestFingerprint: PaymentLaunchTokenService.ComputeRequestFingerprint(
                PaymentPurposeType.RoomDeposit,
                roomId),
            firstAttemptId: Guid.NewGuid().ToString("N"),
            launchTokenHash: UniqueSha256Hex(),
            launchTokenExpiresAtUtc: createdAtUtc.AddMinutes(5),
            utcNow: createdAtUtc);
        if (cancel)
        {
            order.Cancel(createdAtUtc.AddMinutes(1));
        }

        await _orders.AddAsync(order);
        return order;
    }

    private long CountRows(string tableName) =>
        _db.ExecuteScalar<long>($"SELECT COUNT(1) FROM {tableName};");

    private static string Sha256Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string UniqueSha256Hex() => Sha256Hex(Guid.NewGuid().ToString("N"));

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; }
    }

    private sealed class StubPaymentProvider : IPaymentProviderPort
    {
        public PaymentProvider Provider => PaymentProvider.SepayGateway;

        public PaymentSignedCheckoutForm BuildSignedCheckoutForm(PaymentCheckoutFormBuildRequest request) =>
            throw new NotSupportedException("Checkout form building is not used by payment order create/read tests.");

        public PaymentWebhookAuthResult AuthenticateAndNormalizeWebhook(
            ReadOnlySpan<byte> rawBodyUtf8,
            string? secretKeyHeader) =>
            throw new NotSupportedException("Webhook authentication is not used by payment order create/read tests.");

        public Task<PaymentProviderOrderLookupResult> LookupOrderAsync(
            string providerOrderRef,
            CancellationToken ct = default) =>
            throw new NotSupportedException("Order lookup is not used by payment order create/read tests.");
    }
}
