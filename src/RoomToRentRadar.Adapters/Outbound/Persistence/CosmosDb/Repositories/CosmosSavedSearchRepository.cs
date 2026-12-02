using System.Net;
using Microsoft.Azure.Cosmos;
using Newtonsoft.Json.Linq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosSavedSearchRepository : ISavedSearchRepository
{
    private const int MaxOptimisticConcurrencyRetries = 30;
    private const int QuotaCounterAlertStatus = -1;

    private readonly ICosmosDbContext _dbContext;

    public CosmosSavedSearchRepository(ICosmosDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public Task<SavedSearch?> GetByIdAsync(
        Guid userId,
        Guid savedSearchId,
        CancellationToken cancellationToken = default) =>
        GetByIdInternalAsync(userId, savedSearchId, includeDeleting: false, cancellationToken);

    public Task<SavedSearch?> GetByIdIncludingDeletingAsync(
        Guid userId,
        Guid savedSearchId,
        CancellationToken cancellationToken = default) =>
        GetByIdInternalAsync(userId, savedSearchId, includeDeleting: true, cancellationToken);

    private async Task<SavedSearch?> GetByIdInternalAsync(
        Guid userId,
        Guid savedSearchId,
        bool includeDeleting,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || savedSearchId == Guid.Empty)
        {
            return null;
        }

        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var partitionKey = userId.ToString("D");
        var doc = await _dbContext.SavedSearches.ReadItemAsync(
            savedSearchId.ToString("D"),
            partitionKey,
            cancellationToken);

        if (doc is null ||
            doc.QuotaCount.HasValue ||
            (!includeDeleting && doc.IsDeleting) ||
            !string.Equals(doc.UserId, partitionKey, StringComparison.Ordinal))
        {
            return null;
        }

        return doc.ToDomain();
    }

    public async Task<IReadOnlyList<SavedSearch>> GetByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return [];
        }

        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var docs = await ReadUserSavedSearchDocumentsAsync(userId.ToString("D"), cancellationToken);
        return docs.Select(d => d.ToDomain()).ToList();
    }

    public async Task<int> CountByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var items = await GetByUserIdAsync(userId, cancellationToken);
        return items.Count;
    }

    public async Task<IReadOnlyList<SavedSearch>> GetActiveAlertSearchesAsync(
        CancellationToken cancellationToken = default)
    {
        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var activeStatus = (int)SavedSearchAlertStatus.Active;
        var queryDefinition = new QueryDefinition(
            "SELECT * FROM c WHERE c.alertStatus = @alertStatus")
            .WithParameter("@alertStatus", activeStatus);

        var query = new CosmosReadQuery<SavedSearchDocument>(
            queryDefinition,
            docs => docs
                .Where(doc =>
                    doc.TryGetValue("alertStatus", StringComparison.Ordinal, out var token) &&
                    token.Type == JTokenType.Integer &&
                    token.Value<int>() == activeStatus)
                .ToList());

        var docs = await _dbContext.SavedSearches.QueryAsync(query, cancellationToken);
        return docs
            .Where(d => !d.QuotaCount.HasValue && !d.IsDeleting)
            .Select(d => d.ToDomain())
            .ToList();
    }

    public async Task<SavedSearch> CreateAsync(
        SavedSearch savedSearch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(savedSearch);

        var (created, _) = await CreateInternalAsync(savedSearch, maxQuota: null, cancellationToken);
        return created ?? throw new InvalidOperationException("Unrestricted saved search creation must return an entity.");
    }

    public async Task<(SavedSearch? SavedSearch, SavedSearchCreateStatus Status)> TryCreateWithQuotaAsync(
        SavedSearch savedSearch,
        int maxQuota,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(savedSearch);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxQuota, 1);

        return await CreateInternalAsync(savedSearch, maxQuota, cancellationToken);
    }

    public async Task<SavedSearch> UpdateAsync(
        SavedSearch savedSearch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(savedSearch);
        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var document = SavedSearchDocument.FromDomain(savedSearch);
        try
        {
            var updated = await _dbContext.SavedSearches.ReplaceItemAsync(
                document,
                document.Id,
                document.UserId,
                ifMatchEtag: savedSearch.ConcurrencyToken,
                cancellationToken: cancellationToken);

            return updated.ToDomain();
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            throw new ConcurrencyConflictException(
                $"Saved search '{savedSearch.Id:D}' was modified concurrently. Please retry.");
        }
    }

    public async Task<bool> DeleteAsync(
        Guid userId,
        Guid savedSearchId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || savedSearchId == Guid.Empty)
        {
            return false;
        }

        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var id = savedSearchId.ToString("D");
        var partitionKey = userId.ToString("D");
        var counterId = BuildQuotaCounterId(partitionKey);

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var counter = await _dbContext.SavedSearches.ReadItemAsync(counterId, partitionKey, cancellationToken);
            var existing = await _dbContext.SavedSearches.ReadItemAsync(id, partitionKey, cancellationToken);
            if (existing is null ||
                existing.QuotaCount.HasValue ||
                !string.Equals(existing.UserId, partitionKey, StringComparison.Ordinal))
            {
                return false;
            }

            var currentCount = await GetCurrentCountAsync(counter, partitionKey, cancellationToken);
            var nextCount = Math.Max(0, currentCount - 1);
            var counterWrite = BuildCounterOperation(counter, counterId, partitionKey, nextCount);

            try
            {
                await _dbContext.SavedSearches.ExecuteTransactionalBatchAsync(
                    partitionKey,
                    [counterWrite, CosmosBatchOperation<SavedSearchDocument>.Delete(id, existing.ETag)],
                    cancellationToken);
                return true;
            }
            catch (CosmosException ex) when (CanRetryConflict(ex, attempt))
            {
                // Re-read counter and saved search before retrying.
            }
        }
    }

    private async Task<(SavedSearch? SavedSearch, SavedSearchCreateStatus Status)> CreateInternalAsync(
        SavedSearch savedSearch,
        int? maxQuota,
        CancellationToken cancellationToken)
    {
        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var partitionKey = savedSearch.UserId.ToString("D");
        var counterId = BuildQuotaCounterId(partitionKey);
        var document = SavedSearchDocument.FromDomain(savedSearch);

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var counter = await _dbContext.SavedSearches.ReadItemAsync(counterId, partitionKey, cancellationToken);
            var currentCount = await GetCurrentCountAsync(counter, partitionKey, cancellationToken);
            var quotaReached = maxQuota is int limit && currentCount >= limit;
            var counterWrite = BuildCounterOperation(
                counter,
                counterId,
                partitionKey,
                quotaReached ? currentCount : checked(currentCount + 1));

            IReadOnlyList<CosmosBatchOperation<SavedSearchDocument>> operations = quotaReached
                ? [counterWrite]
                : [counterWrite, CosmosBatchOperation<SavedSearchDocument>.Create(document.Id, document)];

            try
            {
                await _dbContext.SavedSearches.ExecuteTransactionalBatchAsync(
                    partitionKey,
                    operations,
                    cancellationToken);

                if (quotaReached)
                {
                    return (null, SavedSearchCreateStatus.QuotaExceeded);
                }

                var persisted = await _dbContext.SavedSearches.ReadItemAsync(document.Id, partitionKey, cancellationToken);
                return (persisted?.ToDomain() ?? savedSearch, SavedSearchCreateStatus.Created);
            }
            catch (CosmosException ex) when (CanRetryConflict(ex, attempt))
            {
                // Another concurrent create/delete for the same user updated the quota counter.
            }
        }
    }

    private async Task<int> GetCurrentCountAsync(
        SavedSearchDocument? counter,
        string partitionKey,
        CancellationToken cancellationToken)
    {
        if (counter is null)
        {
            var existing = await ReadUserSavedSearchDocumentsAsync(partitionKey, cancellationToken);
            return existing.Count;
        }

        return counter.QuotaCount is int count && count >= 0 && !string.IsNullOrEmpty(counter.ETag)
            ? count
            : throw new InvalidOperationException("The saved search quota counter is invalid.");
    }

    private async Task<IReadOnlyList<SavedSearchDocument>> ReadUserSavedSearchDocumentsAsync(
        string partitionKey,
        CancellationToken cancellationToken)
    {
        var queryDefinition = new QueryDefinition(
            "SELECT * FROM c WHERE c.userId = @userId ORDER BY c.updatedAtUtc DESC")
            .WithParameter("@userId", partitionKey);

        var query = new CosmosReadQuery<SavedSearchDocument>(
            queryDefinition,
            docs => docs
                .Where(doc => CosmosRawJson.EqualsString(doc, "userId", partitionKey))
                .OrderByDescending(doc => CosmosRawJson.GetDateTimeOffsetSortKey(doc, "updatedAtUtc").PresenceRank)
                .ThenByDescending(doc => CosmosRawJson.GetDateTimeOffsetSortKey(doc, "updatedAtUtc").Value)
                .ToList(),
            partitionKey);

        var counterId = BuildQuotaCounterId(partitionKey);
        var docs = await _dbContext.SavedSearches.QueryAsync(query, cancellationToken);
        return docs.Where(d => d.Id != counterId && !d.QuotaCount.HasValue && !d.IsDeleting).ToList();
    }

    private static string BuildQuotaCounterId(string partitionKey) => $"saved-search-count:{partitionKey}";

    private static CosmosBatchOperation<SavedSearchDocument> BuildCounterOperation(
        SavedSearchDocument? existing,
        string counterId,
        string partitionKey,
        int count)
    {
        var counterDoc = new SavedSearchDocument
        {
            Id = counterId,
            UserId = partitionKey,
            Name = "__quota__",
            AlertStatus = QuotaCounterAlertStatus,
            CreatedAtUtc = DateTimeOffset.UnixEpoch,
            UpdatedAtUtc = DateTimeOffset.UnixEpoch,
            QuotaCount = count
        };

        return existing is null
            ? CosmosBatchOperation<SavedSearchDocument>.Create(counterId, counterDoc)
            : CosmosBatchOperation<SavedSearchDocument>.Replace(counterId, counterDoc, existing.ETag);
    }

    private static bool CanRetryConflict(CosmosException exception, int attempt) =>
        attempt < MaxOptimisticConcurrencyRetries &&
        exception.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict or HttpStatusCode.NotFound;
}
