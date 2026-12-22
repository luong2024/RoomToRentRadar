using Newtonsoft.Json;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

/// <summary>
/// Multi-kind Cosmos DB document stored in the DepositTransactions container (/partitionKey).
/// Supports atomic single-partition transactional batches for transaction state, room capacity slots,
/// webhook deduplication receipts, idempotency records, and lookup indexes.
/// </summary>
public sealed class DepositTransactionDocument
{
    public const string TransactionKind = "transaction";
    public const string IdempotencyKind = "idempotency";
    public const string RoomCapacityKind = "roomCapacity";
    public const string WebhookReceiptKind = "webhookReceipt";
    public const string CodeIndexKind = "codeIndex";
    public const string IdIndexKind = "idIndex";
    public const string NotificationKind = "settlementNotification";

    [JsonProperty("recipientId", NullValueHandling = NullValueHandling.Ignore)]
    public Guid? RecipientId { get; set; }

    [JsonProperty("notificationOrder", NullValueHandling = NullValueHandling.Ignore)]
    public string? NotificationOrder { get; set; }

    [JsonProperty("id")]
    public string Id { get; set; } = string.Empty;

    [JsonProperty("partitionKey")]
    public string PartitionKey { get; set; } = string.Empty;

    [JsonProperty("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonProperty("_etag", NullValueHandling = NullValueHandling.Ignore)]
    public string? ETag { get; set; }

    // Transaction fields
    [JsonProperty("transactionId", NullValueHandling = NullValueHandling.Ignore)]
    public Guid? TransactionId { get; set; }

    [JsonProperty("transactionCode", NullValueHandling = NullValueHandling.Ignore)]
    public string? TransactionCode { get; set; }

    [JsonProperty("studentId", NullValueHandling = NullValueHandling.Ignore)]
    public Guid? StudentId { get; set; }

    [JsonProperty("landlordId", NullValueHandling = NullValueHandling.Ignore)]
    public Guid? LandlordId { get; set; }

    [JsonProperty("roomId", NullValueHandling = NullValueHandling.Ignore)]
    public string? RoomId { get; set; }

    [JsonProperty("roomTitleSnapshot", NullValueHandling = NullValueHandling.Ignore)]
    public string? RoomTitleSnapshot { get; set; }

    [JsonProperty("depositAmount", NullValueHandling = NullValueHandling.Ignore)]
    public decimal? DepositAmount { get; set; }

    [JsonProperty("currency", NullValueHandling = NullValueHandling.Ignore)]
    public string? Currency { get; set; }

    [JsonProperty("provider", NullValueHandling = NullValueHandling.Ignore)]
    public string? Provider { get; set; }

    [JsonProperty("environment", NullValueHandling = NullValueHandling.Ignore)]
    public string? Environment { get; set; }

    [JsonProperty("providerOrderId", NullValueHandling = NullValueHandling.Ignore)]
    public string? ProviderOrderId { get; set; }

    [JsonProperty("providerTransactionId", NullValueHandling = NullValueHandling.Ignore)]
    public string? ProviderTransactionId { get; set; }

    [JsonProperty("providerPayUrl", NullValueHandling = NullValueHandling.Ignore)]
    public string? ProviderPayUrl { get; set; }

    [JsonProperty("paymentQrPayload", NullValueHandling = NullValueHandling.Ignore)]
    public string? PaymentQrPayload { get; set; }

    [JsonProperty("providerResponseCode", NullValueHandling = NullValueHandling.Ignore)]
    public string? ProviderResponseCode { get; set; }

    [JsonProperty("providerResponseMessage", NullValueHandling = NullValueHandling.Ignore)]
    public string? ProviderResponseMessage { get; set; }

    [JsonProperty("status", NullValueHandling = NullValueHandling.Ignore)]
    public int? Status { get; set; }

    [JsonProperty("failureCode", NullValueHandling = NullValueHandling.Ignore)]
    public string? FailureCode { get; set; }

    [JsonProperty("failureReason", NullValueHandling = NullValueHandling.Ignore)]
    public string? FailureReason { get; set; }

    [JsonProperty("manualReviewReason", NullValueHandling = NullValueHandling.Ignore)]
    public string? ManualReviewReason { get; set; }

    [JsonProperty("idempotencyKeyHash", NullValueHandling = NullValueHandling.Ignore)]
    public string? IdempotencyKeyHash { get; set; }

    [JsonProperty("createdAtUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? CreatedAtUtc { get; set; }

    [JsonProperty("updatedAtUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? UpdatedAtUtc { get; set; }

    [JsonProperty("expiresAtUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? ExpiresAtUtc { get; set; }

    [JsonProperty("paidAtUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? PaidAtUtc { get; set; }

    [JsonProperty("lastReconciledAtUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? LastReconciledAtUtc { get; set; }

    [JsonProperty("nextReconcileAtUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? NextReconcileAtUtc { get; set; }

    [JsonProperty("cancellationReconcileUntilUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? CancellationReconcileUntilUtc { get; set; }

    [JsonProperty("reconciliationAttempts", NullValueHandling = NullValueHandling.Ignore)]
    public int? ReconciliationAttempts { get; set; }

    // Idempotency fields
    [JsonProperty("requestFingerprint", NullValueHandling = NullValueHandling.Ignore)]
    public string? RequestFingerprint { get; set; }

    [JsonProperty("isCommitted", NullValueHandling = NullValueHandling.Ignore)]
    public bool? IsCommitted { get; set; }

    [JsonProperty("isGatewayAuthorized", NullValueHandling = NullValueHandling.Ignore)]
    public bool? IsGatewayAuthorized { get; set; }

    [JsonProperty("isAbandoned", NullValueHandling = NullValueHandling.Ignore)]
    public bool? IsAbandoned { get; set; }

    [JsonProperty("leaseExpiresAtUtcTicks", NullValueHandling = NullValueHandling.Ignore)]
    public long? LeaseExpiresAtUtcTicks { get; set; }

    [JsonProperty("leaseVersion", NullValueHandling = NullValueHandling.Ignore)]
    public long? LeaseVersion { get; set; }

    // Room capacity fields (transactionId(N) -> studentId(N))
    [JsonProperty("activeSlots", NullValueHandling = NullValueHandling.Ignore)]
    public Dictionary<string, string>? ActiveSlots { get; set; }

    [JsonProperty("succeededTransactionIds", NullValueHandling = NullValueHandling.Ignore)]
    public List<string>? SucceededTransactionIds { get; set; }

    // Webhook receipt fields
    [JsonProperty("eventKey", NullValueHandling = NullValueHandling.Ignore)]
    public string? EventKey { get; set; }

    [JsonProperty("processedAtUtc", NullValueHandling = NullValueHandling.Ignore)]
    public DateTimeOffset? ProcessedAtUtc { get; set; }

    public static string RoomPartitionKey(string roomId) => $"room:{roomId.Trim()}";
    public static string IdempotencyPartitionKey(Guid studentId) => $"idem:{studentId:N}";
    public static string CodeIndexPartitionKey(string transactionCode) => $"code:{transactionCode.Trim()}";
    public static string IdIndexPartitionKey(Guid transactionId) => $"id:{transactionId:N}";

    public static string TransactionDocumentId(Guid transactionId) => $"tx:{transactionId:N}";
    public static string IdempotencyDocumentId(string idempotencyKeyHash) => $"idem:{idempotencyKeyHash}";
    public static string RoomCapacityDocumentId(string roomId) => $"cap:{roomId.Trim()}";
    public static string WebhookReceiptDocumentId(string provider, string eventKeyHash) => $"wh:{provider.Trim().ToLowerInvariant()}:{eventKeyHash}";
    public static string CodeIndexDocumentId(string transactionCode) => $"code:{transactionCode.Trim()}";
    public static string IdIndexDocumentId(Guid transactionId) => $"id:{transactionId:N}";

    public static DepositTransactionDocument FromDomain(DepositTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        return new DepositTransactionDocument
        {
            Id = TransactionDocumentId(transaction.Id),
            PartitionKey = RoomPartitionKey(transaction.RoomId),
            Kind = TransactionKind,
            ETag = transaction.ConcurrencyToken,
            TransactionId = transaction.Id,
            TransactionCode = transaction.TransactionCode,
            StudentId = transaction.StudentId,
            LandlordId = transaction.LandlordId,
            RoomId = transaction.RoomId,
            RoomTitleSnapshot = transaction.RoomTitleSnapshot,
            DepositAmount = transaction.DepositAmount.Amount,
            Currency = transaction.DepositAmount.Currency,
            Provider = transaction.Provider,
            Environment = transaction.Environment,
            ProviderOrderId = transaction.ProviderOrderId,
            ProviderTransactionId = transaction.ProviderTransactionId,
            ProviderPayUrl = transaction.ProviderPayUrl,
            PaymentQrPayload = transaction.PaymentQrPayload,
            ProviderResponseCode = transaction.ProviderResponseCode,
            ProviderResponseMessage = transaction.ProviderResponseMessage,
            Status = (int)transaction.Status,
            FailureCode = transaction.FailureCode,
            FailureReason = transaction.FailureReason,
            ManualReviewReason = transaction.ManualReviewReason,
            IdempotencyKeyHash = transaction.IdempotencyKeyHash,
            CreatedAtUtc = transaction.CreatedAtUtc,
            UpdatedAtUtc = transaction.UpdatedAtUtc,
            ExpiresAtUtc = transaction.ExpiresAtUtc,
            PaidAtUtc = transaction.PaidAtUtc,
            LastReconciledAtUtc = transaction.LastReconciledAtUtc,
            NextReconcileAtUtc = transaction.NextReconcileAtUtc,
            CancellationReconcileUntilUtc = transaction.CancellationReconcileUntilUtc,
            ReconciliationAttempts = transaction.ReconciliationAttempts
        };
    }

    public DepositTransaction ToDomain()
    {
        if (Kind != TransactionKind || !TransactionId.HasValue || !StudentId.HasValue || !LandlordId.HasValue ||
            !DepositAmount.HasValue || !Status.HasValue || !CreatedAtUtc.HasValue || !UpdatedAtUtc.HasValue || !ExpiresAtUtc.HasValue)
        {
            throw new InvalidOperationException($"Cosmos document '{Id}' is not a valid deposit transaction record.");
        }

        return DepositTransaction.Rehydrate(
            id: TransactionId.Value,
            transactionCode: TransactionCode ?? string.Empty,
            studentId: StudentId.Value,
            landlordId: LandlordId.Value,
            roomId: RoomId ?? string.Empty,
            roomTitleSnapshot: RoomTitleSnapshot ?? string.Empty,
            depositAmount: DepositAmount.Value,
            currency: Currency ?? DepositTransaction.DefaultCurrency,
            provider: Provider ?? string.Empty,
            environment: Environment ?? string.Empty,
            providerOrderId: ProviderOrderId ?? TransactionCode ?? string.Empty,
            providerTransactionId: ProviderTransactionId,
            providerPayUrl: ProviderPayUrl,
            providerResponseCode: ProviderResponseCode,
            providerResponseMessage: ProviderResponseMessage,
            status: (DepositTransactionStatus)Status.Value,
            failureCode: FailureCode,
            failureReason: FailureReason,
            manualReviewReason: ManualReviewReason,
            idempotencyKeyHash: IdempotencyKeyHash,
            createdAtUtc: CreatedAtUtc.Value,
            updatedAtUtc: UpdatedAtUtc.Value,
            expiresAtUtc: ExpiresAtUtc.Value,
            paidAtUtc: PaidAtUtc,
            lastReconciledAtUtc: LastReconciledAtUtc,
            reconciliationAttempts: ReconciliationAttempts ?? 0,
            concurrencyToken: ETag,
            nextReconcileAtUtc: NextReconcileAtUtc,
            paymentQrPayload: PaymentQrPayload,
            cancellationReconcileUntilUtc: CancellationReconcileUntilUtc);
    }
}
