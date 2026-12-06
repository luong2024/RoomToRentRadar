using System.Net;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosSavedSearchAlertLogRepository : ISavedSearchAlertLogRepository
{
    private readonly ICosmosDbContext _dbContext;

    public CosmosSavedSearchAlertLogRepository(ICosmosDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<bool> ExistsAsync(
        Guid savedSearchId,
        string roomId,
        CancellationToken cancellationToken = default)
    {
        var existing = await GetByIdAsync(savedSearchId, roomId, cancellationToken);
        return existing is not null;
    }

    public async Task<SavedSearchAlertRecord?> GetByIdAsync(
        Guid savedSearchId,
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (savedSearchId == Guid.Empty || string.IsNullOrWhiteSpace(roomId))
        {
            return null;
        }

        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var id = SavedSearchAlertRecord.BuildId(savedSearchId, roomId);
        var partitionKey = savedSearchId.ToString("D");
        var existing = await _dbContext.SavedSearchAlerts.ReadItemAsync(id, partitionKey, cancellationToken);
        if (existing is null || !string.Equals(existing.SavedSearchId, partitionKey, StringComparison.Ordinal))
        {
            return null;
        }

        return existing.ToDomain();
    }

    public Task<bool> TryCreatePendingAsync(
        SavedSearchAlertRecord record,
        CancellationToken cancellationToken = default) =>
        TryReserveAsync(record, cancellationToken);

    public async Task<bool> TryReserveAsync(
        SavedSearchAlertRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var document = SavedSearchAlertRecordDocument.FromDomain(record);
        try
        {
            var created = await _dbContext.SavedSearchAlerts.CreateItemAsync(
                document,
                document.SavedSearchId,
                cancellationToken);
            record.ConcurrencyToken = created.ETag;
            return true;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            return false;
        }
    }

    public async Task<bool> TryMarkQuotaConsumedAsync(
        SavedSearchAlertRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.QuotaConsumed)
        {
            return false;
        }

        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var document = SavedSearchAlertRecordDocument.FromDomain(record);
        document.QuotaConsumed = true;

        try
        {
            // Conditional ETag replace ensures only ONE worker wins the QuotaConsumed: false -> true transition
            // and prevents overwriting a Sent status or resurrecting a deleted alert record.
            var replaced = await _dbContext.SavedSearchAlerts.ReplaceItemAsync(
                document,
                document.Id,
                document.SavedSearchId,
                ifMatchEtag: record.ConcurrencyToken,
                cancellationToken: cancellationToken);

            record.MarkQuotaConsumed();
            record.ConcurrencyToken = replaced.ETag;
            return true;
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public async Task DeleteRecordAsync(
        Guid savedSearchId,
        string alertRecordId,
        CancellationToken cancellationToken = default)
    {
        if (savedSearchId == Guid.Empty || string.IsNullOrWhiteSpace(alertRecordId))
        {
            return;
        }

        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        try
        {
            await _dbContext.SavedSearchAlerts.DeleteItemAsync(
                alertRecordId,
                savedSearchId.ToString("D"),
                cancellationToken);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Already removed.
        }
    }

    public async Task<IReadOnlyList<SavedSearchAlertRecord>> GetBySavedSearchIdAsync(
        Guid savedSearchId,
        CancellationToken cancellationToken = default)
    {
        if (savedSearchId == Guid.Empty)
        {
            return [];
        }

        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var partitionKey = savedSearchId.ToString("D");
        var queryDefinition = new QueryDefinition(
            "SELECT * FROM c WHERE c.savedSearchId = @savedSearchId")
            .WithParameter("@savedSearchId", partitionKey);

        var query = new CosmosReadQuery<SavedSearchAlertRecordDocument>(
            queryDefinition,
            docs => docs
                .Where(doc => CosmosRawJson.EqualsString(doc, "savedSearchId", partitionKey))
                .ToList(),
            partitionKey);

        var docs = await _dbContext.SavedSearchAlerts.QueryAsync(query, cancellationToken);
        return docs
            .OrderByDescending(d => d.MatchedAtUtc)
            .Select(d => d.ToDomain())
            .ToList();
    }

    public async Task UpdateStatusAsync(
        SavedSearchAlertRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var document = SavedSearchAlertRecordDocument.FromDomain(record);
        try
        {
            // Use ReplaceItemAsync rather than UpsertItemAsync so an in-flight status update
            // can never resurrect an alert record after delete cleanup.
            var replaced = await _dbContext.SavedSearchAlerts.ReplaceItemAsync(
                document,
                document.Id,
                document.SavedSearchId,
                ifMatchEtag: record.ConcurrencyToken,
                cancellationToken: cancellationToken);
            record.ConcurrencyToken = replaced.ETag;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Alert record was already cleaned up by saved-search deletion.
        }
    }

    public async Task<IReadOnlyList<SavedSearchAlertRecord>> GetRecoverableByRoomIdAsync(
        string roomId,
        bool includeSimulated,
        DateTimeOffset nowUtc,
        DateTimeOffset staleClaimBeforeUtc,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return [];
        }

        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var trimmedRoomId = roomId.Trim();
        var pendingStatus = (int)Domain.Enums.AlertDispatchStatus.Pending;
        var simulatedStatus = (int)Domain.Enums.AlertDispatchStatus.Simulated;
        var dispatchingStatus = (int)Domain.Enums.AlertDispatchStatus.Dispatching;
        var failedStatus = (int)Domain.Enums.AlertDispatchStatus.Failed;

        var recoverablePredicate = includeSimulated
            ? "(c.dispatchStatus = @pending OR c.dispatchStatus = @simulated OR (c.dispatchStatus = @dispatching AND c.dispatchedAtUtc < @staleBefore) OR (c.dispatchStatus = @failed AND c.isTransientFailure = true AND c.retryCount < @maxRetries AND (NOT IS_DEFINED(c.nextRetryAtUtc) OR IS_NULL(c.nextRetryAtUtc) OR c.nextRetryAtUtc <= @nowUtc)))"
            : "(c.dispatchStatus = @pending OR (c.dispatchStatus = @dispatching AND c.dispatchedAtUtc < @staleBefore) OR (c.dispatchStatus = @failed AND c.isTransientFailure = true AND c.retryCount < @maxRetries AND (NOT IS_DEFINED(c.nextRetryAtUtc) OR IS_NULL(c.nextRetryAtUtc) OR c.nextRetryAtUtc <= @nowUtc)))";

        var queryDefinition = new QueryDefinition(
            $"SELECT * FROM c WHERE c.roomId = @roomId AND c.quotaConsumed = true AND {recoverablePredicate}")
            .WithParameter("@roomId", trimmedRoomId)
            .WithParameter("@pending", pendingStatus)
            .WithParameter("@simulated", simulatedStatus)
            .WithParameter("@dispatching", dispatchingStatus)
            .WithParameter("@failed", failedStatus)
            .WithParameter("@maxRetries", SavedSearchAlertRecord.MaxRetryAttempts)
            .WithParameter("@staleBefore", staleClaimBeforeUtc)
            .WithParameter("@nowUtc", nowUtc);

        var query = new CosmosReadQuery<SavedSearchAlertRecordDocument>(
            queryDefinition,
            docs => docs
                .Where(doc => CosmosRawJson.EqualsString(doc, "roomId", trimmedRoomId) &&
                              IsRecoverableDocument(doc, includeSimulated, nowUtc, staleClaimBeforeUtc))
                .ToList());

        var docs = await _dbContext.SavedSearchAlerts.QueryAsync(query, cancellationToken);
        return docs
            .OrderBy(d => d.MatchedAtUtc)
            .Select(d => d.ToDomain())
            .ToList();
    }

    public async Task<IReadOnlyList<SavedSearchAlertRecord>> GetRecoverableBatchAsync(
        bool includeSimulated,
        DateTimeOffset nowUtc,
        DateTimeOffset staleClaimBeforeUtc,
        int maxBatchSize = 50,
        CancellationToken cancellationToken = default)
    {
        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var clampedBatch = Math.Clamp(maxBatchSize, 1, 200);
        var pendingStatus = (int)Domain.Enums.AlertDispatchStatus.Pending;
        var simulatedStatus = (int)Domain.Enums.AlertDispatchStatus.Simulated;
        var dispatchingStatus = (int)Domain.Enums.AlertDispatchStatus.Dispatching;
        var failedStatus = (int)Domain.Enums.AlertDispatchStatus.Failed;

        var recoverablePredicate = includeSimulated
            ? "(c.dispatchStatus = @pending OR c.dispatchStatus = @simulated OR (c.dispatchStatus = @dispatching AND c.dispatchedAtUtc < @staleBefore) OR (c.dispatchStatus = @failed AND c.isTransientFailure = true AND c.retryCount < @maxRetries AND (NOT IS_DEFINED(c.nextRetryAtUtc) OR IS_NULL(c.nextRetryAtUtc) OR c.nextRetryAtUtc <= @nowUtc)))"
            : "(c.dispatchStatus = @pending OR (c.dispatchStatus = @dispatching AND c.dispatchedAtUtc < @staleBefore) OR (c.dispatchStatus = @failed AND c.isTransientFailure = true AND c.retryCount < @maxRetries AND (NOT IS_DEFINED(c.nextRetryAtUtc) OR IS_NULL(c.nextRetryAtUtc) OR c.nextRetryAtUtc <= @nowUtc)))";

        var queryDefinition = new QueryDefinition(
            $"SELECT TOP @limit * FROM c WHERE c.quotaConsumed = true AND {recoverablePredicate}")
            .WithParameter("@limit", clampedBatch)
            .WithParameter("@pending", pendingStatus)
            .WithParameter("@simulated", simulatedStatus)
            .WithParameter("@dispatching", dispatchingStatus)
            .WithParameter("@failed", failedStatus)
            .WithParameter("@maxRetries", SavedSearchAlertRecord.MaxRetryAttempts)
            .WithParameter("@staleBefore", staleClaimBeforeUtc)
            .WithParameter("@nowUtc", nowUtc);

        var query = new CosmosReadQuery<SavedSearchAlertRecordDocument>(
            queryDefinition,
            docs => docs
                .Where(doc => IsRecoverableDocument(doc, includeSimulated, nowUtc, staleClaimBeforeUtc))
                .Take(clampedBatch)
                .ToList());

        var docs = await _dbContext.SavedSearchAlerts.QueryAsync(query, cancellationToken);
        return docs
            .OrderBy(d => d.MatchedAtUtc)
            .Take(clampedBatch)
            .Select(d => d.ToDomain())
            .ToList();
    }

    public async Task<bool> TryClaimForDispatchAsync(
        SavedSearchAlertRecord record,
        DateTimeOffset claimedAtUtc,
        DateTimeOffset staleClaimBeforeUtc,
        bool includeSimulated,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var partitionKey = record.SavedSearchId.ToString("D");

        // Re-read the authoritative stored version so state-eligibility and ETag match the exact same document version.
        var latestDoc = await _dbContext.SavedSearchAlerts.ReadItemAsync(record.Id, partitionKey, cancellationToken);
        if (latestDoc is null)
        {
            return false;
        }

        var latest = latestDoc.ToDomain();
        if (!latest.CanClaimForDispatch(claimedAtUtc, staleClaimBeforeUtc, includeSimulated))
        {
            return false;
        }

        latest.MarkDispatching(claimedAtUtc);
        var document = SavedSearchAlertRecordDocument.FromDomain(latest);

        try
        {
            var replaced = await _dbContext.SavedSearchAlerts.ReplaceItemAsync(
                document,
                document.Id,
                document.SavedSearchId,
                ifMatchEtag: latestDoc.ETag,
                cancellationToken: cancellationToken);

            record.MarkDispatching(claimedAtUtc);
            record.ConcurrencyToken = replaced.ETag;
            return true;
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    private static bool IsRecoverableDocument(
        Newtonsoft.Json.Linq.JObject doc,
        bool includeSimulated,
        DateTimeOffset nowUtc,
        DateTimeOffset staleClaimBeforeUtc)
    {
        if (!CosmosRawJson.EqualsBoolean(doc, "quotaConsumed", true))
        {
            return false;
        }

        var status = doc.Value<int?>("dispatchStatus");
        if (status == (int)Domain.Enums.AlertDispatchStatus.Pending)
        {
            return true;
        }

        if (includeSimulated && status == (int)Domain.Enums.AlertDispatchStatus.Simulated)
        {
            return true;
        }

        if (status == (int)Domain.Enums.AlertDispatchStatus.Dispatching)
        {
            var claimedAt = doc.Value<DateTimeOffset?>("dispatchedAtUtc");
            return !claimedAt.HasValue || claimedAt.Value < staleClaimBeforeUtc;
        }

        if (status == (int)Domain.Enums.AlertDispatchStatus.Failed &&
            CosmosRawJson.EqualsBoolean(doc, "isTransientFailure", true))
        {
            var retryCount = doc.Value<int?>("retryCount") ?? 0;
            if (retryCount >= SavedSearchAlertRecord.MaxRetryAttempts)
            {
                return false;
            }

            var nextRetry = doc.Value<DateTimeOffset?>("nextRetryAtUtc");
            return !nextRetry.HasValue || nextRetry.Value <= nowUtc;
        }

        return false;
    }

    public async Task DeleteBySavedSearchIdAsync(
        Guid savedSearchId,
        CancellationToken cancellationToken = default)
    {
        if (savedSearchId == Guid.Empty)
        {
            return;
        }

        var records = await GetBySavedSearchIdAsync(savedSearchId, cancellationToken);
        var partitionKey = savedSearchId.ToString("D");

        foreach (var record in records)
        {
            try
            {
                await _dbContext.SavedSearchAlerts.DeleteItemAsync(record.Id, partitionKey, cancellationToken);
            }
            catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // Already removed concurrently.
            }
        }
    }
}
