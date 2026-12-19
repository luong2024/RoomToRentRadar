using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Application.Localization;
using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Payments;

/// <summary>
/// US15/T15.2 shared payment application helpers: payer eligibility (BR-PAY-01), launch tokens and URL (BR-PAY-04/05),
/// bilingual notification formatting (BR-I18N-04), least-privilege projections (BR-PAY-15) and resilient dispatch.
/// </summary>
[TestFixture]
public class PaymentHelpersTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
    private const string RoomId = "room-1";
    private const string OrderId = "11111111111111111111111111111111";
    private const string FirstAttemptId = "22222222222222222222222222222222";

    [Test]
    public void EnsureEligible_NullUser_ThrowsInvalidTokenException()
    {
        Assert.Throws<InvalidTokenException>(
            () => PaymentPayerEligibilityGuard.EnsureEligible(null, FixedNow));
    }

    [Test]
    public void EnsureEligible_StudentAndAdmin_AreAllowed()
    {
        PaymentPayerEligibilityGuard.EnsureEligible(BuildUser(UserRole.Student), FixedNow);
        PaymentPayerEligibilityGuard.EnsureEligible(BuildUser(UserRole.Admin), FixedNow);
    }

    [Test]
    public void EnsureEligible_Landlord_ThrowsPaymentNotAllowedException()
    {
        var exception = Assert.Throws<PaymentNotAllowedException>(
            () => PaymentPayerEligibilityGuard.EnsureEligible(BuildUser(UserRole.Landlord), FixedNow));

        Assert.That(exception!.ErrorCode, Is.EqualTo("PAYMENT_NOT_ALLOWED"));
    }

    [Test]
    public void EnsureEligible_AdminLockedUser_ThrowsAccountLockedWithReason()
    {
        var user = BuildUser(UserRole.Student, lockedByAdmin: true, adminLockReason: "Spam");

        var exception = Assert.Throws<AccountLockedException>(
            () => PaymentPayerEligibilityGuard.EnsureEligible(user, FixedNow));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.IsLockedByAdmin, Is.True);
            Assert.That(exception.LockReason, Is.EqualTo("Spam"));
        });
    }

    [Test]
    public void EnsureEligible_TemporarilyLockedUser_ThrowsAccountLockedUntilLockoutEnd()
    {
        var lockoutEnd = FixedNow.AddMinutes(10);
        var user = BuildUser(UserRole.Student, lockoutEndUtc: lockoutEnd);

        var exception = Assert.Throws<AccountLockedException>(
            () => PaymentPayerEligibilityGuard.EnsureEligible(user, FixedNow));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.IsLockedByAdmin, Is.False);
            Assert.That(exception.LockoutEndUtc, Is.EqualTo(lockoutEnd));
        });
    }

    [Test]
    public void EnsureEligible_ExpiredTemporaryLockout_AllowsStudent()
    {
        var user = BuildUser(UserRole.Student, lockoutEndUtc: FixedNow.AddMinutes(-1));

        PaymentPayerEligibilityGuard.EnsureEligible(user, FixedNow);
    }

    [Test]
    public void GenerateRawToken_Returns43CharBase64UrlToken()
    {
        var token = PaymentLaunchTokenService.GenerateRawToken();

        Assert.Multiple(() =>
        {
            Assert.That(token, Has.Length.EqualTo(43));
            Assert.That(token, Does.Match("^[A-Za-z0-9_-]{43}$"));
            Assert.That(PaymentLaunchTokenService.IsValidTokenFormat(token), Is.True);
        });
    }

    [Test]
    public void GenerateRawToken_ReturnsUniqueTokens()
    {
        var tokens = Enumerable.Range(0, 25)
            .Select(_ => PaymentLaunchTokenService.GenerateRawToken())
            .ToList();

        Assert.That(tokens.Distinct(StringComparer.Ordinal).Count(), Is.EqualTo(tokens.Count));
    }

    [Test]
    public void IsValidTokenFormat_InvalidTokens_ReturnFalse()
    {
        var valid = PaymentLaunchTokenService.GenerateRawToken();
        var invalidTokens = new string?[]
        {
            null,
            string.Empty,
            valid[..42],
            valid + "A",
            valid[..42] + "!",
            valid[..42] + "="
        };

        Assert.Multiple(() =>
        {
            foreach (var token in invalidTokens)
            {
                Assert.That(
                    PaymentLaunchTokenService.IsValidTokenFormat(token),
                    Is.False,
                    $"Token '{token ?? "<null>"}' must be rejected.");
            }

            Assert.That(PaymentLaunchTokenService.IsValidTokenFormat(valid), Is.True);
        });
    }

    [Test]
    public void HashToken_ValidToken_ReturnsLowercaseSha256Hex()
    {
        var token = PaymentLaunchTokenService.GenerateRawToken();

        var hash = PaymentLaunchTokenService.HashToken(token);

        Assert.Multiple(() =>
        {
            Assert.That(hash, Has.Length.EqualTo(64));
            Assert.That(hash, Does.Match("^[0-9a-f]{64}$"));
            Assert.That(hash, Is.EqualTo(Sha256Hex(token)));
            Assert.That(PaymentLaunchTokenService.HashToken(token), Is.EqualTo(hash));
        });
    }

    [Test]
    public void HashToken_BlankToken_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => PaymentLaunchTokenService.HashToken(string.Empty));
        Assert.Throws<ArgumentException>(() => PaymentLaunchTokenService.HashToken("   "));
        Assert.Throws<ArgumentNullException>(() => PaymentLaunchTokenService.HashToken(null!));
    }

    [Test]
    public void ComputeRequestFingerprint_RoomDeposit_ReturnsSha256OfCanonicalString()
    {
        var expected = Sha256Hex($"RoomDeposit:{RoomId}");

        var fingerprint = PaymentLaunchTokenService.ComputeRequestFingerprint(PaymentPurposeType.RoomDeposit, RoomId);

        Assert.Multiple(() =>
        {
            Assert.That(fingerprint, Has.Length.EqualTo(64));
            Assert.That(fingerprint, Does.Match("^[0-9a-f]{64}$"));
            Assert.That(fingerprint, Is.EqualTo(expected));
            Assert.That(
                PaymentLaunchTokenService.ComputeRequestFingerprint(PaymentPurposeType.RoomDeposit, $"  {RoomId}  "),
                Is.EqualTo(expected));
        });
    }

    [Test]
    public void ComputeRequestFingerprint_InvalidPurpose_ThrowsDomainValidationException()
    {
        var exception = Assert.Throws<DomainValidationException>(
            () => PaymentLaunchTokenService.ComputeRequestFingerprint((PaymentPurposeType)999, RoomId));

        Assert.That(exception!.ErrorCode, Is.EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public void ComputeLaunchTokenExpiry_ReturnsEarlierOfFiveMinutesAndOrderExpiry()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                PaymentLaunchTokenService.ComputeLaunchTokenExpiry(FixedNow, FixedNow.AddMinutes(15)),
                Is.EqualTo(FixedNow.AddMinutes(5)));
            Assert.That(
                PaymentLaunchTokenService.ComputeLaunchTokenExpiry(FixedNow, FixedNow.AddMinutes(3)),
                Is.EqualTo(FixedNow.AddMinutes(3)));
            Assert.That(
                PaymentLaunchTokenService.ComputeLaunchTokenExpiry(FixedNow, FixedNow.AddMinutes(5)),
                Is.EqualTo(FixedNow.AddMinutes(5)));
        });
    }

    [Test]
    public void BuildLaunchUrl_DefaultAndTrailingSlashBaseUrls_ReturnCheckoutUrl()
    {
        const string token = "abc_DEF-123";

        Assert.Multiple(() =>
        {
            Assert.That(
                PaymentLaunchTokenService.BuildLaunchUrl(null, token),
                Is.EqualTo($"http://localhost:5000/api/payments/checkout/{token}"));
            Assert.That(
                PaymentLaunchTokenService.BuildLaunchUrl("   ", token),
                Is.EqualTo($"http://localhost:5000/api/payments/checkout/{token}"));
            Assert.That(
                PaymentLaunchTokenService.BuildLaunchUrl(" https://demo.example.com/ ", token),
                Is.EqualTo($"https://demo.example.com/api/payments/checkout/{token}"));
            Assert.That(
                PaymentLaunchTokenService.BuildLaunchUrl("http://10.0.2.2:5000///", token),
                Is.EqualTo($"http://10.0.2.2:5000/api/payments/checkout/{token}"));
        });
    }

    [Test]
    public void BuildLaunchUrl_InvalidBaseUrl_ThrowsDomainValidationException()
    {
        var invalidBaseUrls = new[] { "not-a-url", "/relative", "ftp://example.com", "http://" };

        foreach (var baseUrl in invalidBaseUrls)
        {
            var exception = Assert.Throws<DomainValidationException>(
                () => PaymentLaunchTokenService.BuildLaunchUrl(baseUrl, "token"));

            Assert.Multiple(() =>
            {
                Assert.That(
                    exception!.Message,
                    Is.EqualTo("PublicBaseUrl must be an absolute http(s) URL."));
                Assert.That(exception.ErrorCode, Is.EqualTo("VALIDATION_FAILED"));
            });
        }
    }

    [Test]
    public void CreateCheckoutAction_ReturnsServerLandingPageAction()
    {
        var token = PaymentLaunchTokenService.GenerateRawToken();
        var expiresAt = FixedNow.AddMinutes(5);

        var action = PaymentLaunchTokenService.CreateCheckoutAction("https://demo.example.com/", token, expiresAt);

        Assert.Multiple(() =>
        {
            Assert.That(action.LaunchType, Is.EqualTo("ServerLandingPage"));
            Assert.That(action.LaunchUrl, Is.EqualTo($"https://demo.example.com/api/payments/checkout/{token}"));
            Assert.That(action.ExpiresAtUtc, Is.EqualTo(expiresAt));
        });
    }

    [Test]
    public void FormatDepositPaymentSucceeded_EnglishAndVietnamese_ReturnsLocalizedText()
    {
        const string roomTitle = "Phong tro gan ICTU";

        var english = NotificationTextLocalizer.FormatDepositPaymentSucceeded("en", roomTitle, 2_500_000);
        var vietnamese = NotificationTextLocalizer.FormatDepositPaymentSucceeded("vi", roomTitle, 2_500_000);

        Assert.Multiple(() =>
        {
            Assert.That(english.Title, Is.EqualTo("Room deposit payment successful"));
            Assert.That(
                english.Body,
                Is.EqualTo("Your deposit of 2,500,000 ₫ for \"Phong tro gan ICTU\" was confirmed and the room is now rented to you."));
            Assert.That(vietnamese.Title, Is.EqualTo("Thanh toán tiền cọc thành công"));
            Assert.That(
                vietnamese.Body,
                Is.EqualTo("Tiền cọc 2.500.000 ₫ cho \"Phong tro gan ICTU\" đã được xác nhận và phòng đã được giữ cho bạn."));
        });
    }

    [Test]
    public void FormatRoomDepositReceived_EnglishAndVietnamese_ReturnsLocalizedText()
    {
        const string roomTitle = "Phong tro gan ICTU";

        var english = NotificationTextLocalizer.FormatRoomDepositReceived("en", roomTitle, 2_500_000);
        var vietnamese = NotificationTextLocalizer.FormatRoomDepositReceived("vi", roomTitle, 2_500_000);

        Assert.Multiple(() =>
        {
            Assert.That(english.Title, Is.EqualTo("Room deposit received"));
            Assert.That(
                english.Body,
                Is.EqualTo("A student paid the 2,500,000 ₫ deposit for \"Phong tro gan ICTU\" and the room is now rented."));
            Assert.That(vietnamese.Title, Is.EqualTo("Đã nhận tiền cọc phòng"));
            Assert.That(
                vietnamese.Body,
                Is.EqualTo("Sinh viên đã thanh toán tiền cọc 2.500.000 ₫ cho phòng \"Phong tro gan ICTU\" và phòng đã được thuê."));
        });
    }

    [Test]
    public void FormatDepositPaymentRequiresReview_EnglishAndVietnamese_ReturnsLocalizedText()
    {
        const string orderId = "order-1";

        var english = NotificationTextLocalizer.FormatDepositPaymentRequiresReview("en", orderId, "AmountMismatch");
        var vietnamese = NotificationTextLocalizer.FormatDepositPaymentRequiresReview("vi", orderId, "AmountMismatch");

        Assert.Multiple(() =>
        {
            Assert.That(english.Title, Is.EqualTo("Payment requires review"));
            Assert.That(english.Body, Is.EqualTo("Payment order order-1 was flagged for review (AmountMismatch)."));
            Assert.That(vietnamese.Title, Is.EqualTo("Thanh toán cần được xem xét"));
            Assert.That(vietnamese.Body, Is.EqualTo("Đơn thanh toán order-1 đã được đánh dấu cần xem xét (AmountMismatch)."));
        });
    }

    [Test]
    public void FormatDepositPaymentRequiresReview_MissingReason_FallsBackToRequiresReview()
    {
        var english = NotificationTextLocalizer.FormatDepositPaymentRequiresReview("en", "order-1", null);
        var vietnamese = NotificationTextLocalizer.FormatDepositPaymentRequiresReview("vi", "order-1", "   ");

        Assert.Multiple(() =>
        {
            Assert.That(english.Body, Is.EqualTo("Payment order order-1 was flagged for review (RequiresReview)."));
            Assert.That(vietnamese.Body, Is.EqualTo("Đơn thanh toán order-1 đã được đánh dấu cần xem xét (RequiresReview)."));
        });
    }

    [Test]
    public void FormatDepositReviewResolved_EnglishAndVietnamese_ReturnsLocalizedText()
    {
        const string orderId = "order-1";

        var english = NotificationTextLocalizer.FormatDepositReviewResolved("en", orderId, "ConfirmSucceeded");
        var vietnamese = NotificationTextLocalizer.FormatDepositReviewResolved("vi", orderId, "ConfirmSucceeded");

        Assert.Multiple(() =>
        {
            Assert.That(english.Title, Is.EqualTo("Payment review resolved"));
            Assert.That(english.Body, Is.EqualTo("Payment order order-1 was resolved as ConfirmSucceeded."));
            Assert.That(vietnamese.Title, Is.EqualTo("Đã xử lý xem xét thanh toán"));
            Assert.That(vietnamese.Body, Is.EqualTo("Đơn thanh toán order-1 đã được xử lý: ConfirmSucceeded."));
        });
    }

    [Test]
    public void ToDetail_MapsPublicFieldsAndCheckoutAction()
    {
        var order = BuildOrder();
        var action = new PaymentCheckoutActionDto(
            "ServerLandingPage",
            "https://demo.example.com/api/payments/checkout/token",
            FixedNow.AddMinutes(5));

        var dto = PaymentMapper.ToDetail(order, action);
        var dtoWithoutAction = PaymentMapper.ToDetail(order);

        Assert.Multiple(() =>
        {
            Assert.That(dto.PaymentOrderId, Is.EqualTo(OrderId));
            Assert.That(dto.RoomId, Is.EqualTo(RoomId));
            Assert.That(dto.PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(dto.AmountVnd, Is.EqualTo(2_000_000));
            Assert.That(dto.Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(dto.Provider, Is.EqualTo(PaymentProvider.Mock));
            Assert.That(dto.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(dto.AttemptCount, Is.EqualTo(1));
            Assert.That(dto.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(dto.ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(15)));
            Assert.That(dto.SucceededAtUtc, Is.Null);
            Assert.That(dto.CancelledAtUtc, Is.Null);
            Assert.That(dto.ExpiredAtUtc, Is.Null);
            Assert.That(dto.FailedAtUtc, Is.Null);
            Assert.That(dto.ReviewReasonCode, Is.Null);
            Assert.That(dto.CheckoutAction, Is.EqualTo(action));
            Assert.That(dtoWithoutAction.CheckoutAction, Is.Null);
        });
    }

    [Test]
    public void ToSummary_MapsSummaryFields()
    {
        var dto = PaymentMapper.ToSummary(BuildOrder());

        Assert.Multiple(() =>
        {
            Assert.That(dto.PaymentOrderId, Is.EqualTo(OrderId));
            Assert.That(dto.RoomId, Is.EqualTo(RoomId));
            Assert.That(dto.PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(dto.AmountVnd, Is.EqualTo(2_000_000));
            Assert.That(dto.Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(dto.Provider, Is.EqualTo(PaymentProvider.Mock));
            Assert.That(dto.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(dto.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(dto.ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(15)));
            Assert.That(dto.SucceededAtUtc, Is.Null);
        });
    }

    [Test]
    public void ToAdminSummary_MapsAdminSummaryFields()
    {
        var dto = PaymentMapper.ToAdminSummary(BuildOrder());

        Assert.Multiple(() =>
        {
            Assert.That(dto.PaymentOrderId, Is.EqualTo(OrderId));
            Assert.That(dto.PayerUserId, Is.EqualTo("user-1"));
            Assert.That(dto.RoomId, Is.EqualTo(RoomId));
            Assert.That(dto.PurposeType, Is.EqualTo(PaymentPurposeType.RoomDeposit));
            Assert.That(dto.AmountVnd, Is.EqualTo(2_000_000));
            Assert.That(dto.Currency, Is.EqualTo(PaymentCurrency.VND));
            Assert.That(dto.Provider, Is.EqualTo(PaymentProvider.Mock));
            Assert.That(dto.Status, Is.EqualTo(PaymentOrderStatus.Created));
            Assert.That(dto.AttemptCount, Is.EqualTo(1));
            Assert.That(dto.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(dto.ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(15)));
            Assert.That(dto.SucceededAtUtc, Is.Null);
            Assert.That(dto.ReviewReasonCode, Is.Null);
        });
    }

    [Test]
    public void ToAdminDetail_MapsAttemptsWebhookEventsAndNullReviewFields()
    {
        var order = BuildOrder();
        var secondAttempt = order.CreateNextAttempt(
            "33333333333333333333333333333333",
            new string('e', 64),
            FixedNow.AddMinutes(5),
            FixedNow);
        var webhookEvent = PaymentWebhookEvent.CreateAccepted(
            id: "44444444444444444444444444444444",
            provider: PaymentProvider.Mock,
            providerEventKey: "evt-1",
            payloadSha256: new string('f', 64),
            paymentOrderId: order.Id,
            paymentAttemptId: secondAttempt.Id,
            processingStatus: PaymentWebhookProcessingStatus.Applied,
            providerNotificationType: "ORDER_PAID",
            providerOrderInvoiceNumber: secondAttempt.ProviderOrderRef,
            providerTransactionRef: "txn-1",
            providerOrderStatus: "CAPTURED",
            providerTransactionStatus: "APPROVED",
            reportedAmountRaw: "2000000",
            reportedCurrency: "VND",
            noteCode: null,
            receivedAtUtc: FixedNow,
            processedAtUtc: FixedNow);

        var dto = PaymentMapper.ToAdminDetail(order, [webhookEvent]);

        Assert.Multiple(() =>
        {
            Assert.That(dto.PaymentOrderId, Is.EqualTo(OrderId));
            Assert.That(dto.PayerUserId, Is.EqualTo("user-1"));
            Assert.That(dto.RoomId, Is.EqualTo(RoomId));
            Assert.That(dto.Status, Is.EqualTo(PaymentOrderStatus.Pending));
            Assert.That(dto.AttemptCount, Is.EqualTo(2));
            Assert.That(dto.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(dto.UpdatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(dto.ExpiresAtUtc, Is.EqualTo(FixedNow.AddMinutes(15)));
            Assert.That(dto.SucceededAtUtc, Is.Null);
            Assert.That(dto.CancelledAtUtc, Is.Null);
            Assert.That(dto.ExpiredAtUtc, Is.Null);
            Assert.That(dto.FailedAtUtc, Is.Null);
            Assert.That(dto.ReviewReasonCode, Is.Null);
            Assert.That(dto.ReviewedByUserId, Is.Null);
            Assert.That(dto.ReviewedAtUtc, Is.Null);
            Assert.That(dto.ReviewResolutionNote, Is.Null);
            Assert.That(dto.Attempts, Has.Count.EqualTo(2));
            Assert.That(dto.Attempts[0].Id, Is.EqualTo(FirstAttemptId));
            Assert.That(dto.Attempts[0].AttemptNumber, Is.EqualTo(1));
            Assert.That(dto.Attempts[0].ProviderOrderRef, Is.EqualTo("RTR-111111111111-A1"));
            Assert.That(dto.Attempts[0].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(dto.Attempts[1].Id, Is.EqualTo(secondAttempt.Id));
            Assert.That(dto.Attempts[1].AttemptNumber, Is.EqualTo(2));
            Assert.That(dto.Attempts[1].ProviderOrderRef, Is.EqualTo("RTR-111111111111-A2"));
            Assert.That(dto.Attempts[1].Status, Is.EqualTo(PaymentAttemptStatus.Initiated));

            Assert.That(dto.WebhookEvents, Has.Count.EqualTo(1));
            var mappedEvent = dto.WebhookEvents[0];
            Assert.That(mappedEvent.Id, Is.EqualTo("44444444444444444444444444444444"));
            Assert.That(mappedEvent.Provider, Is.EqualTo(PaymentProvider.Mock));
            Assert.That(mappedEvent.ProviderEventKey, Is.EqualTo("evt-1"));
            Assert.That(mappedEvent.PayloadSha256, Is.EqualTo(new string('f', 64)));
            Assert.That(mappedEvent.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(mappedEvent.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(mappedEvent.ProviderNotificationType, Is.EqualTo("ORDER_PAID"));
            Assert.That(mappedEvent.ProviderOrderInvoiceNumber, Is.EqualTo("RTR-111111111111-A2"));
            Assert.That(mappedEvent.ProviderTransactionRef, Is.EqualTo("txn-1"));
            Assert.That(mappedEvent.ProviderOrderStatus, Is.EqualTo("CAPTURED"));
            Assert.That(mappedEvent.ProviderTransactionStatus, Is.EqualTo("APPROVED"));
            Assert.That(mappedEvent.ReportedAmountRaw, Is.EqualTo("2000000"));
            Assert.That(mappedEvent.ReportedCurrency, Is.EqualTo("VND"));
            Assert.That(mappedEvent.NoteCode, Is.Null);
            Assert.That(mappedEvent.ReceivedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(mappedEvent.ProcessedAtUtc, Is.EqualTo(FixedNow));
        });
    }

    [Test]
    public async Task AddInTransactionAsync_PersistsNotification()
    {
        var notificationRepo = Substitute.For<INotificationRepository>();

        await PaymentNotificationDispatcher.AddInTransactionAsync(
            notificationRepo,
            recipientUserId: "user-1",
            type: NotificationType.DepositPaymentSucceeded,
            title: "Title",
            body: "Body",
            targetType: NotificationTargetType.PaymentOrder,
            targetId: "order-1",
            utcNow: FixedNow);

        await notificationRepo.Received(1).AddAsync(
            Arg.Is<Notification>(notification =>
                notification.Id.Length == 32 &&
                notification.UserId == "user-1" &&
                notification.Type == NotificationType.DepositPaymentSucceeded &&
                notification.Title == "Title" &&
                notification.Body == "Body" &&
                notification.TargetType == NotificationTargetType.PaymentOrder &&
                notification.TargetId == "order-1" &&
                !notification.IsRead &&
                notification.CreatedAtUtc == FixedNow),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AddInTransactionAsync_RepositoryThrows_PropagatesException()
    {
        var notificationRepo = Substitute.For<INotificationRepository>();
        notificationRepo.AddAsync(Arg.Any<Notification>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("write failed")));

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await PaymentNotificationDispatcher.AddInTransactionAsync(
                notificationRepo,
                "user-1",
                NotificationType.RoomDepositReceived,
                "Title",
                "Body",
                NotificationTargetType.PaymentOrder,
                "order-1",
                FixedNow));
    }

    [Test]
    public async Task DispatchPostCommitAsync_PersistsAndPushesRegisteredTokens()
    {
        var notificationRepo = Substitute.For<INotificationRepository>();
        var deviceRepo = Substitute.For<IDeviceRegistrationRepository>();
        var pushPort = Substitute.For<IPushNotificationPort>();
        deviceRepo.ListByUserIdAsync("user-1", Arg.Any<CancellationToken>())
            .Returns(new[] { BuildDevice("token-1"), BuildDevice("token-2") });
        pushPort.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(2, Array.Empty<string>(), HasTransientFailure: false));

        await PaymentNotificationDispatcher.DispatchPostCommitAsync(
            notificationRepo,
            deviceRepo,
            pushPort,
            "user-1",
            NotificationType.DepositPaymentSucceeded,
            "Title",
            "Body",
            NotificationTargetType.PaymentOrder,
            "order-1",
            FixedNow);

        await notificationRepo.Received(1).AddAsync(Arg.Any<Notification>(), Arg.Any<CancellationToken>());
        await pushPort.Received(1).SendAsync(
            Arg.Is<IReadOnlyList<string>>(tokens => tokens.SequenceEqual(new[] { "token-1", "token-2" })),
            Arg.Is<PushMessage>(message =>
                message.Title == "Title" &&
                message.Body == "Body" &&
                message.Type == NotificationType.DepositPaymentSucceeded &&
                message.TargetType == NotificationTargetType.PaymentOrder &&
                message.TargetId == "order-1"),
            Arg.Any<CancellationToken>());
        await deviceRepo.DidNotReceiveWithAnyArgs().DeleteByPushTokensAsync(default!, default);
    }

    [Test]
    public async Task DispatchPostCommitAsync_PushThrows_SwallowsFailureAndKeepsNotification()
    {
        var notificationRepo = Substitute.For<INotificationRepository>();
        var deviceRepo = Substitute.For<IDeviceRegistrationRepository>();
        var pushPort = Substitute.For<IPushNotificationPort>();
        deviceRepo.ListByUserIdAsync("user-1", Arg.Any<CancellationToken>())
            .Returns(new[] { BuildDevice("token-1") });
        pushPort.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PushSendResult>(new InvalidOperationException("push down")));

        await PaymentNotificationDispatcher.DispatchPostCommitAsync(
            notificationRepo,
            deviceRepo,
            pushPort,
            "user-1",
            NotificationType.DepositPaymentSucceeded,
            "Title",
            "Body",
            NotificationTargetType.PaymentOrder,
            "order-1",
            FixedNow);

        await notificationRepo.Received(1).AddAsync(Arg.Any<Notification>(), Arg.Any<CancellationToken>());
        await pushPort.Received(1).SendAsync(
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<PushMessage>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task DispatchPostCommitAsync_InsertThrows_SkipsPush()
    {
        var notificationRepo = Substitute.For<INotificationRepository>();
        var deviceRepo = Substitute.For<IDeviceRegistrationRepository>();
        var pushPort = Substitute.For<IPushNotificationPort>();
        notificationRepo.AddAsync(Arg.Any<Notification>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("insert failed")));

        await PaymentNotificationDispatcher.DispatchPostCommitAsync(
            notificationRepo,
            deviceRepo,
            pushPort,
            "user-1",
            NotificationType.DepositPaymentSucceeded,
            "Title",
            "Body",
            NotificationTargetType.PaymentOrder,
            "order-1",
            FixedNow);

        await pushPort.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
        await deviceRepo.DidNotReceiveWithAnyArgs().ListByUserIdAsync(default!, default);
    }

    [Test]
    public async Task DispatchPushOnlyAsync_SendsToRegisteredTokensAndDeletesInvalidTokens()
    {
        var deviceRepo = Substitute.For<IDeviceRegistrationRepository>();
        var pushPort = Substitute.For<IPushNotificationPort>();
        deviceRepo.ListByUserIdAsync("user-1", Arg.Any<CancellationToken>())
            .Returns(new[] { BuildDevice("token-1"), BuildDevice("token-2") });
        pushPort.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(1, new[] { "token-2" }, HasTransientFailure: false));

        await PaymentNotificationDispatcher.DispatchPushOnlyAsync(
            deviceRepo,
            pushPort,
            "user-1",
            NotificationType.RoomDepositReceived,
            "Title",
            "Body",
            NotificationTargetType.PaymentOrder,
            "order-1");

        await pushPort.Received(1).SendAsync(
            Arg.Is<IReadOnlyList<string>>(tokens => tokens.SequenceEqual(new[] { "token-1", "token-2" })),
            Arg.Any<PushMessage>(),
            Arg.Any<CancellationToken>());
        await deviceRepo.Received(1).DeleteByPushTokensAsync(
            Arg.Is<IReadOnlyCollection<string>>(tokens => tokens.SequenceEqual(new[] { "token-2" })),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task DispatchPushOnlyAsync_NoRegisteredDevices_DoesNotSend()
    {
        var deviceRepo = Substitute.For<IDeviceRegistrationRepository>();
        var pushPort = Substitute.For<IPushNotificationPort>();
        deviceRepo.ListByUserIdAsync("user-1", Arg.Any<CancellationToken>())
            .Returns(Array.Empty<DeviceRegistration>());

        await PaymentNotificationDispatcher.DispatchPushOnlyAsync(
            deviceRepo,
            pushPort,
            "user-1",
            NotificationType.RoomDepositReceived,
            "Title",
            "Body",
            NotificationTargetType.PaymentOrder,
            "order-1");

        await pushPort.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
    }

    [Test]
    public async Task DispatchPushOnlyAsync_PushThrows_SwallowsFailure()
    {
        var deviceRepo = Substitute.For<IDeviceRegistrationRepository>();
        var pushPort = Substitute.For<IPushNotificationPort>();
        deviceRepo.ListByUserIdAsync("user-1", Arg.Any<CancellationToken>())
            .Returns(new[] { BuildDevice("token-1") });
        pushPort.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PushSendResult>(new InvalidOperationException("push down")));

        await PaymentNotificationDispatcher.DispatchPushOnlyAsync(
            deviceRepo,
            pushPort,
            "user-1",
            NotificationType.RoomDepositReceived,
            "Title",
            "Body",
            NotificationTargetType.PaymentOrder,
            "order-1");

        await pushPort.Received(1).SendAsync(
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<PushMessage>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task DispatchPushOnlyAsync_RequestedCancellation_RethrowsOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var deviceRepo = Substitute.For<IDeviceRegistrationRepository>();
        var pushPort = Substitute.For<IPushNotificationPort>();
        deviceRepo.ListByUserIdAsync("user-1", Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<DeviceRegistration>>(
                new OperationCanceledException(cts.Token)));

        Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await PaymentNotificationDispatcher.DispatchPushOnlyAsync(
                deviceRepo,
                pushPort,
                "user-1",
                NotificationType.RoomDepositReceived,
                "Title",
                "Body",
                NotificationTargetType.PaymentOrder,
                "order-1",
                cts.Token));
    }

    private static User BuildUser(
        UserRole role,
        bool lockedByAdmin = false,
        string? adminLockReason = null,
        DateTime? lockoutEndUtc = null) =>
        User.Reconstitute(
            id: "user-1",
            email: "student@ictu.edu.vn",
            fullName: "Test User",
            passwordHash: "hash",
            role: role,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: null,
            studentCode: null,
            isVerified: true,
            failedLoginCount: 0,
            lockoutEndUtc: lockoutEndUtc,
            createdAtUtc: FixedNow,
            updatedAtUtc: FixedNow,
            isLockedByAdmin: lockedByAdmin,
            adminLockReason: adminLockReason,
            adminLockedAtUtc: lockedByAdmin ? FixedNow : null);

    private static PaymentOrder BuildOrder()
    {
        var launchTokenExpiresAtUtc = PaymentLaunchTokenService.ComputeLaunchTokenExpiry(
            FixedNow,
            FixedNow.AddMinutes(15));

        return PaymentOrder.CreateRoomDeposit(
            id: OrderId,
            payerUserId: "user-1",
            roomId: RoomId,
            amountVnd: 2_000_000,
            provider: PaymentProvider.Mock,
            idempotencyKey: "idem-key-1",
            requestFingerprint: new string('d', 64),
            firstAttemptId: FirstAttemptId,
            launchTokenHash: new string('c', 64),
            launchTokenExpiresAtUtc: launchTokenExpiresAtUtc,
            utcNow: FixedNow);
    }

    private static DeviceRegistration BuildDevice(string pushToken) =>
        DeviceRegistration.Create(Guid.NewGuid(), "user-1", pushToken, DevicePlatform.Android, FixedNow);

    private static string Sha256Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
