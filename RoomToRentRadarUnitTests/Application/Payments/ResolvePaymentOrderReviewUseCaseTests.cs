using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Application.UseCases.Payments;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Datastore.Sqlite.Transactions;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Application.Payments;

/// <summary>
/// US15/T15.2 Admin review resolution (UC-57, BR-PAY-14) against real SQLite repositories and a
/// unit of work: ConfirmSucceeded eligibility and atomic success effects, ResolveOffline notes and
/// TransactionVoid handling, bilingual notifications, best-effort audit and post-commit pushes.
/// </summary>
[TestFixture]
public class ResolvePaymentOrderReviewUseCaseTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
    private const string AdminId = "admin-reviewer";
    private const string PayerId = "student-payer";
    private const string OtherPayerId = "student-other";
    private const string LandlordId = "landlord-owner";
    private const string RoomTitle = "Phòng trọ gần ICTU";
    private const long AmountVnd = 2_000_000;

    private InMemorySqliteTestDatabase _db = null!;
    private SqliteUserRepository _users = null!;
    private SqliteRoomRepository _rooms = null!;
    private SqlitePaymentOrderRepository _orders = null!;
    private SqlitePaymentWebhookEventRepository _webhooks = null!;
    private SqliteNotificationRepository _notifications = null!;
    private SqliteAuditLogRepository _auditLogs = null!;
    private SqliteUnitOfWork _unitOfWork = null!;
    private IDeviceRegistrationRepository _deviceRepo = null!;
    private RecordingPushNotificationPort _pushPort = null!;
    private FixedClock _clock = null!;
    private ResolvePaymentOrderReviewUseCase _useCase = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemorySqliteTestDatabase();
        _users = new SqliteUserRepository(_db.DbContext);
        _rooms = new SqliteRoomRepository(_db.DbContext);
        _orders = new SqlitePaymentOrderRepository(_db.DbContext);
        _webhooks = new SqlitePaymentWebhookEventRepository(_db.DbContext);
        _notifications = new SqliteNotificationRepository(_db.DbContext);
        _auditLogs = new SqliteAuditLogRepository(_db.DbContext);
        await SeedUserAsync(AdminId, UserRole.Admin);
        _unitOfWork = new SqliteUnitOfWork(_db.DbContext);
        _deviceRepo = Substitute.For<IDeviceRegistrationRepository>();
        _pushPort = new RecordingPushNotificationPort();
        _clock = new FixedClock { UtcNow = FixedNow };
        _deviceRepo.ListByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var userId = callInfo.Arg<string>();
                IReadOnlyList<DeviceRegistration> registrations =
                    [DeviceRegistration.Create(Guid.NewGuid(), userId, $"token-{userId}", DevicePlatform.Android, FixedNow)];
                return Task.FromResult(registrations);
            });

        _useCase = new ResolvePaymentOrderReviewUseCase(
            _orders,
            _webhooks,
            _rooms,
            _users,
            _notifications,
            _deviceRepo,
            _auditLogs,
            _pushPort,
            _unitOfWork,
            _clock);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task ExecuteAsync_ConfirmSucceeded_AppliesSuccessEffectNotificationsAuditAndPushes()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedReviewOrderAsync(PayerId, room.Id, PaymentReviewReasonCode.LatePayment);
        Assert.That(await _webhooks.TryAppendAsync(
            NewAcceptedEvent(order, order.Attempts[0].Id, "TX-123", FixedNow.AddSeconds(10))), Is.True);
        var orderVersionBefore = order.Version;
        var roomVersionBefore = room.Version;

        var result = await _useCase.ExecuteAsync(Command(
            order,
            PaymentReviewResolutionAction.ConfirmSucceeded,
            note: "  Verified with provider  "));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        var payerNotifications = (await _notifications.ListByUserIdAsync(PayerId, 1, 50)).Items;
        var landlordNotifications = (await _notifications.ListByUserIdAsync(LandlordId, 1, 50)).Items;
        var auditEntries = (await _auditLogs.QueryAsync(
            new AuditLogQueryRequest(Action: "PAYMENT_REVIEW_RESOLVED"))).Items;
        var payerMessages = PushMessagesFor(PayerId);
        var landlordMessages = PushMessagesFor(LandlordId);

        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(orderVersionBefore + 1));
            Assert.That(result.Version, Is.EqualTo(persistedOrder.Version));
            Assert.That(result.Data.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(result.Data.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(result.Data.SucceededAtUtc, Is.EqualTo(FixedNow));
            Assert.That(result.Data.ReviewedByUserId, Is.EqualTo(AdminId));
            Assert.That(result.Data.ReviewedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(result.Data.ReviewResolutionNote, Is.EqualTo("Verified with provider"));
            Assert.That(result.Data.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.LatePayment));
            Assert.That(result.Data.WebhookEvents, Has.Count.EqualTo(1));

            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore + 1));
            Assert.That(persistedOrder.SucceededAtUtc, Is.EqualTo(FixedNow));
            Assert.That(persistedOrder.ReviewedByUserId, Is.EqualTo(AdminId));
            Assert.That(persistedOrder.ReviewedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(persistedOrder.ReviewResolutionNote, Is.EqualTo("Verified with provider"));
            var persistedAttempt = persistedOrder.Attempts.Single();
            Assert.That(persistedAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(persistedAttempt.ProviderTransactionRef, Is.EqualTo("TX-123"));
            Assert.That(persistedAttempt.CompletedAtUtc, Is.EqualTo(FixedNow));

            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomVersionBefore + 1));
        });

        Assert.Multiple(() =>
        {
            Assert.That(payerNotifications, Has.Count.EqualTo(2));
            var payerSuccess = payerNotifications.Single(n => n.Type == NotificationType.DepositPaymentSucceeded);
            Assert.That(payerSuccess.UserId, Is.EqualTo(PayerId));
            Assert.That(payerSuccess.Title, Is.EqualTo("Thanh toán tiền cọc thành công"));
            Assert.That(
                payerSuccess.Body,
                Is.EqualTo("Tiền cọc 2.000.000 ₫ cho \"Phòng trọ gần ICTU\" đã được xác nhận và phòng đã được giữ cho bạn."));
            Assert.That(payerSuccess.TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(payerSuccess.TargetId, Is.EqualTo(order.Id));
            var payerResolved = payerNotifications.Single(n => n.Type == NotificationType.DepositReviewResolved);
            Assert.That(payerResolved.UserId, Is.EqualTo(PayerId));
            Assert.That(payerResolved.TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(payerResolved.TargetId, Is.EqualTo(order.Id));
            Assert.That(
                payerResolved.Body,
                Is.EqualTo($"Đơn thanh toán {order.Id} đã được xử lý: ConfirmSucceeded."));

            Assert.That(landlordNotifications, Has.Count.EqualTo(1));
            var landlordSuccess = landlordNotifications.Single();
            Assert.That(landlordSuccess.Type, Is.EqualTo(NotificationType.RoomDepositReceived));
            Assert.That(landlordSuccess.Title, Is.EqualTo("Room deposit received"));
            Assert.That(
                landlordSuccess.Body,
                Is.EqualTo("A student paid the 2,000,000 ₫ deposit for \"Phòng trọ gần ICTU\" and the room is now rented."));
            Assert.That(landlordSuccess.TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(landlordSuccess.TargetId, Is.EqualTo(order.Id));

            Assert.That(auditEntries, Has.Count.EqualTo(1));
            Assert.That(auditEntries[0].Action, Is.EqualTo("PAYMENT_REVIEW_RESOLVED"));
            Assert.That(auditEntries[0].EntityType, Is.EqualTo("PaymentOrder"));
            Assert.That(auditEntries[0].EntityId, Is.EqualTo(order.Id));
            Assert.That(auditEntries[0].UserId, Is.EqualTo(AdminId));
            Assert.That(auditEntries[0].DetailsJson, Does.Contain("ConfirmSucceeded"));
            Assert.That(auditEntries[0].DetailsJson, Does.Contain("LatePayment"));

            Assert.That(payerMessages.Select(m => m.Type), Does.Contain(NotificationType.DepositPaymentSucceeded));
            Assert.That(payerMessages.Select(m => m.Type), Does.Contain(NotificationType.DepositReviewResolved));
            Assert.That(landlordMessages.Select(m => m.Type), Does.Contain(NotificationType.RoomDepositReceived));
            Assert.That(
                payerMessages.All(m =>
                    m.TargetType == NotificationTargetType.PaymentOrder && m.TargetId == order.Id),
                Is.True);
            Assert.That(
                landlordMessages.All(m =>
                    m.TargetType == NotificationTargetType.PaymentOrder && m.TargetId == order.Id),
                Is.True);
        });
    }

    [Test]
    public async Task ExecuteAsync_ConfirmSucceeded_TransactionVoidReview_ThrowsPaymentInvalidState()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId, rented: true);
        var order = await SeedTransactionVoidReviewOrderAsync(PayerId, room.Id);
        var roomVersionBefore = room.Version;
        var orderVersionBefore = order.Version;

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _useCase.ExecuteAsync(Command(
                order,
                PaymentReviewResolutionAction.ConfirmSucceeded,
                note: "Try to confirm voided payment")));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.TransactionVoid));
            Assert.That(persistedOrder.SucceededAtUtc, Is.EqualTo(FixedNow.AddMinutes(1)));
            Assert.That(persistedOrder.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomVersionBefore));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(CountRows("AuditLogs"), Is.Zero);
        });
    }

    [Test]
    public async Task ExecuteAsync_ConfirmSucceeded_TransactionVoidReviewWhenRoomAvailableAgain_StillThrowsPaymentInvalidState()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId, rented: true);
        var order = await SeedTransactionVoidReviewOrderAsync(PayerId, room.Id);
        var reloadedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        reloadedRoom.MarkAvailable();
        await _rooms.UpdateAsync(reloadedRoom);
        var roomVersionBefore = reloadedRoom.Version;
        var orderVersionBefore = order.Version;

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _useCase.ExecuteAsync(Command(order, PaymentReviewResolutionAction.ConfirmSucceeded)));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomVersionBefore));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(CountRows("AuditLogs"), Is.Zero);
        });
    }

    [TestCase(PaymentReviewReasonCode.AmountMismatch)]
    [TestCase(PaymentReviewReasonCode.CurrencyMismatch)]
    public async Task ExecuteAsync_ConfirmSucceeded_AmountOrCurrencyMismatch_ThrowsPaymentInvalidState(
        PaymentReviewReasonCode reason)
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedReviewOrderAsync(PayerId, room.Id, reason);
        var orderVersionBefore = order.Version;
        var roomVersionBefore = room.Version;

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _useCase.ExecuteAsync(Command(order, PaymentReviewResolutionAction.ConfirmSucceeded)));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(reason));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomVersionBefore));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(CountRows("AuditLogs"), Is.Zero);
        });
    }

    [Test]
    public async Task ExecuteAsync_ConfirmSucceeded_RoomNotAvailable_ThrowsPaymentInvalidState()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId, rented: true);
        var order = await SeedReviewOrderAsync(PayerId, room.Id, PaymentReviewReasonCode.LatePayment);
        var orderVersionBefore = order.Version;
        var roomVersionBefore = room.Version;

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _useCase.ExecuteAsync(Command(order, PaymentReviewResolutionAction.ConfirmSucceeded)));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomVersionBefore));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(CountRows("AuditLogs"), Is.Zero);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ExecuteAsync_ConfirmSucceeded_CompetingActiveOrder_ThrowsPaymentInvalidState(bool pending)
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(OtherPayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedReviewOrderAsync(PayerId, room.Id, PaymentReviewReasonCode.LatePayment);
        var competingOrder = pending
            ? await SeedPendingOrderAsync(OtherPayerId, room.Id)
            : await SeedOrderAsync(OtherPayerId, room.Id);
        var orderVersionBefore = order.Version;
        var roomVersionBefore = room.Version;
        var competingVersionBefore = competingOrder.Version;

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _useCase.ExecuteAsync(Command(order, PaymentReviewResolutionAction.ConfirmSucceeded)));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        var persistedCompeting = (await _orders.GetByIdAsync(competingOrder.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomVersionBefore));
            Assert.That(
                persistedCompeting.Status,
                Is.EqualTo(pending ? PaymentOrderStatus.Pending : PaymentOrderStatus.Created));
            Assert.That(persistedCompeting.Version, Is.EqualTo(competingVersionBefore));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(CountRows("AuditLogs"), Is.Zero);
        });
    }

    [Test]
    public async Task ExecuteAsync_ConfirmSucceeded_OrderNotRequiresReview_ThrowsPaymentInvalidState()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedOrderAsync(PayerId, room.Id);
        var orderVersionBefore = order.Version;
        var roomVersionBefore = room.Version;

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _useCase.ExecuteAsync(Command(order, PaymentReviewResolutionAction.ConfirmSucceeded)));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomVersionBefore));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(CountRows("AuditLogs"), Is.Zero);
        });
    }

    [Test]
    public async Task ExecuteAsync_MissingIfMatch_ThrowsIfMatchRequired()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedReviewOrderAsync(PayerId, room.Id, PaymentReviewReasonCode.LatePayment);
        var command = new ResolvePaymentOrderReviewCommand(
            AdminId,
            order.Id,
            IfMatch: null,
            new ResolvePaymentReviewRequest(PaymentReviewResolutionAction.ConfirmSucceeded));

        Assert.ThrowsAsync<IfMatchRequiredException>(async () =>
            await _useCase.ExecuteAsync(command));
        Assert.That(CountRows("Notifications"), Is.Zero);
        Assert.That(CountRows("AuditLogs"), Is.Zero);
    }

    [TestCase("W/\"2\"")]
    [TestCase("not-a-version")]
    [TestCase("\"1\"")]
    public async Task ExecuteAsync_WeakMalformedOrStaleIfMatch_ThrowsEtagMismatch(string ifMatch)
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedReviewOrderAsync(PayerId, room.Id, PaymentReviewReasonCode.LatePayment);

        Assert.ThrowsAsync<EtagMismatchException>(async () =>
            await _useCase.ExecuteAsync(Command(
                order,
                PaymentReviewResolutionAction.ConfirmSucceeded,
                ifMatch: ifMatch)));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
        Assert.That(persistedOrder.Version, Is.EqualTo(order.Version));
        Assert.That(CountRows("Notifications"), Is.Zero);
        Assert.That(CountRows("AuditLogs"), Is.Zero);
    }

    [Test]
    public async Task ExecuteAsync_UnknownOrder_ThrowsEntityNotFound()
    {
        var command = new ResolvePaymentOrderReviewCommand(
            AdminId,
            Guid.NewGuid().ToString("N"),
            "\"2\"",
            new ResolvePaymentReviewRequest(PaymentReviewResolutionAction.ConfirmSucceeded));

        var exception = Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await _useCase.ExecuteAsync(command));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.NotFound));
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task ExecuteAsync_BlankAdminUserId_ThrowsValidationFailed(string adminUserId)
    {
        var command = new ResolvePaymentOrderReviewCommand(
            adminUserId,
            "order-id",
            "\"1\"",
            new ResolvePaymentReviewRequest(PaymentReviewResolutionAction.ConfirmSucceeded));

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(command));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task ExecuteAsync_BlankPaymentOrderId_ThrowsValidationFailed(string paymentOrderId)
    {
        var command = new ResolvePaymentOrderReviewCommand(
            AdminId,
            paymentOrderId,
            "\"1\"",
            new ResolvePaymentReviewRequest(PaymentReviewResolutionAction.ConfirmSucceeded));

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(command));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_UndefinedAction_ThrowsValidationFailed()
    {
        var command = new ResolvePaymentOrderReviewCommand(
            AdminId,
            "order-id",
            "\"1\"",
            new ResolvePaymentReviewRequest((PaymentReviewResolutionAction)999));

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(command));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_NullRequest_ThrowsValidationFailed()
    {
        var command = new ResolvePaymentOrderReviewCommand(
            AdminId,
            "order-id",
            "\"1\"",
            Request: null!);

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(command));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_ConfirmSucceeded_NoteTooLong_ThrowsValidationFailed()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedReviewOrderAsync(PayerId, room.Id, PaymentReviewReasonCode.LatePayment);
        var orderVersionBefore = order.Version;
        var roomVersionBefore = room.Version;

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(Command(
                order,
                PaymentReviewResolutionAction.ConfirmSucceeded,
                note: new string('n', 501))));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore));
            Assert.That(persistedOrder.ReviewResolutionNote, Is.Null);
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomVersionBefore));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(CountRows("AuditLogs"), Is.Zero);
        });
    }

    [TestCase(PaymentReviewReasonCode.AmountMismatch)]
    [TestCase(PaymentReviewReasonCode.LatePayment)]
    public async Task ExecuteAsync_ResolveOffline_ResolvesWithTrimmedNoteAuditAndPayerNotification(
        PaymentReviewReasonCode reason)
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedReviewOrderAsync(PayerId, room.Id, reason);
        var orderVersionBefore = order.Version;
        var roomVersionBefore = room.Version;

        var result = await _useCase.ExecuteAsync(Command(
            order,
            PaymentReviewResolutionAction.ResolveOffline,
            note: "  Manual refund completed  "));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        var payerNotifications = (await _notifications.ListByUserIdAsync(PayerId, 1, 50)).Items;
        var landlordNotifications = (await _notifications.ListByUserIdAsync(LandlordId, 1, 50)).Items;
        var auditEntries = (await _auditLogs.QueryAsync(
            new AuditLogQueryRequest(Action: "PAYMENT_REVIEW_RESOLVED"))).Items;
        var payerMessages = PushMessagesFor(PayerId);
        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(orderVersionBefore + 1));
            Assert.That(result.Data.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(result.Data.ReviewReasonCode, Is.EqualTo(reason));
            Assert.That(result.Data.ReviewedByUserId, Is.EqualTo(AdminId));
            Assert.That(result.Data.ReviewedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(result.Data.ReviewResolutionNote, Is.EqualTo("Manual refund completed"));
            Assert.That(result.Data.SucceededAtUtc, Is.Null);

            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore + 1));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(reason));
            Assert.That(persistedOrder.ReviewedByUserId, Is.EqualTo(AdminId));
            Assert.That(persistedOrder.ReviewedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(persistedOrder.ReviewResolutionNote, Is.EqualTo("Manual refund completed"));
            Assert.That(persistedOrder.SucceededAtUtc, Is.Null);
            var attempt = persistedOrder.Attempts.Single();
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(attempt.CompletedAtUtc, Is.Null);
            Assert.That(attempt.ProviderTransactionRef, Is.Null);

            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomVersionBefore));

            Assert.That(payerNotifications, Has.Count.EqualTo(1));
            Assert.That(landlordNotifications, Is.Empty);
            Assert.That(CountRows("Notifications"), Is.EqualTo(1));
            var notification = payerNotifications.Single();
            Assert.That(notification.Type, Is.EqualTo(NotificationType.DepositReviewResolved));
            Assert.That(notification.TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(notification.TargetId, Is.EqualTo(order.Id));
            Assert.That(notification.Title, Is.EqualTo("Đã xử lý xem xét thanh toán"));
            Assert.That(
                notification.Body,
                Is.EqualTo($"Đơn thanh toán {order.Id} đã được xử lý: ResolveOffline."));

            Assert.That(auditEntries, Has.Count.EqualTo(1));
            Assert.That(auditEntries[0].Action, Is.EqualTo("PAYMENT_REVIEW_RESOLVED"));
            Assert.That(auditEntries[0].EntityType, Is.EqualTo("PaymentOrder"));
            Assert.That(auditEntries[0].EntityId, Is.EqualTo(order.Id));
            Assert.That(auditEntries[0].DetailsJson, Does.Contain("ResolveOffline"));
            Assert.That(auditEntries[0].DetailsJson, Does.Contain(reason.ToString()));

            Assert.That(payerMessages, Has.Count.EqualTo(1));
            Assert.That(payerMessages[0].Type, Is.EqualTo(NotificationType.DepositReviewResolved));
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("abcd")]
    public async Task ExecuteAsync_ResolveOffline_InvalidNote_ThrowsValidationFailed(string? note)
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedReviewOrderAsync(PayerId, room.Id, PaymentReviewReasonCode.LatePayment);
        var orderVersionBefore = order.Version;
        var roomVersionBefore = room.Version;

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(Command(order, PaymentReviewResolutionAction.ResolveOffline, note: note)));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore));
            Assert.That(persistedOrder.ReviewedByUserId, Is.Null);
            Assert.That(persistedOrder.ReviewedAtUtc, Is.Null);
            Assert.That(persistedOrder.ReviewResolutionNote, Is.Null);
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomVersionBefore));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(CountRows("AuditLogs"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_ResolveOffline_NoteTooLong_ThrowsValidationFailed()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedReviewOrderAsync(PayerId, room.Id, PaymentReviewReasonCode.LatePayment);

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(Command(
                order,
                PaymentReviewResolutionAction.ResolveOffline,
                note: new string('n', 501))));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.Version, Is.EqualTo(order.Version));
            Assert.That(persistedOrder.ReviewResolutionNote, Is.Null);
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(CountRows("AuditLogs"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_ResolveOffline_OrderNotRequiresReview_ThrowsPaymentInvalidState()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedOrderAsync(PayerId, room.Id);
        var orderVersionBefore = order.Version;

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _useCase.ExecuteAsync(Command(
                order,
                PaymentReviewResolutionAction.ResolveOffline,
                note: "Manual refund completed")));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore));
            Assert.That(persistedOrder.ReviewedByUserId, Is.Null);
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(CountRows("AuditLogs"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_ResolveOffline_TransactionVoid_NotifiesPayerAndLandlordAndKeepsRoomRented()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "en");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "vi");
        var room = await SeedRoomAsync(LandlordId, rented: true);
        var order = await SeedTransactionVoidReviewOrderAsync(PayerId, room.Id);
        var orderVersionBefore = order.Version;
        var roomVersionBefore = room.Version;

        var result = await _useCase.ExecuteAsync(Command(
            order,
            PaymentReviewResolutionAction.ResolveOffline,
            note: "  Refunded in cash at office  "));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        var payerNotifications = (await _notifications.ListByUserIdAsync(PayerId, 1, 50)).Items;
        var landlordNotifications = (await _notifications.ListByUserIdAsync(LandlordId, 1, 50)).Items;
        var auditEntries = (await _auditLogs.QueryAsync(
            new AuditLogQueryRequest(Action: "PAYMENT_REVIEW_RESOLVED"))).Items;
        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(orderVersionBefore + 1));
            Assert.That(result.Data.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(result.Data.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.TransactionVoid));
            Assert.That(result.Data.SucceededAtUtc, Is.EqualTo(FixedNow.AddMinutes(1)));
            Assert.That(result.Data.ReviewedByUserId, Is.EqualTo(AdminId));
            Assert.That(result.Data.ReviewedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(result.Data.ReviewResolutionNote, Is.EqualTo("Refunded in cash at office"));

            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore + 1));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.TransactionVoid));
            Assert.That(persistedOrder.SucceededAtUtc, Is.EqualTo(FixedNow.AddMinutes(1)));
            var attempt = persistedOrder.Attempts.Single();
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(attempt.ProviderTransactionRef, Is.EqualTo("TX-ORIGINAL"));

            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomVersionBefore));

            Assert.That(CountRows("Notifications"), Is.EqualTo(2));
            Assert.That(payerNotifications, Has.Count.EqualTo(1));
            Assert.That(landlordNotifications, Has.Count.EqualTo(1));
            var payerNotification = payerNotifications.Single();
            Assert.That(payerNotification.UserId, Is.EqualTo(PayerId));
            Assert.That(payerNotification.Type, Is.EqualTo(NotificationType.DepositReviewResolved));
            Assert.That(payerNotification.TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(payerNotification.TargetId, Is.EqualTo(order.Id));
            Assert.That(
                payerNotification.Body,
                Is.EqualTo($"Payment order {order.Id} was resolved as ResolveOffline."));
            var landlordNotification = landlordNotifications.Single();
            Assert.That(landlordNotification.UserId, Is.EqualTo(LandlordId));
            Assert.That(landlordNotification.Type, Is.EqualTo(NotificationType.DepositReviewResolved));
            Assert.That(landlordNotification.TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(landlordNotification.TargetId, Is.EqualTo(order.Id));
            Assert.That(
                landlordNotification.Body,
                Is.EqualTo($"Đơn thanh toán {order.Id} đã được xử lý: ResolveOffline."));

            Assert.That(auditEntries, Has.Count.EqualTo(1));
            Assert.That(auditEntries[0].Action, Is.EqualTo("PAYMENT_REVIEW_RESOLVED"));
            Assert.That(auditEntries[0].EntityId, Is.EqualTo(order.Id));

            Assert.That(
                PushMessagesFor(PayerId).Select(m => m.Type),
                Is.EqualTo(new[] { NotificationType.DepositReviewResolved }));
            Assert.That(
                PushMessagesFor(LandlordId).Select(m => m.Type),
                Is.EqualTo(new[] { NotificationType.DepositReviewResolved }));
        });
    }

    [Test]
    public async Task ExecuteAsync_ConfirmSucceeded_LastAcceptedEvent_SelectsItsAttemptAndTransactionRef()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedTwoAttemptReviewOrderAsync(PayerId, room.Id, PaymentReviewReasonCode.LatePayment);
        Assert.That(await _webhooks.TryAppendAsync(
            NewAcceptedEvent(order, order.Attempts[0].Id, "TX-OLD", FixedNow.AddSeconds(10))), Is.True);
        Assert.That(await _webhooks.TryAppendAsync(
            NewAcceptedEvent(order, order.Attempts[1].Id, "TX-NEW", FixedNow.AddSeconds(20))), Is.True);

        var result = await _useCase.ExecuteAsync(Command(order, PaymentReviewResolutionAction.ConfirmSucceeded));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var firstAttempt = persistedOrder.Attempts.Single(a => a.AttemptNumber == 1);
        var secondAttempt = persistedOrder.Attempts.Single(a => a.AttemptNumber == 2);
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(order.Version + 1));
            Assert.That(result.Data.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(result.Data.WebhookEvents, Has.Count.EqualTo(2));
            Assert.That(firstAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(firstAttempt.ProviderTransactionRef, Is.Null);
            Assert.That(secondAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(secondAttempt.ProviderTransactionRef, Is.EqualTo("TX-NEW"));
            Assert.That(secondAttempt.CompletedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Rented));
        });
    }

    [TestCase("1", "VND")]
    [TestCase("not-a-number", "VND")]
    [TestCase("0", "VND")]
    [TestCase("2000000", "USD")]
    public async Task ExecuteAsync_ConfirmSucceeded_LatePaymentWithMismatchedAcceptedEventEvidence_ThrowsPaymentInvalidState(
        string reportedAmountRaw,
        string reportedCurrency)
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedReviewOrderAsync(PayerId, room.Id, PaymentReviewReasonCode.LatePayment);
        Assert.That(await _webhooks.TryAppendAsync(
            NewAcceptedEvent(
                order,
                order.Attempts[0].Id,
                "TX-123",
                FixedNow.AddSeconds(10),
                reportedAmountRaw: reportedAmountRaw,
                reportedCurrency: reportedCurrency)), Is.True);
        var orderVersionBefore = order.Version;
        var roomVersionBefore = room.Version;

        var exception = Assert.ThrowsAsync<PaymentConflictException>(async () =>
            await _useCase.ExecuteAsync(Command(
                order,
                PaymentReviewResolutionAction.ConfirmSucceeded,
                note: "Try to confirm mismatched evidence")));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(room.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.PaymentInvalidState));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderVersionBefore));
            Assert.That(persistedOrder.SucceededAtUtc, Is.Null);
            Assert.That(persistedOrder.ReviewedByUserId, Is.Null);
            Assert.That(persistedOrder.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomVersionBefore));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(CountRows("AuditLogs"), Is.Zero);
        });
    }

    [Test]
    public async Task ExecuteAsync_ConfirmSucceeded_NoAcceptedEvent_FallsBackToHighestAttempt()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedTwoAttemptReviewOrderAsync(PayerId, room.Id, PaymentReviewReasonCode.LatePayment);

        var result = await _useCase.ExecuteAsync(Command(
            order,
            PaymentReviewResolutionAction.ConfirmSucceeded,
            note: "Confirmed by admin"));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var firstAttempt = persistedOrder.Attempts.Single(a => a.AttemptNumber == 1);
        var secondAttempt = persistedOrder.Attempts.Single(a => a.AttemptNumber == 2);
        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(order.Version + 1));
            Assert.That(result.Data.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(firstAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(secondAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(secondAttempt.ProviderTransactionRef, Is.Null);
            Assert.That(secondAttempt.CompletedAtUtc, Is.EqualTo(FixedNow));
        });
    }

    private static ResolvePaymentOrderReviewCommand Command(
        PaymentOrder order,
        PaymentReviewResolutionAction action,
        string? note = null,
        string? ifMatch = null,
        string adminUserId = AdminId) =>
        new(
            adminUserId,
            order.Id,
            ifMatch ?? $"\"{order.Version}\"",
            new ResolvePaymentReviewRequest(action, note));

    private async Task<User> SeedUserAsync(
        string id,
        UserRole role,
        string preferredLanguage = "en")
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
            isVerified: true,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: FixedNow,
            updatedAtUtc: FixedNow,
            selectedCampusId: User.DefaultSelectedCampusId,
            preferredLanguage: preferredLanguage,
            version: 1,
            termsAcceptedAtUtc: FixedNow,
            termsVersion: User.CurrentTermsVersion,
            landlordVerificationStatus: isLandlord ? LandlordVerificationStatus.Approved : null,
            isLockedByAdmin: false,
            adminLockReason: null,
            adminLockedAtUtc: null,
            emailVerifiedAtUtc: FixedNow);
        await _users.AddAsync(user);
        return user;
    }

    private async Task<Room> SeedRoomAsync(string landlordId, bool rented = false)
    {
        var room = Room.Create(
            landlordId: landlordId,
            title: RoomTitle,
            roomType: RoomType.BoardingRoom,
            monthlyRentVnd: 2_000_000,
            depositVnd: AmountVnd,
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

    private static PaymentOrder NewOrder(string payerUserId, string roomId) =>
        PaymentOrder.CreateRoomDeposit(
            id: Guid.NewGuid().ToString("N"),
            payerUserId: payerUserId,
            roomId: roomId,
            amountVnd: AmountVnd,
            provider: PaymentProvider.SepayGateway,
            idempotencyKey: Guid.NewGuid().ToString("N"),
            requestFingerprint: PaymentLaunchTokenService.ComputeRequestFingerprint(
                PaymentPurposeType.RoomDeposit,
                roomId),
            firstAttemptId: Guid.NewGuid().ToString("N"),
            launchTokenHash: UniqueSha256Hex(),
            launchTokenExpiresAtUtc: FixedNow.AddMinutes(5),
            utcNow: FixedNow);

    private async Task<PaymentOrder> SeedOrderAsync(
        string payerUserId,
        string roomId,
        PaymentReviewReasonCode? reviewReason = null)
    {
        var order = NewOrder(payerUserId, roomId);
        if (reviewReason.HasValue)
        {
            order.FlagRequiresReview(reviewReason.Value, FixedNow.AddSeconds(1));
        }

        await _orders.AddAsync(order);
        return order;
    }

    private async Task<PaymentOrder> SeedPendingOrderAsync(string payerUserId, string roomId)
    {
        var order = NewOrder(payerUserId, roomId);
        order.MarkAttemptLaunched(order.Attempts[0].Id, FixedNow.AddSeconds(1));
        await _orders.AddAsync(order);
        return order;
    }

    private Task<PaymentOrder> SeedReviewOrderAsync(
        string payerUserId,
        string roomId,
        PaymentReviewReasonCode reason) =>
        SeedOrderAsync(payerUserId, roomId, reason);

    private async Task<PaymentOrder> SeedTransactionVoidReviewOrderAsync(string payerUserId, string roomId)
    {
        var order = NewOrder(payerUserId, roomId);
        order.ApplyVerifiedSuccess(
            order.Attempts[0].Id,
            "TX-ORIGINAL",
            providerInternalOrderId: null,
            FixedNow.AddMinutes(1));
        order.FlagRequiresReview(PaymentReviewReasonCode.TransactionVoid, FixedNow.AddMinutes(2));
        await _orders.AddAsync(order);
        return order;
    }

    private async Task<PaymentOrder> SeedTwoAttemptReviewOrderAsync(
        string payerUserId,
        string roomId,
        PaymentReviewReasonCode reason)
    {
        var order = NewOrder(payerUserId, roomId);
        order.CreateNextAttempt(
            Guid.NewGuid().ToString("N"),
            UniqueSha256Hex(),
            FixedNow.AddMinutes(5),
            FixedNow.AddSeconds(1));
        order.FlagRequiresReview(reason, FixedNow.AddSeconds(2));
        await _orders.AddAsync(order);
        return order;
    }

    private static PaymentWebhookEvent NewAcceptedEvent(
        PaymentOrder order,
        string attemptId,
        string? providerTransactionRef,
        DateTime receivedAtUtc,
        string? reportedAmountRaw = null,
        string? reportedCurrency = null)
    {
        var attempt = order.Attempts.Single(candidate => candidate.Id == attemptId);
        return PaymentWebhookEvent.CreateAccepted(
            id: Guid.NewGuid().ToString("N"),
            provider: PaymentProvider.SepayGateway,
            providerEventKey: $"evt-{Guid.NewGuid():N}",
            payloadSha256: UniqueSha256Hex(),
            paymentOrderId: order.Id,
            paymentAttemptId: attempt.Id,
            processingStatus: PaymentWebhookProcessingStatus.NeedsReview,
            providerNotificationType: "ORDER_PAID",
            providerOrderInvoiceNumber: attempt.ProviderOrderRef,
            providerTransactionRef: providerTransactionRef,
            providerOrderStatus: "CAPTURED",
            providerTransactionStatus: "APPROVED",
            reportedAmountRaw: reportedAmountRaw ?? order.AmountVnd.ToString(CultureInfo.InvariantCulture),
            reportedCurrency: reportedCurrency ?? "VND",
            noteCode: null,
            receivedAtUtc: receivedAtUtc,
            processedAtUtc: receivedAtUtc.AddSeconds(5));
    }

    private List<PushMessage> PushMessagesFor(string userId)
    {
        var token = $"token-{userId}";
        return _pushPort.Sent
            .Where(entry => entry.Tokens.Contains(token, StringComparer.Ordinal))
            .Select(entry => entry.Message)
            .ToList();
    }

    private long CountRows(string tableName) =>
        _db.ExecuteScalar<long>($"SELECT COUNT(1) FROM {tableName};");

    private static string UniqueSha256Hex() =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("N"))))
            .ToLowerInvariant();

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; }
    }

    private sealed class RecordingPushNotificationPort : IPushNotificationPort
    {
        public List<(IReadOnlyList<string> Tokens, PushMessage Message)> Sent { get; } = [];

        public Task<PushSendResult> SendAsync(
            IReadOnlyList<string> pushTokens,
            PushMessage message,
            CancellationToken ct = default)
        {
            Sent.Add((pushTokens.ToArray(), message));
            return Task.FromResult(new PushSendResult(
                SuccessCount: pushTokens.Count,
                InvalidTokens: Array.Empty<string>(),
                HasTransientFailure: false));
        }
    }
}
