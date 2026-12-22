using System.Reflection;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public sealed class PaymentWebhookEventTests
{
    private const string EventId = "0123456789abcdef0123456789abcdef";
    private const string OrderId = "abcdef0123456789abcdef0123456789";
    private const string AttemptId = "00112233445566778899aabbccddeeff";
    private const string PayloadHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string ProviderEventKey = "evt-001";

    private static readonly DateTime ReceivedAt = new(2026, 12, 16, 9, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime ProcessedAt = ReceivedAt.AddSeconds(1);

    private static PaymentWebhookEvent CreateAcceptedSample(
        string id = EventId,
        PaymentProvider provider = PaymentProvider.SepayGateway,
        string? providerEventKey = ProviderEventKey,
        string payloadSha256 = PayloadHash,
        string? paymentOrderId = OrderId,
        string? paymentAttemptId = AttemptId,
        PaymentWebhookProcessingStatus processingStatus = PaymentWebhookProcessingStatus.Applied,
        string? providerNotificationType = "ORDER_PAID",
        string? providerOrderInvoiceNumber = "RTR-abcdef012345-A1",
        string? providerTransactionRef = "trx-001",
        string? providerOrderStatus = "PAID",
        string? providerTransactionStatus = "CAPTURED",
        string? reportedAmountRaw = "2500000",
        string? reportedCurrency = "VND",
        string? noteCode = null,
        DateTime? receivedAtUtc = null,
        DateTime? processedAtUtc = null) =>
        PaymentWebhookEvent.CreateAccepted(
            id,
            provider,
            providerEventKey,
            payloadSha256,
            paymentOrderId,
            paymentAttemptId,
            processingStatus,
            providerNotificationType,
            providerOrderInvoiceNumber,
            providerTransactionRef,
            providerOrderStatus,
            providerTransactionStatus,
            reportedAmountRaw,
            reportedCurrency,
            noteCode,
            receivedAtUtc ?? ReceivedAt,
            processedAtUtc);

    private static void AssertValidationFailed(Action action)
    {
        var exception = Assert.Throws<DomainValidationException>(() => action());
        Assert.That(exception!.ErrorCode, Is.EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public void CreateAccepted_ValidInputs_PopulatesNormalizedEvidence()
    {
        var entity = CreateAcceptedSample(processedAtUtc: ProcessedAt);

        Assert.Multiple(() =>
        {
            Assert.That(entity.Id, Is.EqualTo(EventId));
            Assert.That(entity.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(entity.ProviderEventKey, Is.EqualTo(ProviderEventKey));
            Assert.That(entity.PayloadSha256, Is.EqualTo(PayloadHash));
            Assert.That(entity.PaymentOrderId, Is.EqualTo(OrderId));
            Assert.That(entity.PaymentAttemptId, Is.EqualTo(AttemptId));
            Assert.That(entity.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(entity.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.Applied));
            Assert.That(entity.ProviderNotificationType, Is.EqualTo("ORDER_PAID"));
            Assert.That(entity.ProviderOrderInvoiceNumber, Is.EqualTo("RTR-abcdef012345-A1"));
            Assert.That(entity.ProviderTransactionRef, Is.EqualTo("trx-001"));
            Assert.That(entity.ProviderOrderStatus, Is.EqualTo("PAID"));
            Assert.That(entity.ProviderTransactionStatus, Is.EqualTo("CAPTURED"));
            Assert.That(entity.ReportedAmountRaw, Is.EqualTo("2500000"));
            Assert.That(entity.ReportedCurrency, Is.EqualTo("VND"));
            Assert.That(entity.NoteCode, Is.Null);
            Assert.That(entity.ReceivedAtUtc, Is.EqualTo(ReceivedAt));
            Assert.That(entity.ProcessedAtUtc, Is.EqualTo(ProcessedAt));
        });
    }

    [Test]
    public void CreateAccepted_UnmatchedOrderWithoutCorrelation_IsAllowed()
    {
        var entity = CreateAcceptedSample(
            paymentOrderId: null,
            paymentAttemptId: null,
            processingStatus: PaymentWebhookProcessingStatus.UnmatchedOrder,
            noteCode: "UnmatchedReference");

        Assert.Multiple(() =>
        {
            Assert.That(entity.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(entity.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.UnmatchedOrder));
            Assert.That(entity.PaymentOrderId, Is.Null);
            Assert.That(entity.PaymentAttemptId, Is.Null);
            Assert.That(entity.NoteCode, Is.EqualTo("UnmatchedReference"));
        });
    }

    [Test]
    public void CreateRejectedAuth_ValidInputs_SetsRejectedAuthWithoutEventKeyOrCorrelation()
    {
        var entity = PaymentWebhookEvent.CreateRejectedAuth(EventId, PaymentProvider.SepayGateway, PayloadHash, ReceivedAt);

        Assert.Multiple(() =>
        {
            Assert.That(entity.Id, Is.EqualTo(EventId));
            Assert.That(entity.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(entity.ProviderEventKey, Is.Null);
            Assert.That(entity.PayloadSha256, Is.EqualTo(PayloadHash));
            Assert.That(entity.PaymentOrderId, Is.Null);
            Assert.That(entity.PaymentAttemptId, Is.Null);
            Assert.That(entity.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Rejected));
            Assert.That(entity.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.RejectedAuth));
            Assert.That(entity.ProviderNotificationType, Is.Null);
            Assert.That(entity.ProviderOrderInvoiceNumber, Is.Null);
            Assert.That(entity.ProviderTransactionRef, Is.Null);
            Assert.That(entity.ProviderOrderStatus, Is.Null);
            Assert.That(entity.ProviderTransactionStatus, Is.Null);
            Assert.That(entity.ReportedAmountRaw, Is.Null);
            Assert.That(entity.ReportedCurrency, Is.Null);
            Assert.That(entity.NoteCode, Is.Null);
            Assert.That(entity.ReceivedAtUtc, Is.EqualTo(ReceivedAt));
            Assert.That(entity.ProcessedAtUtc, Is.Null);
        });
    }

    [Test]
    public void Rehydrate_ValidAcceptedEvent_RoundTripsAllColumns()
    {
        var entity = PaymentWebhookEvent.Rehydrate(
            EventId,
            PaymentProvider.Mock,
            ProviderEventKey,
            PayloadHash,
            OrderId,
            AttemptId,
            PaymentWebhookAuthenticationResult.Accepted,
            PaymentWebhookProcessingStatus.NeedsReview,
            "ORDER_PAID",
            "RTR-abcdef012345-A1",
            "trx-001",
            "PAID",
            "CAPTURED",
            "2500000",
            "VND",
            "AmountMismatch",
            ReceivedAt,
            ProcessedAt);

        Assert.Multiple(() =>
        {
            Assert.That(entity.Provider, Is.EqualTo(PaymentProvider.Mock));
            Assert.That(entity.ProviderEventKey, Is.EqualTo(ProviderEventKey));
            Assert.That(entity.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Accepted));
            Assert.That(entity.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.NeedsReview));
            Assert.That(entity.NoteCode, Is.EqualTo("AmountMismatch"));
            Assert.That(entity.ProcessedAtUtc, Is.EqualTo(ProcessedAt));
        });
    }

    [Test]
    public void Rehydrate_RejectedAuthWithNullEventKey_IsAllowed()
    {
        var entity = PaymentWebhookEvent.Rehydrate(
            EventId,
            PaymentProvider.SepayGateway,
            providerEventKey: null,
            PayloadHash,
            paymentOrderId: null,
            paymentAttemptId: null,
            PaymentWebhookAuthenticationResult.Rejected,
            PaymentWebhookProcessingStatus.RejectedAuth,
            providerNotificationType: null,
            providerOrderInvoiceNumber: null,
            providerTransactionRef: null,
            providerOrderStatus: null,
            providerTransactionStatus: null,
            reportedAmountRaw: null,
            reportedCurrency: null,
            noteCode: null,
            ReceivedAt,
            processedAtUtc: null);

        Assert.Multiple(() =>
        {
            Assert.That(entity.ProviderEventKey, Is.Null);
            Assert.That(entity.AuthenticationResult, Is.EqualTo(PaymentWebhookAuthenticationResult.Rejected));
            Assert.That(entity.ProcessingStatus, Is.EqualTo(PaymentWebhookProcessingStatus.RejectedAuth));
        });
    }

    [Test]
    public void Rehydrate_AcceptedWithNullEventKey_ThrowsValidationFailed()
    {
        AssertValidationFailed(() =>
            PaymentWebhookEvent.Rehydrate(
                EventId,
                PaymentProvider.SepayGateway,
                providerEventKey: null,
                PayloadHash,
                OrderId,
                AttemptId,
                PaymentWebhookAuthenticationResult.Accepted,
                PaymentWebhookProcessingStatus.Applied,
                "ORDER_PAID",
                "RTR-abcdef012345-A1",
                "trx-001",
                "PAID",
                "CAPTURED",
                "2500000",
                "VND",
                noteCode: null,
                ReceivedAt,
                ProcessedAt));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void CreateAccepted_MissingProviderEventKey_ThrowsValidationFailed(string? providerEventKey)
    {
        AssertValidationFailed(() => CreateAcceptedSample(providerEventKey: providerEventKey));
    }

    [Test]
    public void RejectedAuth_KeepsAppendOnlyZeroPiiFieldSet()
    {
        var entity = PaymentWebhookEvent.CreateRejectedAuth(EventId, PaymentProvider.SepayGateway, PayloadHash, ReceivedAt);
        var propertyNames = typeof(PaymentWebhookEvent)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .ToHashSet(StringComparer.Ordinal);
        var expectedPropertyNames = new HashSet<string>(StringComparer.Ordinal)
        {
            nameof(PaymentWebhookEvent.Id),
            nameof(PaymentWebhookEvent.Provider),
            nameof(PaymentWebhookEvent.ProviderEventKey),
            nameof(PaymentWebhookEvent.PayloadSha256),
            nameof(PaymentWebhookEvent.PaymentOrderId),
            nameof(PaymentWebhookEvent.PaymentAttemptId),
            nameof(PaymentWebhookEvent.AuthenticationResult),
            nameof(PaymentWebhookEvent.ProcessingStatus),
            nameof(PaymentWebhookEvent.ProviderNotificationType),
            nameof(PaymentWebhookEvent.ProviderOrderInvoiceNumber),
            nameof(PaymentWebhookEvent.ProviderTransactionRef),
            nameof(PaymentWebhookEvent.ProviderOrderStatus),
            nameof(PaymentWebhookEvent.ProviderTransactionStatus),
            nameof(PaymentWebhookEvent.ReportedAmountRaw),
            nameof(PaymentWebhookEvent.ReportedCurrency),
            nameof(PaymentWebhookEvent.NoteCode),
            nameof(PaymentWebhookEvent.ReceivedAtUtc),
            nameof(PaymentWebhookEvent.ProcessedAtUtc)
        };

        Assert.Multiple(() =>
        {
            Assert.That(propertyNames.SetEquals(expectedPropertyNames), Is.True,
                "PaymentWebhookEvent must expose only the normalized zero-PII evidence columns.");
            Assert.That(propertyNames.Contains("Version"), Is.False, "PaymentWebhookEvents is append-only and has no Version.");
            Assert.That(entity.ProviderEventKey, Is.Null);
            Assert.That(entity.PaymentOrderId, Is.Null);
            Assert.That(entity.PaymentAttemptId, Is.Null);
            Assert.That(entity.ReportedAmountRaw, Is.Null);
            Assert.That(entity.ReportedCurrency, Is.Null);
        });
    }

    [Test]
    public void Factories_InvalidPayloadSha256_ThrowValidationFailed()
    {
        string[] invalidHashes =
        [
            "",
            new string('a', 63),
            new string('a', 65),
            new string('A', 64),
            new string('g', 64)
        ];

        foreach (var invalidHash in invalidHashes)
        {
            AssertValidationFailed(() => CreateAcceptedSample(payloadSha256: invalidHash));
            AssertValidationFailed(() =>
                PaymentWebhookEvent.CreateRejectedAuth(EventId, PaymentProvider.SepayGateway, invalidHash, ReceivedAt));
            AssertValidationFailed(() => PaymentWebhookEvent.Rehydrate(
                EventId,
                PaymentProvider.SepayGateway,
                ProviderEventKey,
                invalidHash,
                OrderId,
                AttemptId,
                PaymentWebhookAuthenticationResult.Accepted,
                PaymentWebhookProcessingStatus.Received,
                providerNotificationType: null,
                providerOrderInvoiceNumber: null,
                providerTransactionRef: null,
                providerOrderStatus: null,
                providerTransactionStatus: null,
                reportedAmountRaw: null,
                reportedCurrency: null,
                noteCode: null,
                ReceivedAt,
                processedAtUtc: null));
        }

        AssertValidationFailed(() => CreateAcceptedSample(payloadSha256: null!));
        AssertValidationFailed(() => PaymentWebhookEvent.CreateRejectedAuth(EventId, PaymentProvider.SepayGateway, null!, ReceivedAt));
    }

    [Test]
    public void CreateAccepted_AttemptIdWithoutOrderId_ThrowsValidationFailed()
    {
        AssertValidationFailed(() => CreateAcceptedSample(paymentOrderId: null, paymentAttemptId: AttemptId));
    }

    [Test]
    public void Rehydrate_AttemptIdWithoutOrderId_ThrowsValidationFailed()
    {
        AssertValidationFailed(() =>
            PaymentWebhookEvent.Rehydrate(
                EventId,
                PaymentProvider.SepayGateway,
                ProviderEventKey,
                PayloadHash,
                paymentOrderId: null,
                AttemptId,
                PaymentWebhookAuthenticationResult.Accepted,
                PaymentWebhookProcessingStatus.Applied,
                providerNotificationType: null,
                providerOrderInvoiceNumber: null,
                providerTransactionRef: null,
                providerOrderStatus: null,
                providerTransactionStatus: null,
                reportedAmountRaw: null,
                reportedCurrency: null,
                noteCode: null,
                ReceivedAt,
                processedAtUtc: null));
    }

    [Test]
    public void Factories_InvalidIds_ThrowValidationFailed()
    {
        string[] invalidIds =
        [
            "",
            new string('a', 31),
            new string('a', 33),
            new string('A', 32),
            new string('g', 32)
        ];

        foreach (var invalidId in invalidIds)
        {
            AssertValidationFailed(() => CreateAcceptedSample(id: invalidId));
            AssertValidationFailed(() => CreateAcceptedSample(paymentOrderId: invalidId));
            AssertValidationFailed(() => CreateAcceptedSample(paymentAttemptId: invalidId));
            AssertValidationFailed(() => PaymentWebhookEvent.CreateRejectedAuth(invalidId, PaymentProvider.SepayGateway, PayloadHash, ReceivedAt));
        }

        AssertValidationFailed(() => CreateAcceptedSample(id: null!));
        AssertValidationFailed(() => CreateAcceptedSample(paymentOrderId: " "));
        AssertValidationFailed(() => CreateAcceptedSample(paymentAttemptId: " "));
    }

    [Test]
    public void Factories_UndefinedEnums_ThrowValidationFailed()
    {
        AssertValidationFailed(() => CreateAcceptedSample(provider: (PaymentProvider)99));
        AssertValidationFailed(() => CreateAcceptedSample(processingStatus: (PaymentWebhookProcessingStatus)99));
        AssertValidationFailed(() =>
            PaymentWebhookEvent.CreateRejectedAuth(EventId, (PaymentProvider)99, PayloadHash, ReceivedAt));

        AssertValidationFailed(() =>
            PaymentWebhookEvent.Rehydrate(
                EventId,
                PaymentProvider.SepayGateway,
                ProviderEventKey,
                PayloadHash,
                OrderId,
                AttemptId,
                (PaymentWebhookAuthenticationResult)99,
                PaymentWebhookProcessingStatus.Applied,
                providerNotificationType: null,
                providerOrderInvoiceNumber: null,
                providerTransactionRef: null,
                providerOrderStatus: null,
                providerTransactionStatus: null,
                reportedAmountRaw: null,
                reportedCurrency: null,
                noteCode: null,
                ReceivedAt,
                processedAtUtc: null));

        AssertValidationFailed(() =>
            PaymentWebhookEvent.Rehydrate(
                EventId,
                PaymentProvider.SepayGateway,
                ProviderEventKey,
                PayloadHash,
                OrderId,
                AttemptId,
                PaymentWebhookAuthenticationResult.Accepted,
                (PaymentWebhookProcessingStatus)99,
                providerNotificationType: null,
                providerOrderInvoiceNumber: null,
                providerTransactionRef: null,
                providerOrderStatus: null,
                providerTransactionStatus: null,
                reportedAmountRaw: null,
                reportedCurrency: null,
                noteCode: null,
                ReceivedAt,
                processedAtUtc: null));
    }

    [Test]
    public void Factories_NormalizeOptionalFieldsAndTimestampsToUtc()
    {
        var unspecifiedReceived = new DateTime(2026, 12, 16, 9, 30, 0, DateTimeKind.Unspecified);
        var unspecifiedProcessed = new DateTime(2026, 12, 16, 9, 30, 5, DateTimeKind.Unspecified);
        var entity = CreateAcceptedSample(
            providerEventKey: "  evt-trimmed  ",
            providerNotificationType: " ORDER_PAID ",
            providerTransactionStatus: "   ",
            noteCode: "  ",
            receivedAtUtc: unspecifiedReceived,
            processedAtUtc: unspecifiedProcessed);

        Assert.Multiple(() =>
        {
            Assert.That(entity.ProviderEventKey, Is.EqualTo("evt-trimmed"));
            Assert.That(entity.ProviderNotificationType, Is.EqualTo("ORDER_PAID"));
            Assert.That(entity.ProviderTransactionStatus, Is.Null);
            Assert.That(entity.NoteCode, Is.Null);
            Assert.That(entity.ReceivedAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedReceived, DateTimeKind.Utc)));
            Assert.That(entity.ReceivedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(entity.ProcessedAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedProcessed, DateTimeKind.Utc)));
            Assert.That(entity.ProcessedAtUtc!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
        });
    }
}
