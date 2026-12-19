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
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Application.Payments;

/// <summary>
/// US15/T15.2 SePay IPN processing (UC-55, BR-PAY-09..11): auth-before-parse rejected evidence,
/// normalization validation, dedupe, unknown-order evidence, atomic verified success, and
/// RequiresReview paths with bilingual Admin notifications and post-commit pushes.
/// </summary>
[TestFixture]
public class ProcessSepayWebhookUseCaseTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
    private const string ValidSecret = "ipn-secret";
    private const string ValidBody = "{\"notification_type\":\"ORDER_PAID\"}";
    private const string SnakeCaseBody = "{\"notification_type\":\"ORDER_PAID\",\"order\":{\"order_invoice_number\":\"RTR-123456789012-A1\"},\"transaction\":{\"transaction_id\":\"TX-1\"}}";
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
    private ProcessSepayWebhookUseCase _useCase = null!;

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
        var unitOfWork = new SqliteUnitOfWork(_db.DbContext);
        var notifier = new PaymentEvidenceNotifier(
            _notifications,
            _users,
            _adminRecipients,
            _deviceRepo,
            _pushPort);
        _useCase = new ProcessSepayWebhookUseCase(
            _provider,
            _webhooks,
            _orders,
            _rooms,
            unitOfWork,
            _clock,
            notifier);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task ExecuteAsync_NullCommand_ThrowsArgumentNullException()
    {
        Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await _useCase.ExecuteAsync(null!));
    }

    [TestCase("", null)]
    [TestCase("", "wrong-secret")]
    [TestCase("{not-json", null)]
    [TestCase("{not-json", "wrong-secret")]
    [TestCase(SnakeCaseBody, null)]
    [TestCase(SnakeCaseBody, "wrong-secret")]
    public async Task ExecuteAsync_WrongOrMissingSecret_AppendsRejectedAuthOnlyAndThrowsInvalidToken(
        string rawBody,
        string? secretKeyHeader)
    {
        var order = await SeedActiveSetupAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var rawBytes = Encoding.UTF8.GetBytes(rawBody);
        var expectedSha = Sha256Hex(rawBytes);

        var exception = Assert.ThrowsAsync<InvalidTokenException>(async () =>
            await _useCase.ExecuteAsync(new ProcessSepayWebhookCommand(rawBytes, secretKeyHeader)));

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(order.RoomId))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.Message, Is.EqualTo("Payment webhook authentication failed."));
            Assert.That(CountRows("PaymentWebhookEvents"), Is.EqualTo(1));
            Assert.That(_db.ExecuteScalar<long>(
                """
                SELECT COUNT(1) FROM PaymentWebhookEvents
                WHERE AuthenticationResult = 'Rejected'
                  AND ProcessingStatus = 'RejectedAuth'
                  AND Provider = 'SepayGateway'
                  AND ProviderEventKey IS NULL
                  AND PayloadSha256 = @sha
                  AND PaymentOrderId IS NULL
                  AND PaymentAttemptId IS NULL
                  AND ProviderNotificationType IS NULL
                  AND ProviderOrderInvoiceNumber IS NULL
                  AND ProviderTransactionRef IS NULL
                  AND ProviderOrderStatus IS NULL
                  AND ProviderTransactionStatus IS NULL
                  AND ReportedAmountRaw IS NULL
                  AND ReportedCurrency IS NULL
                  AND NoteCode IS NULL;
                """,
                ("@sha", expectedSha)), Is.EqualTo(1));
            Assert.That(orderAfter.Status, Is.EqualTo(orderBefore.Status));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_AuthenticatedMalformedPayload_ThrowsValidationFailedWithoutEvent()
    {
        var order = await SeedActiveSetupAsync();
        _provider.ForceMalformed = true;
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var rawBytes = Encoding.UTF8.GetBytes("{malformed");

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ProcessSepayWebhookCommand(rawBytes, ValidSecret)));

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(order.RoomId))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(CountRows("PaymentWebhookEvents"), Is.Zero);
            Assert.That(orderAfter.Status, Is.EqualTo(orderBefore.Status));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });
    }

    [TestCase("ORDER_REFUND")]
    [TestCase("order_paid")]
    [TestCase("")]
    public async Task ExecuteAsync_UnknownNotificationType_ThrowsValidationFailedWithoutEvent(
        string notificationType)
    {
        await SeedActiveSetupAsync();
        _provider.NormalizedPayload = Payload(
            "RTR-BAD-TYPE-A1",
            eventKey: "evt-bad-type",
            notificationType: notificationType);

        var exception = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(ValidCommand()));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(CountRows("PaymentWebhookEvents"), Is.Zero);
            Assert.That(CountRows("Notifications"), Is.Zero);
        });
    }

    [Test]
    public async Task ExecuteAsync_OrderPaidForActiveOrder_AppliesSuccessAtomicallyWithNotificationsAndPushes()
    {
        var order = await SeedActiveSetupAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var rawBody = "{\"notification_type\":\"ORDER_PAID\",\"card_number\":\"9704000000000000\",\"card_holder_name\":\"Nguyen Van A\"}";
        var rawBytes = Encoding.UTF8.GetBytes(rawBody);
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-happy-1",
            transactionId: "TX-OK-1");

        var result = await _useCase.ExecuteAsync(new ProcessSepayWebhookCommand(rawBytes, ValidSecret));

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        var webhookEvents = await _webhooks.ListByOrderIdAsync(order.Id);
        var payerNotifications = (await _notifications.ListByUserIdAsync(PayerId, 1, 50)).Items;
        var landlordNotifications = (await _notifications.ListByUserIdAsync(LandlordId, 1, 50)).Items;
        var persistedAttempt = persistedOrder.Attempts.Single();
        var webhookEvent = webhookEvents.Single();

        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));

            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedOrder.SucceededAtUtc, Is.EqualTo(FixedNow));
            Assert.That(persistedAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(persistedAttempt.ProviderTransactionRef, Is.EqualTo("TX-OK-1"));
            Assert.That(persistedAttempt.CompletedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomBefore.Version + 1));

            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(webhookEvent.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(webhookEvent.ProviderEventKey, Is.EqualTo("evt-happy-1"));
            Assert.That(webhookEvent.PayloadSha256, Is.EqualTo(Sha256Hex(rawBytes)));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(persistedAttempt.Id));
            Assert.That(webhookEvent.ProviderNotificationType, Is.EqualTo("ORDER_PAID"));
            Assert.That(webhookEvent.ProviderOrderInvoiceNumber, Is.EqualTo(persistedAttempt.ProviderOrderRef));
            Assert.That(webhookEvent.ProviderTransactionRef, Is.EqualTo("TX-OK-1"));
            Assert.That(webhookEvent.ProviderOrderStatus, Is.EqualTo("CAPTURED"));
            Assert.That(webhookEvent.ProviderTransactionStatus, Is.EqualTo("APPROVED"));
            Assert.That(webhookEvent.ReportedAmountRaw, Is.EqualTo(AmountRaw));
            Assert.That(webhookEvent.ReportedCurrency, Is.EqualTo("VND"));
            Assert.That(webhookEvent.NoteCode, Is.Null);
            Assert.That(webhookEvent.ReceivedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(webhookEvent.ProcessedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(_db.ExecuteScalar<long>(
                """
                SELECT COUNT(1) FROM pragma_table_info('PaymentWebhookEvents')
                WHERE Name LIKE '%RawBody%' OR Name LIKE '%RawPayload%'
                   OR Name LIKE '%Header%' OR Name LIKE '%Card%';
                """), Is.Zero);

            Assert.That(CountRows("Notifications"), Is.EqualTo(2));
            Assert.That(payerNotifications, Has.Count.EqualTo(1));
            var payerNotification = payerNotifications.Single();
            Assert.That(payerNotification.Type, Is.EqualTo(NotificationType.DepositPaymentSucceeded));
            Assert.That(payerNotification.Title, Is.EqualTo("Thanh toán tiền cọc thành công"));
            Assert.That(
                payerNotification.Body,
                Is.EqualTo("Tiền cọc 2.000.000 ₫ cho \"Phòng trọ gần ICTU\" đã được xác nhận và phòng đã được giữ cho bạn."));
            Assert.That(payerNotification.TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(payerNotification.TargetId, Is.EqualTo(order.Id));

            Assert.That(landlordNotifications, Has.Count.EqualTo(1));
            var landlordNotification = landlordNotifications.Single();
            Assert.That(landlordNotification.Type, Is.EqualTo(NotificationType.RoomDepositReceived));
            Assert.That(landlordNotification.Title, Is.EqualTo("Room deposit received"));
            Assert.That(
                landlordNotification.Body,
                Is.EqualTo("A student paid the 2,000,000 ₫ deposit for \"Phòng trọ gần ICTU\" and the room is now rented."));
            Assert.That(landlordNotification.TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(landlordNotification.TargetId, Is.EqualTo(order.Id));
        });

        var payerMessages = PushMessagesFor(PayerId);
        var landlordMessages = PushMessagesFor(LandlordId);
        Assert.Multiple(() =>
        {
            Assert.That(payerMessages, Has.Count.EqualTo(1));
            Assert.That(payerMessages[0].Type, Is.EqualTo(NotificationType.DepositPaymentSucceeded));
            Assert.That(payerMessages[0].Title, Is.EqualTo("Thanh toán tiền cọc thành công"));
            Assert.That(payerMessages[0].TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(payerMessages[0].TargetId, Is.EqualTo(order.Id));
            Assert.That(landlordMessages, Has.Count.EqualTo(1));
            Assert.That(landlordMessages[0].Type, Is.EqualTo(NotificationType.RoomDepositReceived));
            Assert.That(landlordMessages[0].Title, Is.EqualTo("Room deposit received"));
            Assert.That(landlordMessages[0].TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(landlordMessages[0].TargetId, Is.EqualTo(order.Id));
        });
    }

    [Test]
    public async Task ExecuteAsync_DuplicateProviderEventKey_ReturnsDuplicateIgnoredWithoutSideEffects()
    {
        var order = await SeedActiveSetupAsync();
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-dup-1",
            transactionId: "TX-DUP-1");
        var first = await _useCase.ExecuteAsync(ValidCommand());
        var orderAfterFirst = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfterFirst = (await _rooms.GetByIdAsync(order.RoomId))!;
        var notificationsAfterFirst = CountRows("Notifications");
        var pushesAfterFirst = _pushPort.Sent.Count;
        Assert.That(first.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));

        var second = await _useCase.ExecuteAsync(ValidCommand());

        var orderAfterSecond = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfterSecond = (await _rooms.GetByIdAsync(order.RoomId))!;
        var webhookEvents = await _webhooks.ListByOrderIdAsync(order.Id);
        Assert.Multiple(() =>
        {
            Assert.That(second.Received, Is.True);
            Assert.That(second.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.DuplicateIgnored));
            Assert.That(second.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvents, Has.Count.EqualTo(1));
            Assert.That(orderAfterSecond.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderAfterSecond.Version, Is.EqualTo(orderAfterFirst.Version));
            Assert.That(orderAfterSecond.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(roomAfterSecond.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(roomAfterSecond.Version, Is.EqualTo(roomAfterFirst.Version));
            Assert.That(CountRows("Notifications"), Is.EqualTo(notificationsAfterFirst));
            Assert.That(_pushPort.Sent, Has.Count.EqualTo(pushesAfterFirst));
        });
    }

    [Test]
    public async Task ExecuteAsync_NewEventKeyForAlreadySucceededOrder_AppendsDuplicateIgnoredWithoutStateChange()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        var room = await SeedRoomAsync(LandlordId, rented: true);
        var order = await SeedOrderAsync(PayerId, room.Id, succeeded: true, txRef: "TX-SEEDED");
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(room.Id))!;
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-new-after-success",
            transactionId: "TX-SEEDED");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(room.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.DuplicateIgnored));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.DuplicateIgnored));
            Assert.That(webhookEvent.ProviderEventKey, Is.EqualTo("evt-new-after-success"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(order.Attempts[0].Id));
            Assert.That(webhookEvent.NoteCode, Is.Null);
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_IdenticalRepeatedOrderPaidOnSucceededOrderWithNewEventKey_RemainsDuplicateIgnored()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId, rented: true);
        var order = await SeedOrderAsync(PayerId, room.Id, succeeded: true, txRef: "TX-SEEDED");
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(room.Id))!;
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-identical-after-success",
            transactionId: "TX-SEEDED");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(room.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.DuplicateIgnored));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(orderAfter.SucceededAtUtc, Is.EqualTo(orderBefore.SucceededAtUtc));
            Assert.That(orderAfter.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(orderAfter.Attempts.Single().ProviderTransactionRef, Is.EqualTo("TX-SEEDED"));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.DuplicateIgnored));
            Assert.That(webhookEvent.NoteCode, Is.Null);
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_ConflictingTransactionRefOnSucceededOrder_RecordsNeedsReviewAndNotifiesAdmin()
    {
        await SeedUserAsync(PayerId, UserRole.Student);
        await SeedUserAsync(LandlordId, UserRole.Landlord);
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId, rented: true);
        var order = await SeedOrderAsync(PayerId, room.Id, succeeded: true, txRef: "TX-SEEDED");
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(room.Id))!;
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-conflict-after-success",
            transactionId: "TX-CONFLICT");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(room.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var adminNotification = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(orderAfter.SucceededAtUtc, Is.EqualTo(orderBefore.SucceededAtUtc));
            Assert.That(orderAfter.ReviewReasonCode, Is.Null);
            Assert.That(orderAfter.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(orderAfter.Attempts.Single().ProviderTransactionRef, Is.EqualTo("TX-SEEDED"));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("UnmatchedReference"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(order.Attempts[0].Id));
            Assert.That(CountRows("Notifications"), Is.EqualTo(1));
            Assert.That(adminNotification.Type, Is.EqualTo(NotificationType.DepositPaymentRequiresReview));
            Assert.That(
                adminNotification.Body,
                Is.EqualTo($"Payment order {order.Id} was flagged for review (UnmatchedReference)."));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_UnknownOrderReference_AppendsUnmatchedOrderEvidenceWithoutMutation()
    {
        var order = await SeedActiveSetupAsync();
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        _provider.NormalizedPayload = Payload(
            "RTR-000000000000-A1",
            eventKey: "evt-unknown-1",
            transactionId: "TX-UNKNOWN-1");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var roomAfter = (await _rooms.GetByIdAsync(order.RoomId))!;
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.UnmatchedOrder));
            Assert.That(result.PaymentOrderId, Is.Null);
            Assert.That(CountRows("PaymentWebhookEvents"), Is.EqualTo(1));
            Assert.That(_db.ExecuteScalar<long>(
                """
                SELECT COUNT(1) FROM PaymentWebhookEvents
                WHERE AuthenticationResult = 'Accepted'
                  AND ProcessingStatus = 'UnmatchedOrder'
                  AND Provider = 'SepayGateway'
                  AND ProviderEventKey = 'evt-unknown-1'
                  AND PaymentOrderId IS NULL
                  AND PaymentAttemptId IS NULL
                  AND NoteCode = 'UnmatchedReference'
                  AND ProviderNotificationType = 'ORDER_PAID'
                  AND ProviderOrderInvoiceNumber = 'RTR-000000000000-A1'
                  AND ProviderTransactionRef = 'TX-UNKNOWN-1'
                  AND ProviderOrderStatus = 'CAPTURED'
                  AND ProviderTransactionStatus = 'APPROVED'
                  AND ReportedAmountRaw = @amount
                  AND ReportedCurrency = 'VND';
                """,
                ("@amount", AmountRaw)), Is.EqualTo(1));
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(roomAfter.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(roomAfter.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_AmountMismatch_FlagsForReviewAndNotifiesOnlyActiveUnlockedAdmins()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        await SeedUserAsync(AdminViId, UserRole.Admin, preferredLanguage: "vi");
        await SeedUserAsync(LockedAdminId, UserRole.Admin, preferredLanguage: "en", lockedByAdmin: true);
        await SeedUserAsync(
            TempLockedAdminId,
            UserRole.Admin,
            preferredLanguage: "en",
            lockoutEndUtc: FixedNow.AddMinutes(10));
        await SeedUserAsync(OtherStudentId, UserRole.Student, preferredLanguage: "en");
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-amount-mismatch",
            transactionId: "TX-AMOUNT-MISMATCH",
            orderAmount: "1999999");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var persistedAttempt = persistedOrder.Attempts.Single();
        var adminEnNotifications = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items;
        var adminViNotifications = (await _notifications.ListByUserIdAsync(AdminViId, 1, 50)).Items;
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.AmountMismatch));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedOrder.SucceededAtUtc, Is.Null);
            Assert.That(persistedAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(persistedAttempt.ProviderTransactionRef, Is.Null);
            Assert.That(persistedAttempt.CompletedAtUtc, Is.Null);
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("AmountMismatch"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(persistedAttempt.Id));
            Assert.That(webhookEvent.ReportedAmountRaw, Is.EqualTo("1999999"));
        });

        Assert.Multiple(() =>
        {
            Assert.That(CountRows("Notifications"), Is.EqualTo(2));
            Assert.That(adminEnNotifications, Has.Count.EqualTo(1));
            var adminEnNotice = adminEnNotifications.Single();
            Assert.That(adminEnNotice.Type, Is.EqualTo(NotificationType.DepositPaymentRequiresReview));
            Assert.That(adminEnNotice.Title, Is.EqualTo("Payment requires review"));
            Assert.That(
                adminEnNotice.Body,
                Is.EqualTo($"Payment order {order.Id} was flagged for review (AmountMismatch)."));
            Assert.That(adminEnNotice.TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(adminEnNotice.TargetId, Is.EqualTo(order.Id));

            Assert.That(adminViNotifications, Has.Count.EqualTo(1));
            var adminViNotice = adminViNotifications.Single();
            Assert.That(adminViNotice.Type, Is.EqualTo(NotificationType.DepositPaymentRequiresReview));
            Assert.That(adminViNotice.Title, Is.EqualTo("Thanh toán cần được xem xét"));
            Assert.That(
                adminViNotice.Body,
                Is.EqualTo($"Đơn thanh toán {order.Id} đã được đánh dấu cần xem xét (AmountMismatch)."));
            Assert.That(adminViNotice.TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(adminViNotice.TargetId, Is.EqualTo(order.Id));
        });

        var payerNotifications = (await _notifications.ListByUserIdAsync(PayerId, 1, 50)).Items;
        var landlordNotifications = (await _notifications.ListByUserIdAsync(LandlordId, 1, 50)).Items;
        var lockedAdminNotifications = (await _notifications.ListByUserIdAsync(LockedAdminId, 1, 50)).Items;
        var tempLockedAdminNotifications = (await _notifications.ListByUserIdAsync(TempLockedAdminId, 1, 50)).Items;
        var studentNotifications = (await _notifications.ListByUserIdAsync(OtherStudentId, 1, 50)).Items;
        Assert.Multiple(() =>
        {
            Assert.That(payerNotifications, Is.Empty);
            Assert.That(landlordNotifications, Is.Empty);
            Assert.That(lockedAdminNotifications, Is.Empty);
            Assert.That(tempLockedAdminNotifications, Is.Empty);
            Assert.That(studentNotifications, Is.Empty);
        });

        var adminEnMessages = PushMessagesFor(AdminEnId);
        var adminViMessages = PushMessagesFor(AdminViId);
        Assert.Multiple(() =>
        {
            Assert.That(_pushPort.Sent, Has.Count.EqualTo(2));
            Assert.That(adminEnMessages, Has.Count.EqualTo(1));
            Assert.That(adminEnMessages[0].Type, Is.EqualTo(NotificationType.DepositPaymentRequiresReview));
            Assert.That(adminEnMessages[0].Title, Is.EqualTo("Payment requires review"));
            Assert.That(adminEnMessages[0].TargetType, Is.EqualTo(NotificationTargetType.PaymentOrder));
            Assert.That(adminEnMessages[0].TargetId, Is.EqualTo(order.Id));
            Assert.That(adminViMessages, Has.Count.EqualTo(1));
            Assert.That(adminViMessages[0].Title, Is.EqualTo("Thanh toán cần được xem xét"));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
            Assert.That(PushMessagesFor(LockedAdminId), Is.Empty);
            Assert.That(PushMessagesFor(TempLockedAdminId), Is.Empty);
        });
    }

    [TestCase("USD", "VND")]
    [TestCase("VND", "USD")]
    public async Task ExecuteAsync_CurrencyMismatch_FlagsForReviewWithCurrencyMismatch(
        string orderCurrency,
        string transactionCurrency)
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: $"evt-currency-{orderCurrency}-{transactionCurrency}",
            transactionId: "TX-CURRENCY",
            orderCurrency: orderCurrency,
            transactionCurrency: transactionCurrency);

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var adminNotifications = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items;
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.CurrencyMismatch));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedOrder.SucceededAtUtc, Is.Null);
            Assert.That(persistedOrder.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("CurrencyMismatch"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(adminNotifications, Has.Count.EqualTo(1));
            Assert.That(
                adminNotifications.Single().Body,
                Is.EqualTo($"Payment order {order.Id} was flagged for review (CurrencyMismatch)."));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_RoomNoLongerAvailable_FlagsForReviewWithoutRoomMutation()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var rentedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        rentedRoom.MarkRented();
        await _rooms.UpdateAsync(rentedRoom);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-room-unavailable",
            transactionId: "TX-ROOM-UNAVAILABLE");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var adminNotifications = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items;
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.RoomUnavailable));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedOrder.SucceededAtUtc, Is.Null);
            Assert.That(persistedOrder.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("RoomUnavailable"));
            Assert.That(CountRows("Notifications"), Is.EqualTo(1));
            Assert.That(adminNotifications, Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_LateOrderPaidAfterExpiry_FlagsForReviewAsLatePayment()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var expiringOrder = (await _orders.GetByIdAsync(order.Id))!;
        expiringOrder.Expire(FixedNow.AddMinutes(16));
        await _orders.UpdateAsync(expiringOrder);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        _clock.UtcNow = FixedNow.AddMinutes(20);
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-late-payment",
            transactionId: "TX-LATE-PAYMENT");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var adminBody = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items.Single().Body;
        Assert.Multiple(() =>
        {
            Assert.That(orderBefore.Status, Is.EqualTo(PaymentOrderStatus.Expired));
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.LatePayment));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedOrder.SucceededAtUtc, Is.Null);
            Assert.That(persistedOrder.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Expired));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("LatePayment"));
            Assert.That(webhookEvent.ReceivedAtUtc, Is.EqualTo(FixedNow.AddMinutes(20)));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(CountRows("Notifications"), Is.EqualTo(1));
            Assert.That(
                adminBody,
                Is.EqualTo($"Payment order {order.Id} was flagged for review (LatePayment)."));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_LateOrderPaidWithWrongAmount_FlagsAmountMismatchBeforeLatePayment()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var expiringOrder = (await _orders.GetByIdAsync(order.Id))!;
        expiringOrder.Expire(FixedNow.AddMinutes(16));
        await _orders.UpdateAsync(expiringOrder);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        _clock.UtcNow = FixedNow.AddMinutes(20);
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-late-amount-mismatch",
            transactionId: "TX-LATE-AMOUNT-MISMATCH",
            orderAmount: "1999999");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var adminNotification = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That(orderBefore.Status, Is.EqualTo(PaymentOrderStatus.Expired));
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.AmountMismatch));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedOrder.SucceededAtUtc, Is.Null);
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("AmountMismatch"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.ReportedAmountRaw, Is.EqualTo("1999999"));
            Assert.That(adminNotification.Type, Is.EqualTo(NotificationType.DepositPaymentRequiresReview));
            Assert.That(
                adminNotification.Body,
                Is.EqualTo($"Payment order {order.Id} was flagged for review (AmountMismatch)."));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_OrderPaidForFailedAttemptOnActiveOrder_FlagsContradictoryEvidenceWithoutConflict()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var seededOrder = (await _orders.GetByIdAsync(order.Id))!;
        var attemptId = seededOrder.Attempts.Single().Id;
        seededOrder.RecordAttemptTerminalFailure(attemptId, "DECLINED", FixedNow);
        await _orders.UpdateAsync(seededOrder);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        var failedAttempt = orderBefore.Attempts.Single();
        _provider.NormalizedPayload = Payload(
            failedAttempt.ProviderOrderRef,
            eventKey: "evt-paid-failed-attempt",
            transactionId: "TX-FAILED-ATTEMPT");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var persistedAttempt = persistedOrder.Attempts.Single();
        var adminNotification = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That(orderBefore.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(failedAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.ContradictoryEvidence));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedOrder.SucceededAtUtc, Is.Null);
            Assert.That(persistedAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Failed));
            Assert.That(persistedAttempt.FailureCode, Is.EqualTo("DECLINED"));
            Assert.That(persistedAttempt.ProviderTransactionRef, Is.Null);
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("ContradictoryEvidence"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(attemptId));
            Assert.That(adminNotification.Type, Is.EqualTo(NotificationType.DepositPaymentRequiresReview));
            Assert.That(
                adminNotification.Body,
                Is.EqualTo($"Payment order {order.Id} was flagged for review (ContradictoryEvidence)."));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_TransactionVoidOnActiveOrder_FlagsForReviewAsTransactionVoid()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-void-active",
            notificationType: "TRANSACTION_VOID",
            transactionId: "TX-VOID-ACTIVE");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var persistedAttempt = persistedOrder.Attempts.Single();
        var adminBody = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items.Single().Body;
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.TransactionVoid));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedOrder.SucceededAtUtc, Is.Null);
            Assert.That(persistedAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(persistedAttempt.ProviderTransactionRef, Is.Null);
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.ProviderNotificationType, Is.EqualTo("TRANSACTION_VOID"));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("TransactionVoid"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(persistedAttempt.Id));
            Assert.That(CountRows("Notifications"), Is.EqualTo(1));
            Assert.That(
                adminBody,
                Is.EqualTo($"Payment order {order.Id} was flagged for review (TransactionVoid)."));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_TransactionVoidAfterSucceeded_FlagsForReviewAndRetainsSuccessState()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-success-before-void",
            transactionId: "TX-VOID-SUCCESS");
        var success = await _useCase.ExecuteAsync(ValidCommand());
        Assert.That(success.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));

        var succeededOrder = (await _orders.GetByIdAsync(order.Id))!;
        var rentedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        var notificationsAfterSuccess = CountRows("Notifications");
        var pushesAfterSuccess = _pushPort.Sent.Count;
        _clock.UtcNow = FixedNow.AddMinutes(1);
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-void-after-success",
            notificationType: "TRANSACTION_VOID",
            transactionId: "TX-VOID-SUCCESS");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        var events = await _webhooks.ListByOrderIdAsync(order.Id);
        var voidEvent = events.Single(item => item.ProviderEventKey == "evt-void-after-success");
        var persistedAttempt = persistedOrder.Attempts.Single();
        var payerNotificationCount = (await _notifications.ListByUserIdAsync(PayerId, 1, 50)).Items.Count;
        var landlordNotificationCount = (await _notifications.ListByUserIdAsync(LandlordId, 1, 50)).Items.Count;
        var adminNotificationCount = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items.Count;
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.TransactionVoid));
            Assert.That(persistedOrder.SucceededAtUtc, Is.EqualTo(FixedNow));
            Assert.That(persistedOrder.Version, Is.EqualTo(succeededOrder.Version + 1));
            Assert.That(persistedAttempt.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(persistedAttempt.ProviderTransactionRef, Is.EqualTo("TX-VOID-SUCCESS"));
            Assert.That(persistedAttempt.CompletedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(persistedRoom.Version, Is.EqualTo(rentedRoom.Version));
            Assert.That(events, Has.Count.EqualTo(2));
            Assert.That(voidEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(voidEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(voidEvent.NoteCode, Is.EqualTo("TransactionVoid"));
            Assert.That(voidEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(voidEvent.PaymentAttemptId, Is.EqualTo(persistedAttempt.Id));
            Assert.That(CountRows("Notifications"), Is.EqualTo(notificationsAfterSuccess + 1));
            Assert.That(payerNotificationCount, Is.EqualTo(1));
            Assert.That(landlordNotificationCount, Is.EqualTo(1));
            Assert.That(adminNotificationCount, Is.EqualTo(1));
            Assert.That(_pushPort.Sent, Has.Count.EqualTo(pushesAfterSuccess + 1));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(LandlordId), Has.Count.EqualTo(1));
        });
    }

    [TestCase("PENDING", "APPROVED")]
    [TestCase("CAPTURED", "FAILED")]
    public async Task ExecuteAsync_ContradictoryStatuses_FlagsForReviewAsContradictoryEvidence(
        string orderStatus,
        string transactionStatus)
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: $"evt-contradict-{orderStatus}-{transactionStatus}",
            transactionId: "TX-CONTRADICTORY",
            orderStatus: orderStatus,
            transactionStatus: transactionStatus);

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        var adminBody = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items.Single().Body;
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.ContradictoryEvidence));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderBefore.Version + 1));
            Assert.That(persistedOrder.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("ContradictoryEvidence"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(CountRows("Notifications"), Is.EqualTo(1));
            Assert.That(
                adminBody,
                Is.EqualTo($"Payment order {order.Id} was flagged for review (ContradictoryEvidence)."));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_ConflictingTransactionReference_FlagsKnownOrderForUnmatchedReference()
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
        var orderBBefore = (await _orders.GetByIdAsync(orderB.Id))!;
        var roomABefore = (await _rooms.GetByIdAsync(roomA.Id))!;
        _provider.NormalizedPayload = Payload(
            orderA.Attempts[0].ProviderOrderRef,
            eventKey: "evt-conflict-tx",
            transactionId: "TX-DUP");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var persistedOrderA = (await _orders.GetByIdAsync(orderA.Id))!;
        var persistedOrderB = (await _orders.GetByIdAsync(orderB.Id))!;
        var persistedRoomA = (await _rooms.GetByIdAsync(roomA.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(orderA.Id)).Single();
        var adminBody = (await _notifications.ListByUserIdAsync(AdminEnId, 1, 50)).Items.Single().Body;
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(orderA.Id));
            Assert.That(persistedOrderA.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrderA.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.UnmatchedReference));
            Assert.That(persistedOrderA.Version, Is.EqualTo(orderABefore.Version + 1));
            Assert.That(persistedOrderA.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(persistedOrderA.Attempts.Single().ProviderTransactionRef, Is.Null);
            Assert.That(persistedRoomA.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoomA.Version, Is.EqualTo(roomABefore.Version));
            Assert.That(persistedOrderB.Status, Is.EqualTo(PaymentOrderStatus.Succeeded));
            Assert.That(persistedOrderB.Version, Is.EqualTo(orderBBefore.Version));
            Assert.That(persistedOrderB.Attempts.Single().ProviderTransactionRef, Is.EqualTo("TX-DUP"));
            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("UnmatchedReference"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(orderA.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(orderA.Attempts[0].Id));
            Assert.That(CountRows("Notifications"), Is.EqualTo(1));
            Assert.That(
                adminBody,
                Is.EqualTo($"Payment order {orderA.Id} was flagged for review (UnmatchedReference)."));
            Assert.That(PushMessagesFor(AdminEnId), Has.Count.EqualTo(1));
            Assert.That(PushMessagesFor(PayerId), Is.Empty);
            Assert.That(PushMessagesFor(LandlordId), Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_EvidenceForAlreadyRequiresReviewOrder_AppendsNeedsReviewWithoutMutation()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var reviewOrder = (await _orders.GetByIdAsync(order.Id))!;
        reviewOrder.FlagRequiresReview(PaymentReviewReasonCode.LatePayment, FixedNow.AddSeconds(1));
        await _orders.UpdateAsync(reviewOrder);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        var roomBefore = (await _rooms.GetByIdAsync(order.RoomId))!;
        _provider.NormalizedPayload = Payload(
            order.Attempts[0].ProviderOrderRef,
            eventKey: "evt-on-existing-review",
            transactionId: "TX-ON-REVIEW");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var persistedOrder = (await _orders.GetByIdAsync(order.Id))!;
        var persistedRoom = (await _rooms.GetByIdAsync(order.RoomId))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(persistedOrder.Status, Is.EqualTo(PaymentOrderStatus.RequiresReview));
            Assert.That(persistedOrder.ReviewReasonCode, Is.EqualTo(PaymentReviewReasonCode.LatePayment));
            Assert.That(persistedOrder.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(persistedOrder.Attempts.Single().Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(persistedRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(persistedRoom.Version, Is.EqualTo(roomBefore.Version));
            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("LatePayment"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(webhookEvent.PaymentAttemptId, Is.EqualTo(order.Attempts[0].Id));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });
    }

    [Test]
    public async Task ExecuteAsync_EvidenceForResolvedOfflineOrder_AppendsNeedsReviewWithoutMutation()
    {
        var order = await SeedActiveSetupAsync();
        await SeedUserAsync(AdminEnId, UserRole.Admin, preferredLanguage: "en");
        var resolvedOrder = (await _orders.GetByIdAsync(order.Id))!;
        resolvedOrder.FlagRequiresReview(PaymentReviewReasonCode.LatePayment, FixedNow.AddSeconds(1));
        resolvedOrder.ResolveReviewOffline(AdminEnId, "Refunded offline", FixedNow.AddSeconds(2));
        await _orders.UpdateAsync(resolvedOrder);
        var orderBefore = (await _orders.GetByIdAsync(order.Id))!;
        _provider.NormalizedPayload = Payload(
            resolvedOrder.Attempts[0].ProviderOrderRef,
            eventKey: "evt-on-resolved-offline",
            transactionId: "TX-ON-RESOLVED");

        var result = await _useCase.ExecuteAsync(ValidCommand());

        var orderAfter = (await _orders.GetByIdAsync(order.Id))!;
        var webhookEvent = (await _webhooks.ListByOrderIdAsync(order.Id)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.Received, Is.True);
            Assert.That(result.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(result.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(orderAfter.Status, Is.EqualTo(PaymentOrderStatus.ResolvedOffline));
            Assert.That(orderAfter.Version, Is.EqualTo(orderBefore.Version));
            Assert.That(webhookEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(webhookEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(webhookEvent.NoteCode, Is.EqualTo("LatePayment"));
            Assert.That(webhookEvent.PaymentOrderId, Is.EqualTo(order.Id));
            Assert.That(CountRows("Notifications"), Is.Zero);
            Assert.That(_pushPort.Sent, Is.Empty);
        });
    }

    private static ProcessSepayWebhookCommand ValidCommand() =>
        new(Encoding.UTF8.GetBytes(ValidBody), ValidSecret);

    private static SepayIpnRequest Payload(
        string invoiceRef,
        string eventKey,
        string notificationType = "ORDER_PAID",
        string orderAmount = AmountRaw,
        string orderCurrency = "VND",
        string orderStatus = "CAPTURED",
        string transactionId = "TX-DEFAULT",
        string transactionStatus = "APPROVED",
        string transactionAmount = AmountRaw,
        string transactionCurrency = "VND") =>
        new(
            eventKey,
            notificationType,
            new SepayIpnOrderDto(invoiceRef, orderAmount, orderCurrency, orderStatus),
            new SepayIpnTransactionDto(transactionId, transactionStatus, transactionAmount, transactionCurrency));

    private async Task<PaymentOrder> SeedActiveSetupAsync()
    {
        await SeedUserAsync(PayerId, UserRole.Student, preferredLanguage: "vi");
        await SeedUserAsync(LandlordId, UserRole.Landlord, preferredLanguage: "en");
        var room = await SeedRoomAsync(LandlordId);
        return await SeedOrderAsync(PayerId, room.Id);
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
        long amountVnd = AmountVnd,
        bool succeeded = false,
        string? txRef = null)
    {
        var order = PaymentOrder.CreateRoomDeposit(
            id: Guid.NewGuid().ToString("N"),
            payerUserId: payerUserId,
            roomId: roomId,
            amountVnd: amountVnd,
            provider: PaymentProvider.SepayGateway,
            idempotencyKey: Guid.NewGuid().ToString("N"),
            requestFingerprint: PaymentLaunchTokenService.ComputeRequestFingerprint(
                PaymentPurposeType.RoomDeposit,
                roomId),
            firstAttemptId: Guid.NewGuid().ToString("N"),
            launchTokenHash: UniqueSha256Hex(),
            launchTokenExpiresAtUtc: FixedNow.AddMinutes(5),
            utcNow: FixedNow);
        if (succeeded)
        {
            order.ApplyVerifiedSuccess(
                order.Attempts[0].Id,
                txRef ?? "TX-SEEDED",
                providerInternalOrderId: null,
                FixedNow.AddMinutes(1));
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

    private static string Sha256Hex(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static string Sha256Hex(string value) =>
        Sha256Hex(Encoding.UTF8.GetBytes(value));

    private static string UniqueSha256Hex() =>
        Sha256Hex(Guid.NewGuid().ToString("N"));

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; }
    }

    private sealed class FakePaymentProvider : IPaymentProviderPort
    {
        public SepayIpnRequest? NormalizedPayload { get; set; }

        public bool ForceMalformed { get; set; }

        public PaymentProvider Provider => PaymentProvider.SepayGateway;

        public PaymentSignedCheckoutForm BuildSignedCheckoutForm(
            PaymentCheckoutFormBuildRequest request) =>
            throw new NotSupportedException("Checkout form building is not used by webhook tests.");

        public PaymentWebhookAuthResult AuthenticateAndNormalizeWebhook(
            ReadOnlySpan<byte> rawBodyUtf8,
            string? secretKeyHeader)
        {
            var payloadSha256 = Sha256Hex(rawBodyUtf8);
            if (!string.Equals(secretKeyHeader, ValidSecret, StringComparison.Ordinal))
            {
                return PaymentWebhookAuthResult.Rejected(payloadSha256);
            }

            return ForceMalformed
                ? PaymentWebhookAuthResult.Malformed(payloadSha256)
                : PaymentWebhookAuthResult.Authenticated(payloadSha256, NormalizedPayload!);
        }

        public Task<PaymentProviderOrderLookupResult> LookupOrderAsync(
            string providerOrderRef,
            CancellationToken ct = default) =>
            throw new NotSupportedException("Order lookup is not used by webhook tests.");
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
