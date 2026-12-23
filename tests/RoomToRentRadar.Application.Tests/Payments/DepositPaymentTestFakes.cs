using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.Tests.Payments;

internal sealed class MutableTestTimeProvider(DateTimeOffset initial) : TimeProvider
{
    public DateTimeOffset CurrentUtc { get; set; } = initial;
    public override DateTimeOffset GetUtcNow() => CurrentUtc;
}

internal sealed class FakeRoomReader : IRoomReader
{
    public Dictionary<string, Room> Rooms { get; } = new(StringComparer.Ordinal);
    public Func<string, Task>? OnBeforeGetAsync { get; set; }

    public async Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        if (OnBeforeGetAsync is not null)
        {
            await OnBeforeGetAsync(id);
        }

        return Rooms.TryGetValue(id, out var room) ? room : null;
    }
}

internal sealed class FakeDepositTransactionRepository(
    TimeProvider clock, DepositCancellationReconciliationPolicy? cancellationPolicy = null) : IDepositTransactionRepository
{
    private readonly object _sync = new();
    private readonly Dictionary<string, DepositIdempotencyRecord> _idempotency = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, DepositTransaction> _transactions = [];
    private readonly Dictionary<string, Dictionary<string, Guid>> _activeRoomSlots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<Guid>> _succeededRoomSlots = new(StringComparer.Ordinal);
    private readonly List<(Guid Recipient, DepositSettlementNotification Notice)> _notifications = [];
    private readonly HashSet<string> _webhookEvents = new(StringComparer.Ordinal);

    public Func<DepositTransaction, Task>? OnBeforeCreateInitiatingAsync { get; set; }
    public Func<DepositIdempotencyRecord, Task>? OnBeforeTryCommitAsync { get; set; }
    public int TransactionCount
    {
        get
        {
            lock (_sync)
            {
                return _transactions.Count;
            }
        }
    }

    public Task<DepositIdempotencyReserveResult> ReserveIdempotencyAsync(
        Guid studentId,
        string idempotencyKeyHash,
        string requestFingerprint,
        Guid candidateTransactionId,
        string candidateTransactionCode,
        string roomId,
        DateTimeOffset leaseExpiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var key = $"{studentId:N}:{idempotencyKeyHash}";
            var now = clock.GetUtcNow();
            var txIdToUse = candidateTransactionId;
            var txCodeToUse = candidateTransactionCode;
            var leaseVersion = 1L;

            if (_idempotency.TryGetValue(key, out var existing))
            {
                if (!string.Equals(existing.RequestFingerprint, requestFingerprint, StringComparison.Ordinal))
                {
                    return Task.FromResult(new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.FingerprintMismatch, existing));
                }

                if (existing.IsCommitted || existing.IsGatewayAuthorized)
                {
                    return Task.FromResult(new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.ReplayExisting, existing));
                }

                if (_transactions.TryGetValue(existing.TransactionId, out var existingTx) &&
                    existingTx.Status != DepositTransactionStatus.Initiating)
                {
                    var committed = existing with
                    {
                        IsCommitted = true,
                        IsGatewayAuthorized = true,
                        IsAbandoned = false,
                        ConcurrencyToken = Guid.NewGuid().ToString("N")
                    };
                    _idempotency[key] = committed;
                    return Task.FromResult(new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.ReplayExisting, committed));
                }

                if (!existing.IsAbandoned && existing.LeaseExpiresAtUtc > now)
                {
                    return Task.FromResult(new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.InProgress, existing));
                }

                // Preserve existing transaction identity and bump fencing version on lease takeover.
                if (existing.TransactionId != Guid.Empty)
                {
                    txIdToUse = existing.TransactionId;
                }

                if (!string.IsNullOrWhiteSpace(existing.TransactionCode))
                {
                    txCodeToUse = existing.TransactionCode;
                }

                leaseVersion = existing.LeaseVersion + 1L;
            }

            var created = new DepositIdempotencyRecord(
                studentId,
                idempotencyKeyHash,
                requestFingerprint,
                txIdToUse,
                txCodeToUse,
                roomId,
                false,
                false,
                leaseExpiresAtUtc,
                Guid.NewGuid().ToString("N"),
                leaseVersion,
                IsGatewayAuthorized: false);
            _idempotency[key] = created;
            return Task.FromResult(new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.Reserved, created));
        }
    }

    public Task<bool> IsIdempotencyLeaseActiveAsync(DepositIdempotencyRecord record, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var key = $"{record.StudentId:N}:{record.IdempotencyKeyHash}";
            if (!_idempotency.TryGetValue(key, out var existing))
            {
                return Task.FromResult(false);
            }

            var active = !existing.IsCommitted &&
                         !existing.IsGatewayAuthorized &&
                         !existing.IsAbandoned &&
                         existing.TransactionId == record.TransactionId &&
                         existing.LeaseVersion == record.LeaseVersion &&
                         string.Equals(existing.ConcurrencyToken, record.ConcurrencyToken, StringComparison.Ordinal) &&
                         existing.LeaseExpiresAtUtc > clock.GetUtcNow();
            return Task.FromResult(active);
        }
    }

    public async Task<DepositIdempotencyCommitOutcome> TryCommitIdempotencyAsync(
        DepositIdempotencyRecord record,
        CancellationToken cancellationToken = default)
    {
        if (OnBeforeTryCommitAsync is not null)
        {
            await OnBeforeTryCommitAsync(record);
        }

        lock (_sync)
        {
            var key = $"{record.StudentId:N}:{record.IdempotencyKeyHash}";
            if (!_idempotency.TryGetValue(key, out var existing) ||
                existing.IsCommitted ||
                existing.IsGatewayAuthorized ||
                existing.IsAbandoned ||
                existing.TransactionId != record.TransactionId ||
                existing.LeaseVersion != record.LeaseVersion ||
                !string.Equals(existing.ConcurrencyToken, record.ConcurrencyToken, StringComparison.Ordinal))
            {
                return DepositIdempotencyCommitOutcome.LeaseLost;
            }

            _idempotency[key] = existing with
            {
                IsCommitted = true,
                IsGatewayAuthorized = true,
                IsAbandoned = false,
                ConcurrencyToken = Guid.NewGuid().ToString("N")
            };
            return DepositIdempotencyCommitOutcome.Committed;
        }
    }

    public Task AbandonIdempotencyAsync(DepositIdempotencyRecord record, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var key = $"{record.StudentId:N}:{record.IdempotencyKeyHash}";
            if (_idempotency.TryGetValue(key, out var existing) &&
                !existing.IsCommitted &&
                !existing.IsGatewayAuthorized &&
                existing.TransactionId == record.TransactionId &&
                existing.LeaseVersion == record.LeaseVersion &&
                string.Equals(existing.ConcurrencyToken, record.ConcurrencyToken, StringComparison.Ordinal))
            {
                _idempotency[key] = existing with
                {
                    IsAbandoned = true,
                    ConcurrencyToken = Guid.NewGuid().ToString("N")
                };
            }
        }

        return Task.CompletedTask;
    }

    public async Task<DepositRoomReservationResult> CreateInitiatingWithRoomCapacityAsync(
        DepositTransaction transaction,
        int effectiveRoomCapacity,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        if (OnBeforeCreateInitiatingAsync is not null)
        {
            await OnBeforeCreateInitiatingAsync(transaction);
        }

        lock (_sync)
        {
            if (_transactions.TryGetValue(transaction.Id, out var dup))
            {
                return new DepositRoomReservationResult(DepositRoomReservationOutcome.DuplicateTransaction, Clone(dup));
            }

            if (!_activeRoomSlots.TryGetValue(transaction.RoomId, out var active))
            {
                active = new Dictionary<string, Guid>(StringComparer.Ordinal);
                _activeRoomSlots[transaction.RoomId] = active;
            }

            if (!_succeededRoomSlots.TryGetValue(transaction.RoomId, out var succeeded))
            {
                succeeded = [];
                _succeededRoomSlots[transaction.RoomId] = succeeded;
            }

            if (active.Values.Contains(transaction.StudentId))
            {
                return new DepositRoomReservationResult(DepositRoomReservationOutcome.StudentAlreadyHasActiveDeposit, null);
            }

            if (active.Count + succeeded.Count >= effectiveRoomCapacity)
            {
                return new DepositRoomReservationResult(DepositRoomReservationOutcome.RoomCapacityReached, null);
            }

            var stored = Clone(transaction);
            stored.SetConcurrencyToken(Guid.NewGuid().ToString("N"));
            _transactions[stored.Id] = stored;
            active[stored.Id.ToString("N")] = stored.StudentId;
            return new DepositRoomReservationResult(DepositRoomReservationOutcome.Reserved, Clone(stored));
        }
    }

    public Task<DepositTransaction?> GetByIdAsync(Guid transactionId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(_transactions.TryGetValue(transactionId, out var tx) ? Clone(tx) : null);
        }
    }

    public Task<DepositTransaction?> GetByTransactionCodeAsync(string transactionCode, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var tx = _transactions.Values.FirstOrDefault(t => string.Equals(t.TransactionCode, transactionCode, StringComparison.Ordinal));
            return Task.FromResult(tx is null ? null : Clone(tx));
        }
    }

    public Task<IReadOnlyList<DepositSettlementNotification>> ListNotificationsAsync(
        Guid recipientId, int limit, string? before, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult<IReadOnlyList<DepositSettlementNotification>>(_notifications
                .Where(n => n.Recipient == recipientId && (before is null || string.CompareOrdinal(n.Notice.OrderKey, before) < 0))
                .Select(n => n.Notice).OrderByDescending(n => n.OrderKey, StringComparer.Ordinal)
                .Take(limit).ToArray());
        }
    }

    private void RecordSettlement(DepositTransaction transaction)
    {
        if (transaction.HasNewSettlement)
        {
            var notice = new DepositSettlementNotification(transaction.Id, transaction.TransactionCode,
                transaction.RoomTitleSnapshot, transaction.Status, transaction.UpdatedAtUtc);
            _notifications.Add((transaction.StudentId, notice));
            _notifications.Add((transaction.LandlordId, notice));
        }
    }

    public Task<IReadOnlyList<DepositTransaction>> ListStudentHistoryAsync(
        Guid studentId, int limit, DepositHistoryCursor? before, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            IReadOnlyList<DepositTransaction> history = _transactions.Values
                .Where(transaction => transaction.StudentId == studentId &&
                    (before is null || transaction.CreatedAtUtc < before.CreatedAtUtc ||
                     (transaction.CreatedAtUtc == before.CreatedAtUtc && transaction.Id.CompareTo(before.TransactionId) > 0)))
                .OrderByDescending(transaction => transaction.CreatedAtUtc)
                .ThenBy(transaction => transaction.Id)
                .Take(limit)
                .Select(Clone)
                .ToArray();
            return Task.FromResult(history);
        }
    }

    public Task<DepositTransaction?> GetActiveForStudentAndRoomAsync(
        Guid studentId, string roomId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var transaction = _transactions.Values.SingleOrDefault(transaction =>
                transaction.StudentId == studentId && transaction.RoomId == roomId && transaction.IsActiveInFlight);
            return Task.FromResult(transaction is null ? null : Clone(transaction));
        }
    }

    public Task<bool> TryUpdateTransactionAsync(DepositTransaction transaction, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_transactions.TryGetValue(transaction.Id, out var current))
            {
                return Task.FromResult(false);
            }

            if (transaction.ConcurrencyToken is not null &&
                !string.Equals(current.ConcurrencyToken, transaction.ConcurrencyToken, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            RecordSettlement(transaction);
            var stored = Clone(transaction);
            var newEtag = Guid.NewGuid().ToString("N");
            stored.SetConcurrencyToken(newEtag);
            transaction.SetConcurrencyToken(newEtag);
            _transactions[stored.Id] = stored;
            SyncCapacity(stored);
            return Task.FromResult(true);
        }
    }

    public Task<DepositWebhookApplyResult> TryApplyWebhookAndUpdateAsync(
        DepositTransaction transaction,
        DepositWebhookRecord webhookRecord,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var eventId = $"{transaction.RoomId}|{webhookRecord.Provider}|{webhookRecord.EventKey}";
            if (_webhookEvents.Contains(eventId))
            {
                var latest = _transactions.TryGetValue(transaction.Id, out var cur) ? Clone(cur) : null;
                return Task.FromResult(new DepositWebhookApplyResult(DepositWebhookApplyOutcome.DuplicateEvent, latest));
            }

            if (!_transactions.TryGetValue(transaction.Id, out var current) ||
                (transaction.ConcurrencyToken is not null &&
                 !string.Equals(current.ConcurrencyToken, transaction.ConcurrencyToken, StringComparison.Ordinal)))
            {
                return Task.FromResult(new DepositWebhookApplyResult(DepositWebhookApplyOutcome.ConcurrencyConflict, null));
            }

            _webhookEvents.Add(eventId);
            RecordSettlement(transaction);
            var stored = Clone(transaction);
            var newEtag = Guid.NewGuid().ToString("N");
            stored.SetConcurrencyToken(newEtag);
            _transactions[stored.Id] = stored;
            SyncCapacity(stored);
            return Task.FromResult(new DepositWebhookApplyResult(DepositWebhookApplyOutcome.Applied, Clone(stored)));
        }
    }

    public Task<bool> HasProcessedWebhookEventAsync(string roomId, string provider, string eventKey, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(_webhookEvents.Contains($"{roomId}|{provider}|{eventKey}"));
        }
    }

    public Task<IReadOnlyList<DepositTransaction>> ListPendingForReconciliationAsync(
        DateTimeOffset staleBeforeUtc,
        int maxCount,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            var nowUtc = clock.GetUtcNow().ToUniversalTime();
            var matches = _transactions.Values
                .Where(t =>
                    (t.IsActiveInFlight || (t.IsCancelledByStudent &&
                     t.GetCancellationReconcileDeadline((cancellationPolicy ?? DepositCancellationReconciliationPolicy.Default).Window) > nowUtc)) &&
                    t.UpdatedAtUtc <= staleBeforeUtc.ToUniversalTime() &&
                    (!t.NextReconcileAtUtc.HasValue || t.NextReconcileAtUtc.Value <= nowUtc))
                .OrderBy(t => t.UpdatedAtUtc)
                .Take(maxCount)
                .Select(Clone)
                .ToArray();
            return Task.FromResult<IReadOnlyList<DepositTransaction>>(matches);
        }
    }

    private void SyncCapacity(DepositTransaction tx)
    {
        if (!_activeRoomSlots.TryGetValue(tx.RoomId, out var active))
        {
            return;
        }

        var key = tx.Id.ToString("N");
        if (tx.Status == DepositTransactionStatus.Succeeded)
        {
            active.Remove(key);
            if (!_succeededRoomSlots.TryGetValue(tx.RoomId, out var succeeded))
            {
                succeeded = [];
                _succeededRoomSlots[tx.RoomId] = succeeded;
            }

            succeeded.Add(tx.Id);
        }
        else if (tx.Status is DepositTransactionStatus.Failed or DepositTransactionStatus.Expired or DepositTransactionStatus.RequiresManualReview)
        {
            active.Remove(key);
        }
    }

    private static DepositTransaction Clone(DepositTransaction tx) =>
        DepositTransaction.Rehydrate(
            tx.Id,
            tx.TransactionCode,
            tx.StudentId,
            tx.LandlordId,
            tx.RoomId,
            tx.RoomTitleSnapshot,
            tx.DepositAmount.Amount,
            tx.DepositAmount.Currency,
            tx.Provider,
            tx.Environment,
            tx.ProviderOrderId,
            tx.ProviderTransactionId,
            tx.ProviderPayUrl,
            tx.ProviderResponseCode,
            tx.ProviderResponseMessage,
            tx.Status,
            tx.FailureCode,
            tx.FailureReason,
            tx.ManualReviewReason,
            tx.IdempotencyKeyHash,
            tx.CreatedAtUtc,
            tx.UpdatedAtUtc,
            tx.ExpiresAtUtc,
            tx.PaidAtUtc,
            tx.LastReconciledAtUtc,
            tx.ReconciliationAttempts,
            tx.ConcurrencyToken,
            tx.NextReconcileAtUtc,
            paymentQrPayload: tx.PaymentQrPayload,
            cancellationReconcileUntilUtc: tx.CancellationReconcileUntilUtc);
}

