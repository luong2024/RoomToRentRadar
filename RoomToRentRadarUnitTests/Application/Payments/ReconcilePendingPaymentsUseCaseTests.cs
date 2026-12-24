using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Application.UseCases.Payments;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Datastore.Sqlite.Transactions;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Application.Payments;

[TestFixture]
public class ReconcilePendingPaymentsUseCaseTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
    private const string PayerId = "student-payer";
    private const string LandlordId = "landlord-owner";
    private const string AdminEnId = "admin-en";
    private const string AdminViId = "admin-vi";
    private const string LockedAdminId = "admin-locked";
    private const string TempLockedAdminId = "admin-temp";
    private const string OtherStudentId = "student-other";
    private const string RoomTitle = "Phòng trọ gần ICTU";
    private const long AmountVnd = 2_000_000;
    private const string AmountRaw = "2000000";

    private InMemorySqliteTestDatabase _db = null!;
    private SqliteUserRepository _users = null!;
    private SqliteRoomRepository _rooms = null!;
    private SqlitePaymentOrderRepository _orders = null!;
    private SqlitePaymentWebhookEventRepository _webhooks = null!;
    private SqlitePaymentAdminRecipientRepository _adminRecipients = null!;
    private SqliteNotificationRepository _notifications = null!;
    private IDeviceRegistrationRepository _deviceRepo = null!;
    private RecordingPushNotificationPort _pushPort = null!;
    private FixedClock _clock = null!;
    private FakePaymentProvider _provider = null!;
    private StructuredRecordingLogger<ReconcilePendingPaymentsUseCase> _logger = null!;
    private ReconcilePendingPaymentsUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _db = new InMemorySqliteTestDatabase();
        _users = new SqliteUserRepository(_db.DbContext);
        _rooms = new SqliteRoomRepository(_db.DbContext);
        _orders = new SqlitePaymentOrderRepository(_db.DbContext);
        _webhooks = new SqlitePaymentWebhookEventRepository(_db.DbContext);
        _notifications = new SqliteNotificationRepository(_db.DbContext);
        _clock = new FixedClock { UtcNow = FixedNow };
        _adminRecipients = new SqlitePaymentAdminRecipientRepository(_db.DbContext, _clock);
        _deviceRepo = Substitute.For<IDeviceRegistrationRepository>();
        _pushPort = new RecordingPushNotificationPort();
        _deviceRepo.ListByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var userId = callInfo.Arg<string>();
                IReadOnlyList<DeviceRegistration> registrations =
                [
                    DeviceRegistration.Create(
                        Guid.NewGuid(),
                        userId,
                        $"token-{userId}",
                        DevicePlatform.Android,
                        FixedNow)
                ];
                return Task.FromResult(registrations);
            });
        _provider = new FakePaymentProvider();
        _logger = new StructuredRecordingLogger<ReconcilePendingPaymentsUseCase>();
        var unitOfWork = new SqliteUnitOfWork(_db.DbContext);
        var notifier = new PaymentEvidenceNotifier(
            _notifications,
            _users,
            _adminRecipients,
            _deviceRepo,
            _pushPort);
        _useCase = new ReconcilePendingPaymentsUseCase(
            _provider,
            _webhooks,
            _orders,
            _rooms,
            unitOfWork,
            _clock,
            notifier,
            _logger);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task ExecuteAsync_NullCommand_ThrowsArgumentNullException()
    {
        Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await _useCase.ExecuteAsync(null!));
    }

    [Test]
    public async Task ExecuteAsync_NoActiveOrders_ReturnsEmptyResultWithoutLookup()
    {
        var result = await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        Assert.Multiple(() =>
        {
            Assert.That(result.ProcessedCount, Is.Zero);
            Assert.That(result.HasMore, Is.False);
            Assert.That(result.LastProcessedCursor, Is.Null);
            Assert.That(_provider.LookupCalls, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_CapturedOnActiveOrder_AppliesSuccessAtomicallyWithNotificationsPushesAndEvent()
    {
        var order = await SeedActiveSetupAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-REC",
            internalOrderId: "SEPAY-ORDER-1"));

        var result = await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(order.RoomId))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var persistedAttempt = orderAfter.Attempts.Single();
        var payerNotification = (await _notifications.ListByUserIdAsync(PayerId, 1, 50)).Items.Single();
        var landlordNotification = (await _notifications.ListByUserIdAsync(LandlordId, 1, 50)).Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.ProcessedCount, Is.EqualTo(1));
            Assert.That(result.HasMore, Is.False);
            Assert.That(
                result.LastProcessedCursor,
                Is.EqualTo(new PaymentReconciliationCursor(orderAfter.ExpiresAtUtc, orderAfter.Id)));
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(orderAfter.SucceededAtUtc, Is.EqualTo(FixedNow));
            Assert.That(persistedAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(persistedAttempt.ProviderTransactionRef, Is.EqualTo("TX-REC"));
            Assert.That(persistedAttempt.ProviderInternalOrderId, Is.EqualTo("SEPAY-ORDER-1"));
            Assert.That(persistedAttempt.CompletedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version + 1));
            Assert.That(_provider.LookupCalls, Is.EqualTo(new[] { attempt.ProviderOrderRef }));

            Assert.That(payerNotification.Type, Is.EqualTo(NotificationType.DepositPaymentSucceeded));
            Assert.That(payerNotification.Title, Is.EqualTo("Thanh toán tiền cọc thành công"));
            Assert.That(payerNotification.Body, Is.EqualTo("Tiền cọc 2.000.000 ₫ cho \"Phòng trọ gần ICTU\" đã được xác nhận và phòng đã được giữ cho bạn."));
            Assert.That(payerNotification.TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(payerNotification.TargetId, Is.EqualTo(order.Id));
            Assert.That(landlordNotification.Type, Is.EqualTo(NotificationType.RoomDepositReceived));
            Assert.That(landlordNotification.Title, Is.EqualTo("Room deposit received"));
            Assert.That(landlordNotification.Body, Is.EqualTo("A student paid the 2,000,000 ₫ deposit for \"Phòng trọ gần ICTU\" and the room is now rented."));

            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(webhookEvent.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(webhookEvent.ProviderEventKey, Is.EqualTo($"reconcile:{order.Id}:{attempt.Id}:TX-REC"));
            Assert.That(webhookEvent.PayloadSha256, Has.Length.EqualTo(64));
            Assert.That(webhookEvent.PayloadSha256, Does.Match("^[0-9a-f]{64}$"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(attempt.Id));
            Assert.That(webhookEvent.ProviderNotificationType, Is.Null);
            Assert.That(webhookEvent.ProviderOrderInvoiceNumber, Is.EqualTo(attempt.ProviderOrderRef));
            Assert.That(webhookEvent.ProviderTransactionRef, Is.EqualTo("TX-REC"));
            Assert.That(webhookEvent.ProviderOrderStatus, Is.EqualTo("CAPTURED"));
            Assert.That(webhookEvent.ProviderTransactionStatus, Is.EqualTo("APPROVED"));
            Assert.That(webhookEvent.ReportedAmountRaw, Is.EqualTo(AmountRaw));
            Assert.That(webhookEvent.ReportedCurrency, Is.EqualTo("VND"));
            Assert.That(webhookEvent.NoteCode, Is.Null);
            Assert.That(webhookEvent.ReceivedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(webhookEvent.ProcessedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(CountRows("Notifications"), Is.EqualTo(2));
        });
        Assert.Multiple(() =>
        {
            Assert.That(PushMessagesFor(PayerId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId)[0].Type, Is.EqualTo(NotificationType.DepositPaymentSucceeded));
            Assert.That(PushMessagesFor(LandlordId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(LandlordId)[0].Type, Is.EqualTo(NotificationType.RoomDepositReceived));
        });
    }

    [Test]
    public async Task ExecuteAsync_ActiveOrderOfDifferentProvider_IsNotQueriedOrMutated()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var mockOrder = await SeedOrderAsync(PayerId, room.Id, provider: PaymentProvider.Mock);
        var mockOrderBefore = (await _orders.GetByIdAsync(mockOrder.Id))!;
        var attempt = mockOrderBefore.Attempts.Single();
        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-OTHER-PROVIDER"));

        var result = await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var mockOrderAfter = (await _orders.GetByIdAsync(mockOrder.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(result.ProcessedCount, Is.Zero);
            Assert.That(_provider.LookupCalls, Is.Empty);
            Assert.That(mockOrderAfter.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(mockOrderAfter.Version, Is.EqualTo(mockOrderBefore.Version));
            Assert.That(mockOrderAfter.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(CountRows("PaymentWebhookEvents"), Is.Zero);
        });
    }

    [Test]
    public async Task ExecuteAsync_CapturedOrder_EmitsStructuredOutcomeLogWithCorrelationAndProviderEventKey()
    {
        var order = await SeedActiveSetupAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-LOG",
            internalOrderId: "SEPAY-LOG-1"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand(CorrelationId: "corr-reconcile-1"));

        var entry = _logger.Entries.Single(item => Equals(item.Properties["PaymentOrderId"], order.Id));
        Assert.Multiple(() =>
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.Properties["CorrelationId"], Is.EqualTo("corr-reconcile-1"));
            Assert.That(entry.Properties["Outcome"], Is.EqualTo("Applied"));
            Assert.That(entry.Properties["ReviewReason"], Is.Null);
            Assert.That(
                entry.Properties["ProviderEventKey"],
                Is.EqualTo($"reconcile:{order.Id}:{attempt.Id}:TX-LOG"));
            Assert.That(entry.Message, Does.Not.Contain("RTR-"));
            Assert.That(entry.Message, Does.Not.Contain(AmountRaw));
        });
    }

    [Test]
    public async Task ExecuteAsync_CapturedMismatch_LogsNeedsReviewWithReasonAndNoSensitivePayload()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-LOG-MISMATCH",
            amountRaw: "1999999"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand(CorrelationId: "corr-reconcile-2"));

        var entry = _logger.Entries.Single(item => Equals(item.Properties["PaymentOrderId"], order.Id));
        Assert.Multiple(() =>
        {
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(entry.Properties["CorrelationId"], Is.EqualTo("corr-reconcile-2"));
            Assert.That(entry.Properties["Outcome"], Is.EqualTo("NeedsReview"));
            Assert.That(entry.Properties["ReviewReason"], Is.EqualTo("AmountMismatch"));
            Assert.That(
                entry.Properties["ProviderEventKey"],
                Is.EqualTo($"reconcile:{order.Id}:{attempt.Id}:TX-LOG-MISMATCH"));
            Assert.That(entry.Message, Does.Not.Contain("1999999"));
            Assert.That(entry.Message, Does.Not.Contain("RTR-"));
            Assert.That(entry.Message, Does.Not.Contain("card"));
        });
    }

    [Test]
    public async Task ExecuteAsync_CapturedOnEarlierAttemptOfMultiAttemptOrder_MarksMatchedAttemptAndExpiresOther()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedOrderAsync(PayerId, room.Id, attemptCount: 2);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var attempt1 = orderBefore.Attempts.Single(a => a.AttemptNumber == 1);
        var attempt2 = orderBefore.Attempts.Single(a => a.AttemptNumber == 2);
        _provider.SetLookup(attempt1.ProviderOrderRef, Lookup(
            attempt1.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-A1",
            internalOrderId: "SEPAY-A1"));
        _provider.SetLookup(attempt2.ProviderOrderRef, Lookup(
            attempt2.ProviderOrderRef,
            PaymentProviderLookupOutcome.Pending,
            orderStatus: "PENDING",
            transactionStatus: "PENDING"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(room.Id))!;
        var persistedAttempt1 = orderAfter.Attempts.Single(a => a.Id == attempt1.Id);
        var persistedAttempt2 = orderAfter.Attempts.Single(a => a.Id == attempt2.Id);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedAttempt1.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(persistedAttempt1.ProviderTransactionRef, Is.EqualTo("TX-A1"));
            Assert.That(persistedAttempt2.Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(persistedAttempt2.CompletedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(
                _provider.LookupCalls,
                Is.EqualTo(new[] { attempt1.ProviderOrderRef, attempt2.ProviderOrderRef }));
        });
    }

    [Test]
    public async Task ExecuteAsync_CapturedAmountMismatch_FlagsForReviewAndNotifiesOnlyActiveUnlockedAdmins()
    {
        var order = await SeedActiveSetupAsync();
        await SeedReviewAdminsAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-AMOUNT-MISMATCH",
            amountRaw: "1999999"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        await AssertFlaggedForReviewAsync(
            orderBefore, roomBefore, PaymentReviewReasonCode.AmountMismatch, expectedNotificationCount: 2);
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var adminEnNotification = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items.Single();
        var adminViNotification = (await _notifications.ListByUserIdAsync(AdminViId, 1, 50)).Items.Single();
        var lockedNotifications = (await _notifications.ListByUserIdAsync(LockedAdminId, 1, 50)).Items;
        var tempLockedNotifications = (await _notifications.ListByUserIdAsync(TempLockedAdminId, 1, 50)).Items;
        var otherStudentNotifications = (await _notifications.ListByUserIdAsync(OtherStudentId, 1, 50)).Items;
        Assert.Multiple(() =>
        {
            Assert.That(webhookEvent.ReportedAmountRaw, Is.EqualTo("1999999"));
            Assert.That(adminEnNotification.Type, Is.EqualTo(NotificationType.DepositPaymentRequiresReview));
            Assert.That(adminEnNotification.Title, Is.EqualTo("Payment requires review"));
            Assert.That(adminEnNotification.Body, Is.EqualTo($"Payment order {order.Id} was flagged for review (AmountMismatch)."));
            Assert.That(adminEnNotification.TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(adminEnNotification.TargetId, Is.EqualTo(order.Id));
            Assert.That(adminViNotification.Title, Is.EqualTo("Thanh toán cần được xem xét"));
            Assert.That(adminViNotification.Body, Is.EqualTo($"Đơn thanh toán {order.Id} đã được đánh dấu cần xem xét (AmountMismatch)."));
            Assert.That(lockedNotifications, Is.Empty);
            Assert.That(tempLockedNotifications, Is.Empty);
            Assert.That(otherStudentNotifications, Is.Empty);
            Assert.That(_pushPort.Sent, Has.Count.EqualTo(2));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(AdminViId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(LockedAdminId), Is.Empty);
            Assert.That(PushMessagesFor(TempLockedAdminId), Is.Empty);
            Assert.That(PushMessagesFor(OtherStudentId), Is.Empty);
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_CapturedCurrencyMismatch_FlagsForReviewAsCurrencyMismatch()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-CURRENCY-MISMATCH",
            currency: "USD"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        await AssertFlaggedForReviewAsync(orderBefore, roomBefore, PaymentReviewReasonCode.CurrencyMismatch);
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var adminBody = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items.Single().Body;
        Assert.Multiple(() =>
        {
            Assert.That(webhookEvent.ReportedCurrency, Is.EqualTo("USD"));
            Assert.That(adminBody, Is.EqualTo($"Payment order {order.Id} was flagged for review (CurrencyMismatch)."));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_CapturedMissingTransactionRef_FlagsForReviewAsContradictoryEvidence()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: null));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        await AssertFlaggedForReviewAsync(orderBefore, roomBefore, PaymentReviewReasonCode.ContradictoryEvidence);
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(webhookEvent.ProviderTransactionRef, Is.Null);
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_CapturedWhenRoomNoLongerAvailable_FlagsForReviewAsRoomUnavailable()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var rentedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        rentedRoom.MarkRented();
        await _rooms.UpdateAsync(rentedRoom);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-ROOM-UNAVAILABLE"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        await AssertFlaggedForReviewAsync(
            orderBefore, roomBefore, PaymentReviewReasonCode.RoomUnavailable, expectedNotificationCount: 1);
        var roomAfter = (await _rooms.GetByIdAsync(order.RoomId))!;
        Assert.Multiple(() =>
        {
            Assert.That(roomBefore.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_CapturedWithConflictingTransactionRef_FlagsKnownOrderAsUnmatchedReference()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(OtherStudentId, UserRole.Student, preferredLanguage: "en");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var roomA = await SeedRoomAsync(LandlordId);
        var roomB = await SeedRoomAsync(LandlordId, rented: true);
        var orderA = await SeedOrderAsync(PayerId, roomA.Id);
        var orderB = await SeedOrderAsync(OtherStudentId, roomB.Id, succeeded: true, txRef: "TX-DUP");
        var orderABefore = (await _orders.GetByIdAsync(orderA.Id))!;
        var roomABefore = (await _rooms.GetByIdAsync(roomA.Id))!;
        var orderBBefore = (await _orders.GetByIdAsync(orderB.Id))!;
        var attemptA = orderABefore.Attempts.Single();
        _provider.SetLookup(attemptA.ProviderOrderRef, Lookup(
            attemptA.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-DUP"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        await AssertFlaggedForReviewAsync(orderABefore, roomABefore, PaymentReviewReasonCode.UnmatchedReference);
        var orderBAfter = (await _orders.GetByIdAsync(orderB.Id))!;
        var adminBody = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items.Single().Body;
        Assert.Multiple(() =>
        {
            Assert.That(orderBAfter.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderBAfter.Version, Is.EqualTo(orderBBefore.Version));
            Assert.That(orderBAfter.Attempts.Single().ProviderTransactionRef, Is.EqualTo("TX-DUP"));
            Assert.That(adminBody, Is.EqualTo($"Payment order {orderA.Id} was flagged for review (UnmatchedReference)."));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_TerminalAttemptFailureOnNonFinalAttempt_MarksOnlyAttemptAndKeepsHold()
    {
        var order = await SeedActiveSetupAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.TerminalAttemptFailed,
            transactionRef: "TX-FAIL-1",
            orderStatus: "CANCELLED",
            transactionStatus: "FAILED",
            failureCode: "DECLINED"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var holdStillActive = await _orders.HasActiveOrderForRoomAsync(order.RoomId, null);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(orderAfter.FailedAtUtc, Is.Null);
            Assert.That(orderAfter.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(orderAfter.Attempts.Single().FailureCode, Is.EqualTo("DECLINED"));
            Assert.That(orderAfter.Attempts.Single().CompletedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(holdStillActive, Is.True);
            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(webhookEvent.NoteCode, Is.Null);
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(attempt.Id));
            Assert.That(webhookEvent.ProviderTransactionRef, Is.EqualTo("TX-FAIL-1"));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });

        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef, PaymentProviderLookupOutcome.Pending));
        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfterSecondSweep = (await _orders.GetByIdAsync(order.Id))!;
        var eventsAfterSecondSweep = await _webhooks.ListByOrderIdAsync(order.Id);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfterSecondSweep.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(orderAfterSecondSweep.Version, Is.EqualTo(orderAfter.Version));
            Assert.That(orderAfterSecondSweep.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(eventsAfterSecondSweep, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_FailedAttemptThenCapturedLaterAttempt_RecoversLaterCapture()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedOrderAsync(PayerId, room.Id, attemptCount: 2);
        var seededOrder = (await _orders.GetByIdAsync(order.Id))!;
        var seededAttempt1 = seededOrder.Attempts.Single(a => a.AttemptNumber == 1);
        seededOrder.RecordAttemptTerminalFailure(seededAttempt1.Id, "DECLINED", FixedNow);
        await _orders.UpdateAsync(seededOrder);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var failedAttempt1 = orderBefore.Attempts.Single(a => a.AttemptNumber == 1);
        var openAttempt2 = orderBefore.Attempts.Single(a => a.AttemptNumber == 2);
        _provider.SetLookup(failedAttempt1.ProviderOrderRef, Lookup(
            failedAttempt1.ProviderOrderRef,
            PaymentProviderLookupOutcome.TerminalAttemptFailed,
            transactionRef: "TX-FAIL-1",
            orderStatus: "CANCELLED",
            transactionStatus: "FAILED",
            failureCode: "DECLINED"));
        _provider.SetLookup(openAttempt2.ProviderOrderRef, Lookup(
            openAttempt2.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-A2",
            internalOrderId: "SEPAY-A2"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(room.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(orderBefore.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(failedAttempt1.Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(orderAfter.SucceededAtUtc, Is.EqualTo(FixedNow));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 1).Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 2).Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 2).ProviderTransactionRef, Is.EqualTo("TX-A2"));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(openAttempt2.Id));
            Assert.That(webhookEvent.ProviderTransactionRef, Is.EqualTo("TX-A2"));
            Assert.That(
                _provider.LookupCalls,
                Is.EqualTo(new[] { failedAttempt1.ProviderOrderRef, openAttempt2.ProviderOrderRef }));
        });
    }

    [Test]
    public async Task ExecuteAsync_RecordedAttemptFailureWithPendingLaterAttemptPastExpiry_ExpiresOrder()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedOrderAsync(PayerId, room.Id, attemptCount: 2);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var attempt1 = orderBefore.Attempts.Single(a => a.AttemptNumber == 1);
        var attempt2 = orderBefore.Attempts.Single(a => a.AttemptNumber == 2);
        _provider.SetLookup(attempt1.ProviderOrderRef, Lookup(
            attempt1.ProviderOrderRef,
            PaymentProviderLookupOutcome.TerminalAttemptFailed,
            transactionRef: "TX-FAIL-1",
            orderStatus: "CANCELLED",
            transactionStatus: "FAILED",
            failureCode: "DECLINED"));
        _provider.SetLookup(attempt2.ProviderOrderRef, Lookup(
            attempt2.ProviderOrderRef,
            PaymentProviderLookupOutcome.Pending,
            orderStatus: "PENDING",
            transactionStatus: "PENDING"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var afterFirstSweep = (await _orders.GetByIdAsync(order.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(afterFirstSweep.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(afterFirstSweep.Attempts.Single(a => a.AttemptNumber == 1).Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(afterFirstSweep.Attempts.Single(a => a.AttemptNumber == 2).Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
        });

        var expiryNow = FixedNow.AddMinutes(16);
        _clock.UtcNow = expiryNow;

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(room.Id))!;
        var eventsAfter = await _webhooks.ListByOrderIdAsync(order.Id);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Expired));
            Assert.That(orderAfter.ExpiredAtUtc, Is.EqualTo(expiryNow));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 1).Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 2).Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(eventsAfter, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_OpenAttemptTerminalFailureAndLaterCaptured_CapturedWins()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedOrderAsync(PayerId, room.Id, attemptCount: 2);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var attempt1 = orderBefore.Attempts.Single(a => a.AttemptNumber == 1);
        var attempt2 = orderBefore.Attempts.Single(a => a.AttemptNumber == 2);
        _provider.SetLookup(attempt1.ProviderOrderRef, Lookup(
            attempt1.ProviderOrderRef,
            PaymentProviderLookupOutcome.TerminalAttemptFailed,
            transactionRef: "TX-FAIL-1",
            orderStatus: "CANCELLED",
            transactionStatus: "FAILED",
            failureCode: "DECLINED"));
        _provider.SetLookup(attempt2.ProviderOrderRef, Lookup(
            attempt2.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-A2",
            internalOrderId: "SEPAY-A2"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(room.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 1).Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 2).Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 2).ProviderTransactionRef, Is.EqualTo("TX-A2"));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(attempt2.Id));
            Assert.That(webhookEvent.NoteCode, Is.Null);
        });
    }

    [Test]
    public async Task ExecuteAsync_MultipleCapturedAttempts_FlagsContradictoryEvidence()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedOrderAsync(PayerId, room.Id, attemptCount: 2);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(room.Id))!;
        var attempt1 = orderBefore.Attempts.Single(a => a.AttemptNumber == 1);
        var attempt2 = orderBefore.Attempts.Single(a => a.AttemptNumber == 2);
        _provider.SetLookup(attempt1.ProviderOrderRef, Lookup(
            attempt1.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-A1",
            internalOrderId: "SEPAY-A1"));
        _provider.SetLookup(attempt2.ProviderOrderRef, Lookup(
            attempt2.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-A2",
            internalOrderId: "SEPAY-A2"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(room.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(orderAfter.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.ContradictoryEvidence));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(orderAfter.SucceededAtUtc, Is.Null);
            Assert.That(orderAfter.Attempts.All(a => a.Status == PaymentAttemptStatus.Initiated), Is.True);
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("ContradictoryEvidence"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(CountRows("Notifications"), Is.EqualTo(1));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_TerminalAttemptFailureOnFinalAttempt_FailsOrderExpiresOtherAttemptsAndReleasesHold()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedOrderAsync(PayerId, room.Id, attemptCount: 3);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        foreach (var attempt in orderBefore.Attempts)
        {
            if (attempt.AttemptNumber == 3)
            {
                _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
                    attempt.ProviderOrderRef,
                    PaymentProviderLookupOutcome.TerminalAttemptFailed,
                    transactionRef: "TX-FAIL-3",
                    orderStatus: "CANCELLED",
                    transactionStatus: "FAILED",
                    failureCode: "DECLINED"));
            }
            else
            {
                _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
                    attempt.ProviderOrderRef,
                    PaymentProviderLookupOutcome.Pending,
                    orderStatus: "PENDING",
                    transactionStatus: "PENDING"));
            }
        }

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var holdStillActive = await _orders.HasActiveOrderForRoomAsync(room.Id, null);
        var payerHoldStillActive = await _orders.HasActiveOrderForPayerAsync(PayerId);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Failed));
            Assert.That(orderAfter.FailedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 3).Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 3).FailureCode, Is.EqualTo("DECLINED"));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 1).Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 2).Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(holdStillActive, Is.False);
            Assert.That(payerHoldStillActive, Is.False);
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(orderBefore.Attempts.Single(a => a.AttemptNumber == 3).Id));
            Assert.That(webhookEvent.ProviderTransactionRef, Is.EqualTo("TX-FAIL-3"));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });

        var newOrder = await SeedOrderAsync(PayerId, room.Id);
        Assert.That(newOrder.Status, Is.EqualTo(PaymentOrderStatus.Created));
    }

    [Test]
    public async Task ExecuteAsync_TerminalOrderFailureOnAttemptOne_FailsOrderExpiresOtherAttempts()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedOrderAsync(PayerId, room.Id, attemptCount: 2);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var attempt1 = orderBefore.Attempts.Single(a => a.AttemptNumber == 1);
        var attempt2 = orderBefore.Attempts.Single(a => a.AttemptNumber == 2);
        _provider.SetLookup(attempt1.ProviderOrderRef, Lookup(
            attempt1.ProviderOrderRef,
            PaymentProviderLookupOutcome.TerminalOrderFailed,
            transactionRef: "TX-ORDER-FAIL",
            orderStatus: "CANCELLED",
            transactionStatus: "FAILED",
            failureCode: "ORDER_CANCELLED"));
        _provider.SetLookup(attempt2.ProviderOrderRef, Lookup(
            attempt2.ProviderOrderRef,
            PaymentProviderLookupOutcome.Pending,
            orderStatus: "PENDING",
            transactionStatus: "PENDING"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Failed));
            Assert.That(orderAfter.FailedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 1).Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 1).FailureCode, Is.EqualTo("ORDER_CANCELLED"));
            Assert.That(orderAfter.Attempts.Single(a => a.AttemptNumber == 2).Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(
                _provider.LookupCalls,
                Is.EqualTo(new[] { attempt1.ProviderOrderRef, attempt2.ProviderOrderRef }));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(webhookEvent.NoteCode, Is.Null);
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(attempt1.Id));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });
    }

    [TestCase(PaymentProviderLookupOutcome.Voided, PaymentReviewReasonCode.TransactionVoid)]
    [TestCase(PaymentProviderLookupOutcome.Contradictory, PaymentReviewReasonCode.ContradictoryEvidence)]
    public async Task ExecuteAsync_VoidedOrContradictory_FlagsForReviewAndNotifiesAdmin(
        PaymentProviderLookupOutcome outcome,
        PaymentReviewReasonCode expectedReason)
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            outcome,
            transactionRef: "TX-REVIEW",
            orderStatus: "CANCELLED",
            transactionStatus: "VOIDED"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        await AssertFlaggedForReviewAsync(orderBefore, roomBefore, expectedReason);
        var adminNotification = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That(adminNotification.Type, Is.EqualTo(NotificationType.DepositPaymentRequiresReview));
            Assert.That(
                adminNotification.Body,
                Is.EqualTo($"Payment order {order.Id} was flagged for review ({expectedReason})."));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_PendingOrderPastExpiryWithHealthyProvider_ExpiresOrderWithoutWebhookEvent()
    {
        var order = await SeedActiveSetupAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.Pending,
            orderStatus: "PENDING",
            transactionStatus: "PENDING"));
        var expiryNow = FixedNow.AddMinutes(15);
        _clock.UtcNow = expiryNow;

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(order.RoomId))!;
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Expired));
            Assert.That(orderAfter.ExpiredAtUtc, Is.EqualTo(expiryNow));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(orderAfter.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(orderAfter.Attempts.Single().CompletedAtUtc, Is.EqualTo(expiryNow));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(CountRows("PaymentWebhookEvents"), Is.Zero);
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_PendingOrderBeforeExpiry_MakesNoWrites()
    {
        var order = await SeedActiveSetupAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.Pending,
            orderStatus: "PENDING",
            transactionStatus: "PENDING"));
        _clock.UtcNow = FixedNow.AddMinutes(14);

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(order.RoomId))!;
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(orderAfter.ExpiredAtUtc, Is.Null);
            Assert.That(orderAfter.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(CountRows("PaymentWebhookEvents"), Is.Zero);
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
            Assert.That(_provider.LookupCalls, Is.EqualTo(new[] { attempt.ProviderOrderRef }));
        });
    }

    [Test]
    public async Task ExecuteAsync_ProviderUnavailableWithinGracePastExpiry_LeavesOrderActiveWithoutWebhookEvent()
    {
        var order = await SeedActiveSetupAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookupUnavailable(attempt.ProviderOrderRef);
        _clock.UtcNow = orderBefore.ExpiresAtUtc.AddMinutes(5).AddSeconds(-1);

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(order.RoomId))!;
        var eventsAfter = await _webhooks.ListByOrderIdAsync(order.Id);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(orderAfter.ExpiredAtUtc, Is.Null);
            Assert.That(orderAfter.FailedAtUtc, Is.Null);
            Assert.That(orderAfter.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(orderAfter.Attempts.Single().CompletedAtUtc, Is.Null);
            Assert.That(eventsAfter, Is.Empty);
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(_provider.LookupCalls, Is.EqualTo(new[] { attempt.ProviderOrderRef }));
        });
    }

    [TestCase(0)]
    [TestCase(1)]
    public async Task ExecuteAsync_ProviderUnavailableAtOrPastGraceEnd_ExpiresOrderWithoutWebhookEvent(
        int secondsPastGraceEnd)
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedOrderAsync(PayerId, room.Id, attemptCount: 2);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(room.Id))!;
        var attempt1 = orderBefore.Attempts.Single(a => a.AttemptNumber == 1);
        var attempt2 = orderBefore.Attempts.Single(a => a.AttemptNumber == 2);
        _provider.SetLookupUnavailable(attempt1.ProviderOrderRef);
        _provider.SetLookupUnavailable(attempt2.ProviderOrderRef);
        var sweepNow = orderBefore.ExpiresAtUtc.AddMinutes(5).AddSeconds(secondsPastGraceEnd);
        _clock.UtcNow = sweepNow;

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(room.Id))!;
        var eventsAfter = await _webhooks.ListByOrderIdAsync(order.Id);
        var persistedAttempt1 = orderAfter.Attempts.Single(a => a.AttemptNumber == 1);
        var persistedAttempt2 = orderAfter.Attempts.Single(a => a.AttemptNumber == 2);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Expired));
            Assert.That(orderAfter.ExpiredAtUtc, Is.EqualTo(sweepNow));
            Assert.That(orderAfter.FailedAtUtc, Is.Null);
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedAttempt1.Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(persistedAttempt1.CompletedAtUtc, Is.EqualTo(sweepNow));
            Assert.That(persistedAttempt2.Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(persistedAttempt2.CompletedAtUtc, Is.EqualTo(sweepNow));
            Assert.That(eventsAfter, Is.Empty);
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(
                _provider.LookupCalls,
                Is.EqualTo(new[] { attempt1.ProviderOrderRef, attempt2.ProviderOrderRef }));
        });
    }

    [Test]
    public async Task ExecuteAsync_ProviderUnavailableThenHealthyPendingPastGrace_ExpiresOrder()
    {
        var order = await SeedActiveSetupAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookupUnavailable(attempt.ProviderOrderRef);
        _clock.UtcNow = orderBefore.ExpiresAtUtc.AddMinutes(1);

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var afterOutageSweep = (await _orders.GetByIdAsync(order.Id))!;
        var eventsAfterOutageSweep = await _webhooks.ListByOrderIdAsync(order.Id);
        Assert.Multiple(() =>
        {
            Assert.That(afterOutageSweep.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(afterOutageSweep.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(afterOutageSweep.ExpiredAtUtc, Is.Null);
            Assert.That(afterOutageSweep.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(eventsAfterOutageSweep, Is.Empty);
        });

        _provider.SetLookup(attempt.ProviderOrderRef, Lookup(
            attempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.Pending,
            orderStatus: "PENDING",
            transactionStatus: "PENDING"));
        var recoveryNow = orderBefore.ExpiresAtUtc.AddMinutes(5);
        _clock.UtcNow = recoveryNow;

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(order.RoomId))!;
        var eventsAfterRecovery = await _webhooks.ListByOrderIdAsync(order.Id);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Expired));
            Assert.That(orderAfter.ExpiredAtUtc, Is.EqualTo(recoveryNow));
            Assert.That(orderAfter.FailedAtUtc, Is.Null);
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(orderAfter.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(orderAfter.Attempts.Single().CompletedAtUtc, Is.EqualTo(recoveryNow));
            Assert.That(eventsAfterRecovery, Is.Empty);
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
        });
    }

    [Test]
    public async Task ExecuteAsync_ProviderUnavailableOnOneAttemptAndCapturedOnAnother_StillAppliesCapture()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedOrderAsync(PayerId, room.Id, attemptCount: 2);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var attempt1 = orderBefore.Attempts.Single(a => a.AttemptNumber == 1);
        var attempt2 = orderBefore.Attempts.Single(a => a.AttemptNumber == 2);
        _provider.SetLookupUnavailable(attempt1.ProviderOrderRef);
        _provider.SetLookup(attempt2.ProviderOrderRef, Lookup(
            attempt2.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-A2",
            internalOrderId: "SEPAY-A2"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(room.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var persistedAttempt1 = orderAfter.Attempts.Single(a => a.AttemptNumber == 1);
        var persistedAttempt2 = orderAfter.Attempts.Single(a => a.AttemptNumber == 2);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedAttempt1.Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(persistedAttempt2.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(persistedAttempt2.ProviderTransactionRef, Is.EqualTo("TX-A2"));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(attempt2.Id));
            Assert.That(webhookEvent.ProviderTransactionRef, Is.EqualTo("TX-A2"));
            Assert.That(
                _provider.LookupCalls,
                Is.EqualTo(new[] { attempt1.ProviderOrderRef, attempt2.ProviderOrderRef }));
        });
    }

    [Test]
    public async Task ExecuteAsync_ProviderLookupTimeoutWithinGracePastExpiry_LeavesOrderActiveWithoutWebhookEvent()
    {
        var order = await SeedActiveSetupAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookupTimeout(attempt.ProviderOrderRef);
        _clock.UtcNow = orderBefore.ExpiresAtUtc.AddMinutes(5).AddSeconds(-1);

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(order.RoomId))!;
        var eventsAfter = await _webhooks.ListByOrderIdAsync(order.Id);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(orderAfter.ExpiredAtUtc, Is.Null);
            Assert.That(orderAfter.FailedAtUtc, Is.Null);
            Assert.That(orderAfter.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(eventsAfter, Is.Empty);
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(_provider.LookupCalls, Is.EqualTo(new[] { attempt.ProviderOrderRef }));
        });
    }

    [Test]
    public async Task ExecuteAsync_ProviderLookupTimeoutAtGraceEnd_ExpiresOrderWithoutWebhookEvent()
    {
        var order = await SeedActiveSetupAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var attempt = orderBefore.Attempts.Single();
        _provider.SetLookupTimeout(attempt.ProviderOrderRef);
        var sweepNow = orderBefore.ExpiresAtUtc.AddMinutes(5);
        _clock.UtcNow = sweepNow;

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var eventsAfter = await _webhooks.ListByOrderIdAsync(order.Id);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Expired));
            Assert.That(orderAfter.ExpiredAtUtc, Is.EqualTo(sweepNow));
            Assert.That(orderAfter.FailedAtUtc, Is.Null);
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(orderAfter.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(orderAfter.Attempts.Single().CompletedAtUtc, Is.EqualTo(sweepNow));
            Assert.That(eventsAfter, Is.Empty);
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
            Assert.That(_provider.LookupCalls, Is.EqualTo(new[] { attempt.ProviderOrderRef }));
        });
    }

    [Test]
    public async Task ExecuteAsync_ProviderLookupTimeoutOnOneAttemptAndCapturedOnAnother_StillAppliesCapture()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        var order = await SeedOrderAsync(PayerId, room.Id, attemptCount: 2);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var attempt1 = orderBefore.Attempts.Single(a => a.AttemptNumber == 1);
        var attempt2 = orderBefore.Attempts.Single(a => a.AttemptNumber == 2);
        _provider.SetLookupTimeout(attempt1.ProviderOrderRef);
        _provider.SetLookup(attempt2.ProviderOrderRef, Lookup(
            attempt2.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-TIMEOUT-MIX",
            internalOrderId: "SEPAY-TIMEOUT-MIX"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(room.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var persistedAttempt1 = orderAfter.Attempts.Single(a => a.AttemptNumber == 1);
        var persistedAttempt2 = orderAfter.Attempts.Single(a => a.AttemptNumber == 2);
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedAttempt1.Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(persistedAttempt2.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(persistedAttempt2.ProviderTransactionRef, Is.EqualTo("TX-TIMEOUT-MIX"));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(attempt2.Id));
            Assert.That(
                _provider.LookupCalls,
                Is.EqualTo(new[] { attempt1.ProviderOrderRef, attempt2.ProviderOrderRef }));
        });
    }

    [Test]
    public async Task ExecuteAsync_ProviderUnavailableForPastExpiryOrder_SkipsItAndStillRecoversOtherOrder()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(OtherStudentId, UserRole.Student, preferredLanguage: "en");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room1 = await SeedRoomAsync(LandlordId);
        var room2 = await SeedRoomAsync(LandlordId);
        var order1 = await SeedOrderAsync(PayerId, room1.Id);
        var order2 = await SeedOrderAsync(OtherStudentId, room2.Id);
        var order1Before = (await _orders.GetByIdAsync(order1.Id))!;
        var order2Before = (await _orders.GetByIdAsync(order2.Id))!;
        var attempt1 = order1Before.Attempts.Single();
        var attempt2 = order2Before.Attempts.Single();
        _provider.SetLookupUnavailable(attempt1.ProviderOrderRef);
        _provider.SetLookup(attempt2.ProviderOrderRef, Lookup(
            attempt2.ProviderOrderRef,
            PaymentProviderLookupOutcome.Captured,
            transactionRef: "TX-ORDER-2",
            internalOrderId: "SEPAY-ORDER-2"));
        var sweepNow = FixedNow.AddMinutes(16);
        _clock.UtcNow = sweepNow;

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var order1After = (await _orders.GetByIdAsync(order1.Id))!;
        var order2After = (await _orders.GetByIdAsync(order2.Id))!;
        var room1After = (await _rooms.GetByIdAsync(room1.Id))!;
        var room2After = (await _rooms.GetByIdAsync(room2.Id))!;
        var order1Events = await _webhooks.ListByOrderIdAsync(order1.Id);
        Assert.Multiple(() =>
        {
            Assert.That(order1After.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(order1After.Version, Is.EqualTo(order1Before.Version));
            Assert.That(order1After.FailedAtUtc, Is.Null);
            Assert.That(order1After.ExpiredAtUtc, Is.Null);
            Assert.That(order1After.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(order1Events, Is.Empty);
            Assert.That(room1After.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(order2After.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(order2After.SucceededAtUtc, Is.EqualTo(sweepNow));
            Assert.That(room2After.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(
                _provider.LookupCalls,
                Is.EquivalentTo(new[] { attempt1.ProviderOrderRef, attempt2.ProviderOrderRef }));
        });
    }

    [Test]
    public async Task ExecuteAsync_SucceededAndRequiresReviewOrders_AreNotSwept()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(OtherStudentId, UserRole.Student, preferredLanguage: "en");
        await SeedUserAsync("student-third", UserRole.Student, preferredLanguage: "en");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var roomActive = await SeedRoomAsync(LandlordId);
        var roomSucceeded = await SeedRoomAsync(LandlordId, rented: true);
        var roomReview = await SeedRoomAsync(LandlordId);
        var activeOrder = await SeedOrderAsync(PayerId, roomActive.Id);
        var succeededOrder = await SeedOrderAsync(OtherStudentId, roomSucceeded.Id, succeeded: true, txRef: "TX-DONE");
        var reviewOrder = await SeedOrderAsync("student-third", roomReview.Id, requiresReview: true);
        var succeededBefore = (await _orders.GetByIdAsync(succeededOrder.Id))!;
        var reviewBefore = (await _orders.GetByIdAsync(reviewOrder.Id))!;
        var activeAttempt = activeOrder.Attempts.Single();
        _provider.SetLookup(activeAttempt.ProviderOrderRef, Lookup(
            activeAttempt.ProviderOrderRef,
            PaymentProviderLookupOutcome.Pending,
            orderStatus: "PENDING",
            transactionStatus: "PENDING"));

        await _useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand());

        var orderActiveAfter = (await _orders.GetByIdAsync(activeOrder.Id))!;
        var succeededAfter = (await _orders.GetByIdAsync(succeededOrder.Id))!;
        var reviewAfter = (await _orders.GetByIdAsync(reviewOrder.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(_provider.LookupCalls, Is.EqualTo(new[] { activeAttempt.ProviderOrderRef }));
            Assert.That(_provider.LookupCalls, Does.Not.Contain(succeededOrder.Attempts[0].ProviderOrderRef));
            Assert.That(_provider.LookupCalls, Does.Not.Contain(reviewOrder.Attempts[0].ProviderOrderRef));
            Assert.That(orderActiveAfter.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(succeededAfter.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(succeededAfter.Version, Is.EqualTo(succeededBefore.Version));
            Assert.That(reviewAfter.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(reviewAfter.Version, Is.EqualTo(reviewBefore.Version));
            Assert.That(CountRows("PaymentWebhookEvents"), Is.Zero);
        });
    }

    private static PaymentProviderOrderLookupResult Lookup(
        string providerOrderRef,
        PaymentProviderLookupOutcome outcome,
        string? transactionRef = null,
        string? internalOrderId = null,
        string? amountRaw = AmountRaw,
        string? currency = "VND",
        string? orderStatus = "CAPTURED",
        string? transactionStatus = "APPROVED",
        string? failureCode = null) =>
        new(
            outcome,
            providerOrderRef,
            orderStatus,
            transactionStatus,
            internalOrderId,
            transactionRef,
            amountRaw,
            currency,
            failureCode);

    private async Task<PaymentOrder> SeedActiveSetupAsync()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        return await SeedOrderAsync(PayerId, room.Id);
    }

    private async Task SeedReviewAdminsAsync()
    {
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        await SeedUserAsync(AdminViId, UserRole.Admin, preferredLanguage: "vi");
        await SeedUserAsync(LockedAdminId, UserRole.Admin, preferredLanguage: "en", lockedByAdmin: true);
        await SeedUserAsync(
            TempLockedAdminId, UserRole.Admin, preferredLanguage: "en", lockoutEndUtc: FixedNow.AddMinutes(10));
        await SeedUserAsync(OtherStudentId, UserRole.Student, preferredLanguage: "en");
    }

    private async Task AssertFlaggedForReviewAsync(
        PaymentOrder orderBefore,
        Room roomBefore,
        PaymentReviewReasonCode expectedReason,
        int expectedNotificationCount = 1)
    {
        var orderAfter = (await _orders.GetByIdAsync(orderBefore.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(orderBefore.RoomId))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(orderBefore.Id)).Single();
        var attemptBefore = orderBefore.Attempts[0];
        Assert.Multiple(() =>
        {
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(orderAfter.ReviewReasonCode, Is.EqualTo(expectedReason));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(orderAfter.SucceededAtUtc, Is.Null);
            Assert.That(orderAfter.Attempts[0].Status, Is.EqualTo(attemptBefore.Status));
            Assert.That(orderAfter.Attempts[0].ProviderTransactionRef, Is.EqualTo(attemptBefore.ProviderTransactionRef));
            Assert.That(roomAfter.Status, Is.EqualTo(roomBefore.Status));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo(expectedReason.ToString()));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(orderBefore.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(attemptBefore.Id));
            Assert.That(CountRows("Notifications"), Is.EqualTo(expectedNotificationCount));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    private async Task<User> SeedUserAsync(
        string id,
        UserRole role,
        string preferredLanguage = "en",
        bool lockedByAdmin = false,
        DateTime? lockoutEndUtc = null)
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
            lockoutEndUtc: lockoutEndUtc,
            createdAtUtc: FixedNow,
            updatedAtUtc: FixedNow,
            selectedCampusId: User.DefaultSelectedCampusId,
            preferredLanguage: preferredLanguage,
            version: 1,
            termsAcceptedAtUtc: FixedNow,
            termsVersion: User.CurrentTermsVersion,
            landlordVerificationStatus: isLandlord ? LandlordVerificationStatus.Approved : null,
            isLockedByAdmin: lockedByAdmin,
            adminLockReason: lockedByAdmin ? "Policy violation" : null,
            adminLockedAtUtc: lockedByAdmin ? FixedNow : null,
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

    private async Task<PaymentOrder> SeedOrderAsync(
        string payerUserId,
        string roomId,
        int attemptCount = 1,
        bool succeeded = false,
        bool requiresReview = false,
        string? txRef = null,
        PaymentProvider provider = PaymentProvider.SepayGateway)
    {
        var order = PaymentOrder.CreateRoomDeposit(
            id: Guid.NewGuid().ToString("N"),
            payerUserId: payerUserId,
            roomId: roomId,
            amountVnd: AmountVnd,
            provider: provider,
            idempotencyKey: Guid.NewGuid().ToString("N"),
            requestFingerprint: PaymentLaunchTokenService.ComputeRequestFingerprint(
                PaymentPurposeType.RoomDeposit,
                roomId),
            firstAttemptId: Guid.NewGuid().ToString("N"),
            launchTokenHash: UniqueSha256Hex(),
            launchTokenExpiresAtUtc: FixedNow.AddMinutes(5),
            utcNow: FixedNow);
        for (var attemptNumber = 2; attemptNumber <= attemptCount; attemptNumber++)
        {
            order.CreateNextAttempt(
                attemptId: Guid.NewGuid().ToString("N"),
                launchTokenHash: UniqueSha256Hex(),
                launchTokenExpiresAtUtc: FixedNow.AddMinutes(5),
                utcNow: FixedNow);
        }

        if (succeeded)
        {
            order.ApplyVerifiedSuccess(
                order.Attempts[0].Id,
                txRef ?? "TX-SEEDED",
                providerInternalOrderId: null,
                FixedNow.AddMinutes(1));
        }

        if (requiresReview)
        {
            order.FlagRequiresReview(PaymentReviewReasonCode.LatePayment, FixedNow.AddMinutes(1));
        }

        await _orders.AddAsync(order);
        return order;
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

    private static string Sha256Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string UniqueSha256Hex() =>
        Sha256Hex(Guid.NewGuid().ToString("N"));

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; }
    }

    private sealed class FakePaymentProvider : IPaymentProviderPort
    {
        private readonly Dictionary<string, Func<PaymentProviderOrderLookupResult>> _lookups =
            new(StringComparer.Ordinal);

        public List<string> LookupCalls { get; } = [];

        public PaymentProvider Provider => PaymentProvider.SepayGateway;

        public void SetLookup(string providerOrderRef, PaymentProviderOrderLookupResult result) =>
            _lookups[providerOrderRef] = () => result;

        public void SetLookupUnavailable(string providerOrderRef) =>
            _lookups[providerOrderRef] = () => throw new PaymentProviderUnavailableException();

        public void SetLookupTimeout(string providerOrderRef) =>
            _lookups[providerOrderRef] = () => throw new TaskCanceledException("Simulated provider HTTP timeout.");

        public PaymentSignedCheckoutForm BuildSignedCheckoutForm(PaymentCheckoutFormBuildRequest request) =>
            throw new NotSupportedException("Checkout form building is not used by reconciliation tests.");

        public PaymentWebhookAuthResult AuthenticateAndNormalizeWebhook(
            ReadOnlySpan<byte> rawBodyUtf8,
            string? secretKeyHeader) =>
            throw new NotSupportedException("Webhook authentication is not used by reconciliation tests.");

        public Task<PaymentProviderOrderLookupResult> LookupOrderAsync(
            string providerOrderRef,
            CancellationToken ct = default)
        {
            LookupCalls.Add(providerOrderRef);
            if (!_lookups.TryGetValue(providerOrderRef, out var lookup))
            {
                throw new InvalidOperationException($"No lookup configured for '{providerOrderRef}'.");
            }

            return Task.FromResult(lookup());
        }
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
