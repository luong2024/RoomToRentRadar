using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Azure.Cosmos;
using Newtonsoft.Json.Linq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

/// <summary>
/// Cosmos DB persistence adapter for sandbox deposit transactions.
/// Uses single-partition transactional batches and ETag optimistic concurrency to enforce
/// atomic idempotency, room capacity reservation, and duplicate webhook suppression.
/// </summary>
public sealed class CosmosDepositTransactionRepository : IDepositTransactionRepository
{
    private const int MaxCapacityConcurrencyRetries = 8;

    private readonly IDepositTransactionsContainerProvider _containerProvider;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _cancellationWindow;

    private ICosmosContainer<DepositTransactionDocument> Container => _containerProvider.DepositTransactions;

    public CosmosDepositTransactionRepository(
        IDepositTransactionsContainerProvider containerProvider,
        TimeProvider timeProvider,
        DepositCancellationReconciliationPolicy? cancellationPolicy = null)
    {
        _containerProvider = containerProvider ?? throw new ArgumentNullException(nameof(containerProvider));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _cancellationWindow = (cancellationPolicy ?? DepositCancellationReconciliationPolicy.Default).Window;
    }

    public async Task<DepositIdempotencyReserveResult> ReserveIdempotencyAsync(
        Guid studentId,
        string idempotencyKeyHash,
        string requestFingerprint,
        Guid candidateTransactionId,
        string candidateTransactionCode,
        string roomId,
        DateTimeOffset leaseExpiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var partitionKey = DepositTransactionDocument.IdempotencyPartitionKey(studentId);
        var docId = DepositTransactionDocument.IdempotencyDocumentId(idempotencyKeyHash);
        var normalizedRoomId = roomId.Trim();
        var nowUtc = _timeProvider.GetUtcNow();

        var reservationDoc = new DepositTransactionDocument
        {
            Id = docId,
            PartitionKey = partitionKey,
            Kind = DepositTransactionDocument.IdempotencyKind,
            StudentId = studentId,
            IdempotencyKeyHash = idempotencyKeyHash,
            RequestFingerprint = requestFingerprint,
            TransactionId = candidateTransactionId,
            TransactionCode = candidateTransactionCode,
            RoomId = normalizedRoomId,
            IsCommitted = false,
            IsGatewayAuthorized = false,
            IsAbandoned = false,
            LeaseExpiresAtUtcTicks = leaseExpiresAtUtc.ToUniversalTime().UtcTicks,
            LeaseVersion = 1L,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        try
        {
            var created = await Container.CreateItemAsync(reservationDoc, partitionKey, cancellationToken);
            return new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.Reserved, MapIdempotency(created));
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            var existing = await Container.ReadItemAsync(docId, partitionKey, cancellationToken);
            if (existing is null)
            {
                return new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.InProgress, MapIdempotency(reservationDoc));
            }

            if (!string.Equals(existing.RequestFingerprint, requestFingerprint, StringComparison.Ordinal))
            {
                return new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.FingerprintMismatch, MapIdempotency(existing));
            }

