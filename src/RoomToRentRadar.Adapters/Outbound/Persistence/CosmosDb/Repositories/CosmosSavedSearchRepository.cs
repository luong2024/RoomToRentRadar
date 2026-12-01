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
    private readonly ICosmosDbContext _dbContext;

    public CosmosSavedSearchRepository(ICosmosDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<SavedSearch?> GetByIdAsync(
        Guid userId,
        Guid savedSearchId,
        CancellationToken cancellationToken = default)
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

        if (doc is null || !string.Equals(doc.UserId, partitionKey, StringComparison.Ordinal))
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

        var partitionKey = userId.ToString("D");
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

        var docs = await _dbContext.SavedSearches.QueryAsync(query, cancellationToken);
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
        return docs.Select(d => d.ToDomain()).ToList();
    }

    public async Task<SavedSearch> CreateAsync(
        SavedSearch savedSearch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(savedSearch);
        await _dbContext.EnsureSavedSearchesContainersAsync(cancellationToken);

        var document = SavedSearchDocument.FromDomain(savedSearch);
        var created = await _dbContext.SavedSearches.CreateItemAsync(
            document,
            document.UserId,
            cancellationToken);

        return created.ToDomain();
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

        var existing = await _dbContext.SavedSearches.ReadItemAsync(id, partitionKey, cancellationToken);
        if (existing is null || !string.Equals(existing.UserId, partitionKey, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            await _dbContext.SavedSearches.DeleteItemAsync(id, partitionKey, cancellationToken);
            return true;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }
}