internal sealed class StubDepositPaymentGateway : IDepositPaymentGateway
{
    public bool IsEnabled { get; set; } = true;
    public string ProviderName => "MoMo";
    public string Environment => DepositTransaction.SandboxEnvironment;
    public decimal MinAmountVnd => 1_000m;
    public decimal MaxAmountVnd => 50_000_000m;
    public TimeSpan TransactionTtl => TimeSpan.FromMinutes(15);

    public int CreateCalls { get; private set; }
    public int QueryCalls { get; private set; }
    public List<GatewayCreatePaymentRequest> CapturedCreateRequests { get; } = [];
    public List<GatewayQueryTransactionRequest> CapturedQueryRequests { get; } = [];

    public Func<GatewayCreatePaymentRequest, Task<GatewayCreatePaymentResult>> OnCreate { get; set; } =
        req => Task.FromResult(new GatewayCreatePaymentResult(
            GatewayCreateOutcome.Created,
            req.TransactionCode,
            $"https://test-payment.momo.vn/v2/gateway/pay?t={req.TransactionCode}",
            "0",
            "Successful."));

    public Func<GatewayQueryTransactionRequest, Task<GatewayQueryTransactionResult>> OnQuery { get; set; } =
        _ => Task.FromResult(new GatewayQueryTransactionResult(
            GatewayTransactionState.Pending,
            null,
            null,
            "VND",
            null,
            "1000",
            "Pending.",
            IsAwaitingUserConfirmation: true));

    public Func<GatewayWebhookPayload, GatewayWebhookVerificationResult> OnVerifyWebhook { get; set; } =
        _ => GatewayWebhookVerificationResult.InvalidSignature("No webhook handler configured.");

    public async Task<GatewayCreatePaymentResult> CreatePaymentAsync(
        GatewayCreatePaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        CreateCalls++;
        CapturedCreateRequests.Add(request);
        return await OnCreate(request);
    }

    public async Task<GatewayQueryTransactionResult> QueryTransactionAsync(
        GatewayQueryTransactionRequest request,
        CancellationToken cancellationToken = default)
    {
        QueryCalls++;
        CapturedQueryRequests.Add(request);
        return await OnQuery(request);
    }

    public GatewayWebhookVerificationResult VerifyAndParseWebhook(GatewayWebhookPayload payload) =>
        OnVerifyWebhook(payload);
}