            if (existing.IsCommitted == true || existing.IsGatewayAuthorized == true)
            {
                return new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.ReplayExisting, MapIdempotency(existing));
            }

            var leaseExpired = existing.LeaseExpiresAtUtcTicks.HasValue && existing.LeaseExpiresAtUtcTicks.Value <= nowUtc.UtcTicks;

            // Distinguish a merely persisted Initiating transaction from one that has already progressed
            // past initiation (i.e., gateway was already invoked/settled). Only auto-commit & replay
            // if the transaction has already progressed past Initiating; NEVER auto-commit an Initiating
            // transaction while the original lease is still active, or neither request will call the gateway.
            if (existing.TransactionId.HasValue && !string.IsNullOrWhiteSpace(existing.RoomId))
            {
                var existingTx = await Container.ReadItemAsync(
                    DepositTransactionDocument.TransactionDocumentId(existing.TransactionId.Value),
                    DepositTransactionDocument.RoomPartitionKey(existing.RoomId),
                    cancellationToken);
                if (existingTx is not null && existingTx.Status != (int)DepositTransactionStatus.Initiating)
                {
                    existing.IsCommitted = true;
                    existing.IsGatewayAuthorized = true;
                    existing.IsAbandoned = false;
                    existing.UpdatedAtUtc = nowUtc;
                    try
                    {
                        var committed = await Container.ReplaceItemAsync(existing, docId, partitionKey, existing.ETag, cancellationToken);
                        return new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.ReplayExisting, MapIdempotency(committed));
                    }
                    catch (CosmosException raced) when (raced.StatusCode == HttpStatusCode.PreconditionFailed)
                    {
                        var latest = await Container.ReadItemAsync(docId, partitionKey, cancellationToken) ?? existing;
                        return new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.ReplayExisting, MapIdempotency(latest));
                    }
                }
            }

            if (existing.IsAbandoned == true || leaseExpired)
            {
                // Preserve the original transaction identity across lease recovery so an overlapping
                // stale request and the new lease holder can never create two distinct transactions
                // or two provider orders for the same Idempotency-Key. Because IsGatewayAuthorized is
                // false and the transaction (if persisted) is still Initiating, the new lease holder
                // safely assumes responsibility to authorize and execute the single gateway call.
                var preservedTransactionId = existing.TransactionId.HasValue && existing.TransactionId.Value != Guid.Empty
                    ? existing.TransactionId.Value
                    : candidateTransactionId;
                var preservedTransactionCode = !string.IsNullOrWhiteSpace(existing.TransactionCode)
                    ? existing.TransactionCode
                    : candidateTransactionCode;
                var nextLeaseVersion = (existing.LeaseVersion ?? 1L) + 1L;

                var replacement = new DepositTransactionDocument
                {
                    Id = docId,
                    PartitionKey = partitionKey,
                    Kind = DepositTransactionDocument.IdempotencyKind,
                    StudentId = studentId,
                    IdempotencyKeyHash = idempotencyKeyHash,
                    RequestFingerprint = requestFingerprint,
                    TransactionId = preservedTransactionId,
                    TransactionCode = preservedTransactionCode,
                    RoomId = normalizedRoomId,
                    IsCommitted = false,
                    IsGatewayAuthorized = false,
                    IsAbandoned = false,
                    LeaseExpiresAtUtcTicks = leaseExpiresAtUtc.ToUniversalTime().UtcTicks,
                    LeaseVersion = nextLeaseVersion,
                    CreatedAtUtc = existing.CreatedAtUtc ?? nowUtc,
                    UpdatedAtUtc = nowUtc
                };

                try
                {
                    var replaced = await Container.ReplaceItemAsync(replacement, docId, partitionKey, existing.ETag, cancellationToken);
                    return new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.Reserved, MapIdempotency(replaced));
                }
                catch (CosmosException raced) when (raced.StatusCode == HttpStatusCode.PreconditionFailed)
                {
                    var latest = await Container.ReadItemAsync(docId, partitionKey, cancellationToken) ?? existing;
                    if (latest.IsCommitted == true || latest.IsGatewayAuthorized == true)
                    {
                        return new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.ReplayExisting, MapIdempotency(latest));
                    }

                    return new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.InProgress, MapIdempotency(latest));
                }
            }

            return new DepositIdempotencyReserveResult(DepositIdempotencyReserveOutcome.InProgress, MapIdempotency(existing));
        }
    }

    public async Task<bool> IsIdempotencyLeaseActiveAsync(
        DepositIdempotencyRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (string.IsNullOrWhiteSpace(record.ConcurrencyToken))
        {
            return false;
        }

        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var partitionKey = DepositTransactionDocument.IdempotencyPartitionKey(record.StudentId);
        var docId = DepositTransactionDocument.IdempotencyDocumentId(record.IdempotencyKeyHash);
        var existing = await Container.ReadItemAsync(docId, partitionKey, cancellationToken);
        if (existing is null ||
            existing.IsCommitted == true ||
            existing.IsGatewayAuthorized == true ||
            existing.IsAbandoned == true ||
            existing.TransactionId != record.TransactionId ||
            (existing.LeaseVersion ?? 1L) != record.LeaseVersion ||
            !string.Equals(existing.ETag, record.ConcurrencyToken, StringComparison.Ordinal))
        {
            return false;
        }

        var nowTicks = _timeProvider.GetUtcNow().UtcTicks;
        return !existing.LeaseExpiresAtUtcTicks.HasValue || existing.LeaseExpiresAtUtcTicks.Value > nowTicks;
    }

    public async Task<DepositIdempotencyCommitOutcome> TryCommitIdempotencyAsync(
        DepositIdempotencyRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (string.IsNullOrWhiteSpace(record.ConcurrencyToken))
        {
            return DepositIdempotencyCommitOutcome.LeaseLost;
        }

        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var partitionKey = DepositTransactionDocument.IdempotencyPartitionKey(record.StudentId);
        var docId = DepositTransactionDocument.IdempotencyDocumentId(record.IdempotencyKeyHash);
        var existing = await Container.ReadItemAsync(docId, partitionKey, cancellationToken);
        if (existing is null ||
            existing.IsCommitted == true ||
            existing.IsGatewayAuthorized == true ||
            existing.IsAbandoned == true ||
            existing.TransactionId != record.TransactionId ||
            (existing.LeaseVersion ?? 1L) != record.LeaseVersion ||
            !string.Equals(existing.ETag, record.ConcurrencyToken, StringComparison.Ordinal))
        {
            return DepositIdempotencyCommitOutcome.LeaseLost;
        }

        existing.IsCommitted = true;
        existing.IsGatewayAuthorized = true;
        existing.IsAbandoned = false;
        existing.UpdatedAtUtc = _timeProvider.GetUtcNow();

        try
        {
            await Container.ReplaceItemAsync(existing, docId, partitionKey, record.ConcurrencyToken, cancellationToken);
            return DepositIdempotencyCommitOutcome.Committed;
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
        {
            return DepositIdempotencyCommitOutcome.LeaseLost;
        }
    }

    public async Task AbandonIdempotencyAsync(
        DepositIdempotencyRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (string.IsNullOrWhiteSpace(record.ConcurrencyToken))
        {
            return;
        }

        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var partitionKey = DepositTransactionDocument.IdempotencyPartitionKey(record.StudentId);
        var docId = DepositTransactionDocument.IdempotencyDocumentId(record.IdempotencyKeyHash);
        var existing = await Container.ReadItemAsync(docId, partitionKey, cancellationToken);
        if (existing is null ||
            existing.IsCommitted == true ||
            existing.IsGatewayAuthorized == true ||
            existing.TransactionId != record.TransactionId ||
            (existing.LeaseVersion ?? 1L) != record.LeaseVersion ||
            !string.Equals(existing.ETag, record.ConcurrencyToken, StringComparison.Ordinal))
        {
            return;
        }

        existing.IsAbandoned = true;
        existing.UpdatedAtUtc = _timeProvider.GetUtcNow();

        try
        {
            await Container.ReplaceItemAsync(existing, docId, partitionKey, record.ConcurrencyToken, cancellationToken);
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
        {
            // Ignore concurrent lease takeover.
        }
    }

    public async Task<DepositRoomReservationResult> CreateInitiatingWithRoomCapacityAsync(
        DepositTransaction transaction,
        int effectiveRoomCapacity,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (effectiveRoomCapacity <= 0)
        {
            return new DepositRoomReservationResult(DepositRoomReservationOutcome.RoomCapacityReached, null);
        }

        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var roomPartition = DepositTransactionDocument.RoomPartitionKey(transaction.RoomId);
        var txDocId = DepositTransactionDocument.TransactionDocumentId(transaction.Id);
        var capDocId = DepositTransactionDocument.RoomCapacityDocumentId(transaction.RoomId);
        var txKey = transaction.Id.ToString("N");
        var studentKey = transaction.StudentId.ToString("N");

        for (var attempt = 0; attempt < MaxCapacityConcurrencyRetries; attempt++)
        {
            var existingCap = await Container.ReadItemAsync(capDocId, roomPartition, cancellationToken);
            var activeSlots = existingCap?.ActiveSlots is not null
                ? new Dictionary<string, string>(existingCap.ActiveSlots, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);
            var succeededIds = existingCap?.SucceededTransactionIds is not null
                ? new List<string>(existingCap.SucceededTransactionIds)
                : [];

            if (activeSlots.ContainsKey(txKey) || succeededIds.Contains(txKey, StringComparer.Ordinal))
            {
                var existingTx = await Container.ReadItemAsync(txDocId, roomPartition, cancellationToken);
                return new DepositRoomReservationResult(
                    DepositRoomReservationOutcome.DuplicateTransaction,
                    existingTx?.ToDomain());
            }

            if (activeSlots.Values.Any(existingStudent => string.Equals(existingStudent, studentKey, StringComparison.Ordinal)))
            {
                return new DepositRoomReservationResult(DepositRoomReservationOutcome.StudentAlreadyHasActiveDeposit, null);
            }

            if (activeSlots.Count + succeededIds.Count >= effectiveRoomCapacity)
            {
                return new DepositRoomReservationResult(DepositRoomReservationOutcome.RoomCapacityReached, null);
            }

            activeSlots[txKey] = studentKey;
            var updatedCap = new DepositTransactionDocument
            {
                Id = capDocId,
                PartitionKey = roomPartition,
                Kind = DepositTransactionDocument.RoomCapacityKind,
                RoomId = transaction.RoomId,
                ActiveSlots = activeSlots,
                SucceededTransactionIds = succeededIds,
                CreatedAtUtc = existingCap?.CreatedAtUtc ?? utcNow.ToUniversalTime(),
                UpdatedAtUtc = utcNow.ToUniversalTime()
            };

            var txDoc = DepositTransactionDocument.FromDomain(transaction);
            var operations = new List<CosmosBatchOperation<DepositTransactionDocument>>
            {
                CosmosBatchOperation<DepositTransactionDocument>.Create(txDocId, txDoc),
                existingCap is null
                    ? CosmosBatchOperation<DepositTransactionDocument>.Create(capDocId, updatedCap)
                    : CosmosBatchOperation<DepositTransactionDocument>.Replace(capDocId, updatedCap, existingCap.ETag)
            };

            try
            {
                await Container.ExecuteTransactionalBatchAsync(roomPartition, operations, cancellationToken);
                var persistedTx = await Container.ReadItemAsync(txDocId, roomPartition, cancellationToken);
                await UpsertLookupIndexesAsync(transaction, utcNow, cancellationToken);
                return new DepositRoomReservationResult(
                    DepositRoomReservationOutcome.Reserved,
                    persistedTx?.ToDomain() ?? transaction);
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
            {
                // Concurrent room capacity modification — retry with fresh capacity state.
                continue;
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                var existingTx = await Container.ReadItemAsync(txDocId, roomPartition, cancellationToken);
                if (existingTx is not null)
                {
                    await UpsertLookupIndexesAsync(existingTx.ToDomain(), utcNow, cancellationToken);
                    return new DepositRoomReservationResult(
                        DepositRoomReservationOutcome.DuplicateTransaction,
                        existingTx.ToDomain());
                }

                // Another student created cap:{roomId} concurrently; loop to re-check capacity.
            }
        }

        return new DepositRoomReservationResult(DepositRoomReservationOutcome.RoomCapacityReached, null);
    }

    public async Task<DepositTransaction?> GetByIdAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default)
    {
        if (transactionId == Guid.Empty)
        {
            return null;
        }

        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var idIndex = await Container.ReadItemAsync(
            DepositTransactionDocument.IdIndexDocumentId(transactionId),
            DepositTransactionDocument.IdIndexPartitionKey(transactionId),
            cancellationToken);

        if (idIndex is not null && !string.IsNullOrWhiteSpace(idIndex.RoomId))
        {
            var txDoc = await Container.ReadItemAsync(
                DepositTransactionDocument.TransactionDocumentId(transactionId),
                DepositTransactionDocument.RoomPartitionKey(idIndex.RoomId),
                cancellationToken);
            if (txDoc is not null)
            {
                return txDoc.ToDomain();
            }
        }

        // Fallback query in case the index document was interrupted right after room batch creation.
        var definition = new QueryDefinition(
            "SELECT TOP 1 * FROM c WHERE c.kind = @kind AND c.transactionId = @txId")
            .WithParameter("@kind", DepositTransactionDocument.TransactionKind)
            .WithParameter("@txId", transactionId);
        var query = new CosmosReadQuery<DepositTransactionDocument>(
            definition,
            docs => docs
                .Where(d => string.Equals((string?)d["kind"], DepositTransactionDocument.TransactionKind, StringComparison.Ordinal) &&
                            Guid.TryParse((string?)d["transactionId"], out var parsed) && parsed == transactionId)
                .Take(1)
                .ToArray());

        var matches = await Container.QueryAsync(query, cancellationToken);
        return matches.Count > 0 ? matches[0].ToDomain() : null;
    }

    public async Task<DepositTransaction?> GetByTransactionCodeAsync(
        string transactionCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(transactionCode))
        {
            return null;
        }

        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var trimmedCode = transactionCode.Trim();
        var codeIndex = await Container.ReadItemAsync(
            DepositTransactionDocument.CodeIndexDocumentId(trimmedCode),
            DepositTransactionDocument.CodeIndexPartitionKey(trimmedCode),
            cancellationToken);

        if (codeIndex is not null && codeIndex.TransactionId.HasValue && !string.IsNullOrWhiteSpace(codeIndex.RoomId))
        {
            var txDoc = await Container.ReadItemAsync(
                DepositTransactionDocument.TransactionDocumentId(codeIndex.TransactionId.Value),
                DepositTransactionDocument.RoomPartitionKey(codeIndex.RoomId),
                cancellationToken);
            if (txDoc is not null)
            {
                return txDoc.ToDomain();
            }
        }

        var definition = new QueryDefinition(
            "SELECT TOP 1 * FROM c WHERE c.kind = @kind AND c.transactionCode = @code")
            .WithParameter("@kind", DepositTransactionDocument.TransactionKind)
            .WithParameter("@code", trimmedCode);
        var query = new CosmosReadQuery<DepositTransactionDocument>(
            definition,
            docs => docs
                .Where(d => string.Equals((string?)d["kind"], DepositTransactionDocument.TransactionKind, StringComparison.Ordinal) &&
                            string.Equals((string?)d["transactionCode"], trimmedCode, StringComparison.Ordinal))
                .Take(1)
                .ToArray());

        var matches = await Container.QueryAsync(query, cancellationToken);
        return matches.Count > 0 ? matches[0].ToDomain() : null;
    }

    public async Task<IReadOnlyList<DepositSettlementNotification>> ListNotificationsAsync(
        Guid recipientId, int limit, string? before, CancellationToken cancellationToken = default)
    {
        await _containerProvider.EnsureContainerAsync(cancellationToken);
        var range = before is null ? string.Empty : " AND c.notificationOrder < @before";
        var query = new QueryDefinition(
            $"SELECT TOP @take * FROM c WHERE c.kind = @kind AND c.recipientId = @recipientId{range} ORDER BY c.notificationOrder DESC")
            .WithParameter("@take", limit)
            .WithParameter("@kind", DepositTransactionDocument.NotificationKind)
            .WithParameter("@recipientId", recipientId);
        if (before is not null)
        {
            query.WithParameter("@before", before);
        }

        var documents = await Container.QueryAsync(new CosmosReadQuery<DepositTransactionDocument>(
            query, docs => docs.Where(doc =>
                    (string?)doc["kind"] == DepositTransactionDocument.NotificationKind &&
                    Guid.TryParse((string?)doc["recipientId"], out var owner) && owner == recipientId &&
                    (before is null || string.CompareOrdinal((string?)doc["notificationOrder"], before) < 0))
                .OrderByDescending(doc => (string?)doc["notificationOrder"], StringComparer.Ordinal)
                .Take(limit).ToArray()), cancellationToken);

        return documents.Select(doc => new DepositSettlementNotification(
            doc.TransactionId!.Value, doc.TransactionCode!, doc.RoomTitleSnapshot!,
            (DepositTransactionStatus)doc.Status!.Value, doc.CreatedAtUtc!.Value)).ToArray();
    }

    public async Task<IReadOnlyList<DepositTransaction>> ListStudentHistoryAsync(
        Guid studentId,
        int limit,
        DepositHistoryCursor? before,
        CancellationToken cancellationToken = default)
    {
        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var documents = before is null
            ? new List<DepositTransactionDocument>()
            : (await ReadHistoryAtTimeAsync(studentId, before.CreatedAtUtc, limit,
                DepositTransactionDocument.TransactionDocumentId(before.TransactionId), cancellationToken)).ToList();
        var remaining = limit - documents.Count;
        if (remaining == 0)
        {
            return documents.Select(document => document.ToDomain()).ToArray();
        }

        const string studentFilter = "c.kind = @kind AND c.studentId = @studentId";
        var olderFilter = before is null ? string.Empty : " AND c.createdAtUtc < @before";
        var query = new QueryDefinition(
            $"SELECT TOP @take * FROM c WHERE {studentFilter}{olderFilter} ORDER BY c.createdAtUtc DESC")
            .WithParameter("@take", remaining + 1)
            .WithParameter("@kind", DepositTransactionDocument.TransactionKind)
            .WithParameter("@studentId", studentId);
        if (before is not null)
        {
            query.WithParameter("@before", before.CreatedAtUtc);
        }

        var older = await Container.QueryAsync(new CosmosReadQuery<DepositTransactionDocument>(
            query,
            docs => StudentTransactions(docs, studentId)
                .Where(doc => before is null || doc["createdAtUtc"]!.ToObject<DateTimeOffset>() < before.CreatedAtUtc)
                .OrderByDescending(doc => doc["createdAtUtc"]!.ToObject<DateTimeOffset>())
                .Take(remaining + 1)
                .ToArray()), cancellationToken);

        var sorted = older.OrderByDescending(doc => doc.CreatedAtUtc).ThenBy(doc => doc.Id, StringComparer.Ordinal);
        if (older.Count > remaining && older[remaining - 1].CreatedAtUtc == older[remaining].CreatedAtUtc)
        {
            // Resolve a timestamp shared across the page boundary using the ID range index.
            // This keeps pages stable without requiring a composite index on existing containers.
            var boundary = older[remaining].CreatedAtUtc!.Value;
            var earlierInPage = sorted.Where(doc => doc.CreatedAtUtc > boundary).ToArray();
            documents.AddRange(earlierInPage);
            documents.AddRange(await ReadHistoryAtTimeAsync(
                studentId, boundary, remaining - earlierInPage.Length, afterId: null, cancellationToken));
        }
        else
        {
            documents.AddRange(sorted.Take(remaining));
        }

        return documents.Select(document => document.ToDomain()).ToArray();
    }

    private Task<IReadOnlyList<DepositTransactionDocument>> ReadHistoryAtTimeAsync(
        Guid studentId, DateTimeOffset createdAtUtc, int limit, string? afterId, CancellationToken cancellationToken)
    {
        var idFilter = afterId is null ? string.Empty : " AND c.id > @afterId";
        var query = new QueryDefinition(
            $"SELECT TOP @take * FROM c WHERE c.kind = @kind AND c.studentId = @studentId AND c.createdAtUtc = @at{idFilter} ORDER BY c.id ASC")
            .WithParameter("@take", limit)
            .WithParameter("@kind", DepositTransactionDocument.TransactionKind)
            .WithParameter("@studentId", studentId)
            .WithParameter("@at", createdAtUtc);
        if (afterId is not null)
        {
            query.WithParameter("@afterId", afterId);
        }

        return Container.QueryAsync(new CosmosReadQuery<DepositTransactionDocument>(
            query,
            docs => StudentTransactions(docs, studentId)
                .Where(doc => doc["createdAtUtc"]!.ToObject<DateTimeOffset>() == createdAtUtc &&
                    (afterId is null || string.CompareOrdinal((string?)doc["id"], afterId) > 0))
                .OrderBy(doc => (string?)doc["id"], StringComparer.Ordinal)
                .Take(limit)
                .ToArray()), cancellationToken);
    }

    private static IEnumerable<JObject> StudentTransactions(IReadOnlyList<JObject> docs, Guid studentId) =>
        docs.Where(doc => (string?)doc["kind"] == DepositTransactionDocument.TransactionKind &&
            Guid.TryParse((string?)doc["studentId"], out var owner) && owner == studentId);

    public async Task<DepositTransaction?> GetActiveForStudentAndRoomAsync(
        Guid studentId, string roomId, CancellationToken cancellationToken = default)
    {
        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var partition = DepositTransactionDocument.RoomPartitionKey(roomId);
        var capacity = await Container.ReadItemAsync(
            DepositTransactionDocument.RoomCapacityDocumentId(roomId), partition, cancellationToken);
        var studentKey = studentId.ToString("N");
        var slot = capacity?.ActiveSlots?.FirstOrDefault(entry => entry.Value == studentKey);
        if (slot is null || !Guid.TryParseExact(slot.Value.Key, "N", out var transactionId))
        {
            return null;
        }

        var document = await Container.ReadItemAsync(
            DepositTransactionDocument.TransactionDocumentId(transactionId), partition, cancellationToken);
        var transaction = document?.ToDomain();
        return transaction is { IsActiveInFlight: true } && transaction.StudentId == studentId ? transaction : null;
    }

    public async Task<bool> TryUpdateTransactionAsync(
        DepositTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var roomPartition = DepositTransactionDocument.RoomPartitionKey(transaction.RoomId);
        var txDocId = DepositTransactionDocument.TransactionDocumentId(transaction.Id);
        var txDoc = DepositTransactionDocument.FromDomain(transaction);

        var operations = new List<CosmosBatchOperation<DepositTransactionDocument>>
        {
            CosmosBatchOperation<DepositTransactionDocument>.Replace(txDocId, txDoc, transaction.ConcurrencyToken)
        };

        AppendSettlementNotifications(transaction, roomPartition, operations);
        await AppendCapacitySyncIfNeededAsync(roomPartition, transaction, operations, cancellationToken);

        try
        {
            await Container.ExecuteTransactionalBatchAsync(roomPartition, operations, cancellationToken);
            var refreshed = await Container.ReadItemAsync(txDocId, roomPartition, cancellationToken);
            if (refreshed is not null)
            {
                transaction.SetConcurrencyToken(refreshed.ETag);
            }

            return true;
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public async Task<DepositWebhookApplyResult> TryApplyWebhookAndUpdateAsync(
        DepositTransaction transaction,
        DepositWebhookRecord webhookRecord,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(webhookRecord);
        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var roomPartition = DepositTransactionDocument.RoomPartitionKey(transaction.RoomId);
        var txDocId = DepositTransactionDocument.TransactionDocumentId(transaction.Id);
        var eventHash = ComputeSha256Hex(webhookRecord.EventKey);
        var webhookDocId = DepositTransactionDocument.WebhookReceiptDocumentId(webhookRecord.Provider, eventHash);

        var webhookDoc = new DepositTransactionDocument
        {
            Id = webhookDocId,
            PartitionKey = roomPartition,
            Kind = DepositTransactionDocument.WebhookReceiptKind,
            TransactionId = transaction.Id,
            TransactionCode = transaction.TransactionCode,
            RoomId = transaction.RoomId,
            Provider = webhookRecord.Provider,
            EventKey = webhookRecord.EventKey,
            ProviderTransactionId = webhookRecord.ProviderTransactionId,
            ProviderResponseCode = webhookRecord.ProviderResponseCode,
            ProcessedAtUtc = webhookRecord.ProcessedAtUtc.ToUniversalTime()
        };

        var txDoc = DepositTransactionDocument.FromDomain(transaction);
        var operations = new List<CosmosBatchOperation<DepositTransactionDocument>>
        {
            CosmosBatchOperation<DepositTransactionDocument>.Create(webhookDocId, webhookDoc),
            CosmosBatchOperation<DepositTransactionDocument>.Replace(txDocId, txDoc, transaction.ConcurrencyToken)
        };

        AppendSettlementNotifications(transaction, roomPartition, operations);
        await AppendCapacitySyncIfNeededAsync(roomPartition, transaction, operations, cancellationToken);

        try
        {
            await Container.ExecuteTransactionalBatchAsync(roomPartition, operations, cancellationToken);
            var refreshed = await Container.ReadItemAsync(txDocId, roomPartition, cancellationToken);
            var updated = refreshed?.ToDomain() ?? transaction;
            return new DepositWebhookApplyResult(DepositWebhookApplyOutcome.Applied, updated);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            var existingReceipt = await Container.ReadItemAsync(webhookDocId, roomPartition, cancellationToken);
            if (existingReceipt is not null)
            {
                var latestTx = await Container.ReadItemAsync(txDocId, roomPartition, cancellationToken);
                return new DepositWebhookApplyResult(DepositWebhookApplyOutcome.DuplicateEvent, latestTx?.ToDomain());
            }

            return new DepositWebhookApplyResult(DepositWebhookApplyOutcome.ConcurrencyConflict, null);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            return new DepositWebhookApplyResult(DepositWebhookApplyOutcome.ConcurrencyConflict, null);
        }
    }

    public async Task<bool> HasProcessedWebhookEventAsync(
        string roomId,
        string provider,
        string eventKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(eventKey))
        {
            return false;
        }

        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var roomPartition = DepositTransactionDocument.RoomPartitionKey(roomId);
        var webhookDocId = DepositTransactionDocument.WebhookReceiptDocumentId(provider, ComputeSha256Hex(eventKey));
        var doc = await Container.ReadItemAsync(webhookDocId, roomPartition, cancellationToken);
        return doc is not null;
    }

    public async Task<IReadOnlyList<DepositTransaction>> ListPendingForReconciliationAsync(
        DateTimeOffset staleBeforeUtc,
        int maxCount,
        CancellationToken cancellationToken = default)
    {
        if (maxCount <= 0)
        {
            return [];
        }

        await _containerProvider.EnsureContainerAsync(cancellationToken);

        var nowUtc = _timeProvider.GetUtcNow().ToUniversalTime();
        var cutoff = staleBeforeUtc.ToUniversalTime();
        var legacyCancellationCutoff = nowUtc.Subtract(_cancellationWindow);
        var definition = new QueryDefinition(
            """
            SELECT TOP @limit * FROM c
            WHERE c.kind = @kind
              AND (c.status IN (@initiating, @pending, @unknown)
                OR (c.status = @failed AND c.failureCode = @studentCancelled
                  AND (c.cancellationReconcileUntilUtc > @nowUtc
                    OR ((NOT IS_DEFINED(c.cancellationReconcileUntilUtc) OR IS_NULL(c.cancellationReconcileUntilUtc))
                      AND (c.expiresAtUtc > @legacyCancellationCutoff OR c.updatedAtUtc > @legacyCancellationCutoff)))))
              AND c.updatedAtUtc <= @cutoff
              AND (NOT IS_DEFINED(c.nextReconcileAtUtc) OR IS_NULL(c.nextReconcileAtUtc) OR c.nextReconcileAtUtc <= @nowUtc)
            ORDER BY c.updatedAtUtc ASC
            """)
            .WithParameter("@limit", maxCount)
            .WithParameter("@kind", DepositTransactionDocument.TransactionKind)
            .WithParameter("@initiating", (int)DepositTransactionStatus.Initiating)
            .WithParameter("@pending", (int)DepositTransactionStatus.Pending)
            .WithParameter("@unknown", (int)DepositTransactionStatus.Unknown)
            .WithParameter("@failed", (int)DepositTransactionStatus.Failed)
            .WithParameter("@studentCancelled", DepositTransaction.StudentCancelledFailureCode)
            .WithParameter("@legacyCancellationCutoff", legacyCancellationCutoff)
            .WithParameter("@cutoff", cutoff)
            .WithParameter("@nowUtc", nowUtc);

        var query = new CosmosReadQuery<DepositTransactionDocument>(
            definition,
            docs => docs
                .Where(d =>
                {
                    if (!string.Equals((string?)d["kind"], DepositTransactionDocument.TransactionKind, StringComparison.Ordinal))
                    {
                        return false;
                    }

                    var status = (int?)d["status"];
                    var inFlight = status is (int)DepositTransactionStatus.Initiating
                        or (int)DepositTransactionStatus.Pending or (int)DepositTransactionStatus.Unknown;
                    var followUpDeadline = d["cancellationReconcileUntilUtc"]?.ToObject<DateTimeOffset?>();
                    var cancellationInWindow = status == (int)DepositTransactionStatus.Failed &&
                        (string?)d["failureCode"] == DepositTransaction.StudentCancelledFailureCode &&
                        (followUpDeadline.HasValue
                            ? followUpDeadline > nowUtc
                            : d["expiresAtUtc"]?.ToObject<DateTimeOffset?>() > legacyCancellationCutoff ||
                              d["updatedAtUtc"]?.ToObject<DateTimeOffset?>() > legacyCancellationCutoff);
                    if (!inFlight && !cancellationInWindow)
                    {
                        return false;
                    }

                    var updatedToken = d["updatedAtUtc"];
                    if (updatedToken is null)
                    {
                        return false;
                    }

                    var updatedAt = updatedToken.ToObject<DateTimeOffset>();
                    if (updatedAt > cutoff)
                    {
                        return false;
                    }

                    var nextReconcileToken = d["nextReconcileAtUtc"];
                    if (nextReconcileToken is not null && nextReconcileToken.Type != Newtonsoft.Json.Linq.JTokenType.Null)
                    {
                        var nextReconcileAt = nextReconcileToken.ToObject<DateTimeOffset>();
                        if (nextReconcileAt > nowUtc)
                        {
                            return false;
                        }
                    }

                    return true;
                })
                .OrderBy(d => d["updatedAtUtc"]!.ToObject<DateTimeOffset>())
                .Take(maxCount)
                .ToArray());

        var documents = await Container.QueryAsync(query, cancellationToken);
        return documents.Select(d => d.ToDomain()).ToArray();
    }

    private static void AppendSettlementNotifications(
        DepositTransaction transaction,
        string roomPartition,
        List<CosmosBatchOperation<DepositTransactionDocument>> operations)
    {
        if (!transaction.HasNewSettlement)
        {
            return;
        }

        var notice = new DepositSettlementNotification(transaction.Id, transaction.TransactionCode,
            transaction.RoomTitleSnapshot, transaction.Status, transaction.UpdatedAtUtc);
        foreach (var recipient in new[] { transaction.StudentId, transaction.LandlordId })
        {
            var id = $"notice:{transaction.Id:N}:{(int)transaction.Status}:{recipient:N}";
            var document = new DepositTransactionDocument
            {
                Id = id,
                PartitionKey = roomPartition,
                Kind = DepositTransactionDocument.NotificationKind,
                RecipientId = recipient,
                NotificationOrder = notice.OrderKey,
                TransactionId = notice.TransactionId,
                TransactionCode = notice.TransactionCode,
                Status = (int)notice.Status,
                RoomTitleSnapshot = notice.RoomTitle,
                CreatedAtUtc = notice.CreatedAtUtc
            };
            operations.Add(CosmosBatchOperation<DepositTransactionDocument>.Create(id, document));
        }
    }

    private async Task AppendCapacitySyncIfNeededAsync(
        string roomPartition,
        DepositTransaction transaction,
        List<CosmosBatchOperation<DepositTransactionDocument>> operations,
        CancellationToken cancellationToken)
    {
        var capDocId = DepositTransactionDocument.RoomCapacityDocumentId(transaction.RoomId);
        var capDoc = await Container.ReadItemAsync(capDocId, roomPartition, cancellationToken);
        if (capDoc is null)
        {
            return;
        }

        var txKey = transaction.Id.ToString("N");
        var activeSlots = capDoc.ActiveSlots is not null
            ? new Dictionary<string, string>(capDoc.ActiveSlots, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        var succeededIds = capDoc.SucceededTransactionIds is not null
            ? new List<string>(capDoc.SucceededTransactionIds)
            : [];

        var changed = false;

        switch (transaction.Status)
        {
            case DepositTransactionStatus.Succeeded:
                if (activeSlots.Remove(txKey))
                {
                    changed = true;
                }

                if (!succeededIds.Contains(txKey, StringComparer.Ordinal))
                {
                    succeededIds.Add(txKey);
                    changed = true;
                }

                break;

            case DepositTransactionStatus.Failed:
            case DepositTransactionStatus.Expired:
            case DepositTransactionStatus.RequiresManualReview:
                if (activeSlots.Remove(txKey))
                {
                    changed = true;
                }

                break;
        }

        if (!changed)
        {
            return;
        }

        var updatedCap = new DepositTransactionDocument
        {
            Id = capDocId,
            PartitionKey = roomPartition,
            Kind = DepositTransactionDocument.RoomCapacityKind,
            RoomId = transaction.RoomId,
            ActiveSlots = activeSlots,
            SucceededTransactionIds = succeededIds,
            CreatedAtUtc = capDoc.CreatedAtUtc,
            UpdatedAtUtc = transaction.UpdatedAtUtc
        };

        operations.Add(CosmosBatchOperation<DepositTransactionDocument>.Replace(capDocId, updatedCap, capDoc.ETag));
    }

    private async Task UpsertLookupIndexesAsync(
        DepositTransaction transaction,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken)
    {
        var idIndexDoc = new DepositTransactionDocument
        {
            Id = DepositTransactionDocument.IdIndexDocumentId(transaction.Id),
            PartitionKey = DepositTransactionDocument.IdIndexPartitionKey(transaction.Id),
            Kind = DepositTransactionDocument.IdIndexKind,
            TransactionId = transaction.Id,
            TransactionCode = transaction.TransactionCode,
            RoomId = transaction.RoomId,
            StudentId = transaction.StudentId,
            CreatedAtUtc = utcNow.ToUniversalTime()
        };

        var codeIndexDoc = new DepositTransactionDocument
        {
            Id = DepositTransactionDocument.CodeIndexDocumentId(transaction.TransactionCode),
            PartitionKey = DepositTransactionDocument.CodeIndexPartitionKey(transaction.TransactionCode),
            Kind = DepositTransactionDocument.CodeIndexKind,
            TransactionId = transaction.Id,
            TransactionCode = transaction.TransactionCode,
            RoomId = transaction.RoomId,
            StudentId = transaction.StudentId,
            CreatedAtUtc = utcNow.ToUniversalTime()
        };

        await Container.UpsertItemAsync(idIndexDoc, idIndexDoc.PartitionKey, cancellationToken);
        await Container.UpsertItemAsync(codeIndexDoc, codeIndexDoc.PartitionKey, cancellationToken);
    }

    private static DepositIdempotencyRecord MapIdempotency(DepositTransactionDocument doc) =>
        new(
            StudentId: doc.StudentId ?? Guid.Empty,
            IdempotencyKeyHash: doc.IdempotencyKeyHash ?? string.Empty,
            RequestFingerprint: doc.RequestFingerprint ?? string.Empty,
            TransactionId: doc.TransactionId ?? Guid.Empty,
            TransactionCode: doc.TransactionCode ?? string.Empty,
            RoomId: doc.RoomId ?? string.Empty,
            IsCommitted: doc.IsCommitted == true,
            IsAbandoned: doc.IsAbandoned == true,
            LeaseExpiresAtUtc: doc.LeaseExpiresAtUtcTicks.HasValue
                ? new DateTimeOffset(doc.LeaseExpiresAtUtcTicks.Value, TimeSpan.Zero)
                : DateTimeOffset.MinValue,
            ConcurrencyToken: doc.ETag,
            LeaseVersion: doc.LeaseVersion ?? 1L,
            IsGatewayAuthorized: doc.IsGatewayAuthorized == true || doc.IsCommitted == true);

    internal static string ComputeSha256Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
