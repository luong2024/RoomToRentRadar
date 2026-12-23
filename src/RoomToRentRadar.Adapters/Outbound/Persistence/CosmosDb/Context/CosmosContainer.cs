using System.Net;
using System.Reflection;
using Microsoft.Azure.Cosmos;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;

public sealed class CosmosContainer<T> : ICosmosContainer<T> where T : class
{
    private readonly Container _container;

    public CosmosContainer(Container container)
    {
        ArgumentNullException.ThrowIfNull(container);
        _container = container;
    }

    public async Task<T> CreateItemAsync(T item, string partitionKey, CancellationToken cancellationToken = default)
    {
        var response = await _container.CreateItemAsync(
            item,
            new PartitionKey(partitionKey),
            cancellationToken: cancellationToken);
        return response.Resource;
    }

    public async Task<T> UpsertItemAsync(T item, string partitionKey, CancellationToken cancellationToken = default)
    {
        var response = await _container.UpsertItemAsync(
            item,
            new PartitionKey(partitionKey),
            cancellationToken: cancellationToken);
        return response.Resource;
    }

    public async Task<T> ReplaceItemAsync(
        T item,
        string id,
        string partitionKey,
        string? ifMatchEtag = null,
        CancellationToken cancellationToken = default)
    {
        var requestOptions = ifMatchEtag is not null
            ? new ItemRequestOptions { IfMatchEtag = ifMatchEtag }
            : null;

        var response = await _container.ReplaceItemAsync(
            item,
            id,
            new PartitionKey(partitionKey),
            requestOptions,
            cancellationToken);

        return response.Resource;
    }

    public async Task<T?> ReadItemAsync(string id, string partitionKey, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _container.ReadItemAsync<T>(
                id,
                new PartitionKey(partitionKey),
                cancellationToken: cancellationToken);
            return response.Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DeleteItemAsync(string id, string partitionKey, CancellationToken cancellationToken = default)
    {
        try
        {
            await _container.DeleteItemAsync<T>(
                id,
                new PartitionKey(partitionKey),
                cancellationToken: cancellationToken);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Already deleted or absent
        }
    }

    public async Task ExecuteTransactionalBatchAsync(
        string partitionKey,
        IReadOnlyList<CosmosBatchOperation<T>> operations,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        ArgumentNullException.ThrowIfNull(operations);

        if (operations.Count == 0)
        {
            return;
        }

        var batch = _container.CreateTransactionalBatch(new PartitionKey(partitionKey));
        foreach (var op in operations)
        {
            var options = op.IfMatchEtag is not null
                ? new TransactionalBatchItemRequestOptions { IfMatchEtag = op.IfMatchEtag }
                : null;

            switch (op.Type)
            {
                case CosmosBatchOperationType.Create:
                    batch.CreateItem(op.Item ?? throw new ArgumentException($"Create operation for '{op.Id}' requires an item."));
                    break;
                case CosmosBatchOperationType.Replace:
                    batch.ReplaceItem(op.Id, op.Item ?? throw new ArgumentException($"Replace operation for '{op.Id}' requires an item."), options);
                    break;
                case CosmosBatchOperationType.Delete:
                    batch.DeleteItem(op.Id, options);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operations), op.Type, "Unsupported transactional batch operation.");
            }
        }

        using var response = await batch.ExecuteAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new CosmosException(
                response.ErrorMessage ?? $"Transactional batch failed with status {(int)response.StatusCode}.",
                response.StatusCode,
                0,
                response.ActivityId,
                response.RequestCharge);
        }
    }

    public async Task<IReadOnlyList<T>> QueryAsync(
        QueryDefinition queryDefinition,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(queryDefinition);
        cancellationToken.ThrowIfCancellationRequested();

        using var iterator = _container.GetItemQueryIterator<T>(queryDefinition);
        var results = new List<T>();
        while (iterator.HasMoreResults)
        {
            var page = await iterator.ReadNextAsync(cancellationToken);
            results.AddRange(page);
        }

        return results;
    }

    public async Task<IReadOnlyList<T>> QueryAsync(
        CosmosReadQuery<T> query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var requestOptions = query.PartitionKey is not null
            ? new QueryRequestOptions { PartitionKey = new PartitionKey(query.PartitionKey) }
            : null;

        using var iterator = _container.GetItemQueryIterator<T>(query.Definition, requestOptions: requestOptions);
        var results = new List<T>();
        while (iterator.HasMoreResults)
        {
            var page = await iterator.ReadNextAsync(cancellationToken);
            results.AddRange(page);
        }

        return results;
    }

    public async Task<CosmosQueryPage<T>> QueryPageAsync(
        CosmosReadQuery<T> query,
        int pageSize,
        string? continuationToken = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        cancellationToken.ThrowIfCancellationRequested();

        var requestOptions = new QueryRequestOptions
        {
            MaxItemCount = pageSize,
            PartitionKey = query.PartitionKey is not null ? new PartitionKey(query.PartitionKey) : null
        };

        var token = string.IsNullOrWhiteSpace(continuationToken) ? null : continuationToken;
        using var iterator = _container.GetItemQueryIterator<T>(
            query.Definition,
            continuationToken: token,
            requestOptions: requestOptions);

        var items = new List<T>(pageSize);
        string? nextToken = null;
        while (iterator.HasMoreResults && items.Count == 0)
        {
            var response = await iterator.ReadNextAsync(cancellationToken);
            items.AddRange(response);
            nextToken = response.ContinuationToken;
            if (string.IsNullOrEmpty(nextToken))
            {
                break;
            }
        }

        return new CosmosQueryPage<T>(items, string.IsNullOrEmpty(nextToken) ? null : nextToken);
    }

    public async Task<int> CountAsync(
        CosmosReadQuery<T> query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var requestOptions = query.PartitionKey is not null
            ? new QueryRequestOptions { PartitionKey = new PartitionKey(query.PartitionKey) }
            : null;

        using var iterator = _container.GetItemQueryIterator<int>(query.Definition, requestOptions: requestOptions);
        long total = 0;
        while (iterator.HasMoreResults)
        {
            var page = await iterator.ReadNextAsync(cancellationToken);
            foreach (var count in page)
            {
                total += count;
            }
        }

        return total > int.MaxValue ? int.MaxValue : (int)total;
    }

    public Task<IReadOnlyList<T>> QueryAsync(
        Func<T, bool> predicate,
        CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException("In-memory predicates are for the in-memory test container. Use QueryDefinition for Cosmos DB.");
    }

    public async Task ExecuteBatchAsync(
        string partitionKey,
        IReadOnlyList<CosmosBatchOperation<T>> operations,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        ArgumentNullException.ThrowIfNull(operations);
        cancellationToken.ThrowIfCancellationRequested();

        if (operations.Count == 0)
        {
            return;
        }

        var batch = _container.CreateTransactionalBatch(new PartitionKey(partitionKey));
        foreach (var op in operations)
        {
            ArgumentNullException.ThrowIfNull(op.Item);
            var docId = GetItemId(op.Item);

            if (!string.IsNullOrWhiteSpace(op.Id) &&
                !string.IsNullOrWhiteSpace(docId) &&
                !string.Equals(op.Id, docId, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Batch operation id '{op.Id}' does not match document id '{docId}'.",
                    nameof(operations));
            }

            switch (op.Type)
            {
                case CosmosBatchOperationType.Create:
                    if (string.IsNullOrWhiteSpace(op.Id) && string.IsNullOrWhiteSpace(docId))
                    {
                        throw new ArgumentException("Item id is required for a create batch operation.", nameof(operations));
                    }

                    batch.CreateItem(op.Item);
                    break;
                case CosmosBatchOperationType.Upsert:
                    if (string.IsNullOrWhiteSpace(op.Id) && string.IsNullOrWhiteSpace(docId))
                    {
                        throw new ArgumentException("Item id is required for an upsert batch operation.", nameof(operations));
                    }

                    batch.UpsertItem(op.Item);
                    break;
                case CosmosBatchOperationType.Replace:
                    if (string.IsNullOrWhiteSpace(op.Id))
                    {
                        throw new ArgumentException("Item id is required for a replace batch operation.", nameof(operations));
                    }

                    var options = op.IfMatchEtag is not null
                        ? new TransactionalBatchItemRequestOptions { IfMatchEtag = op.IfMatchEtag }
                        : null;
                    batch.ReplaceItem(op.Id, op.Item, options);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operations), op.Type, "Unsupported batch operation type.");
            }
        }

        using var response = await batch.ExecuteAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new CosmosException(
                string.IsNullOrWhiteSpace(response.ErrorMessage)
                    ? $"Transactional batch failed with status code {(int)response.StatusCode}."
                    : response.ErrorMessage,
                response.StatusCode,
                0,
                response.ActivityId,
                response.RequestCharge);
        }

        for (var i = 0; i < operations.Count; i++)
        {
            var result = response.GetOperationResultAtIndex<T>(i);
            if (!string.IsNullOrWhiteSpace(result?.ETag) && operations[i].Item is { } item)
            {
                SetItemETag(item, result.ETag);
            }
        }
    }

    private static string? GetItemId(T item)
    {
        var idProp = typeof(T).GetProperty("Id", BindingFlags.Public | BindingFlags.Instance);
        var val = idProp?.GetValue(item)?.ToString();
        return string.IsNullOrWhiteSpace(val) ? null : val;
    }

    private static void SetItemETag(T item, string etag)
    {
        var etagProp = typeof(T).GetProperty("ETag", BindingFlags.Public | BindingFlags.Instance);
        if (etagProp?.CanWrite == true)
        {
            etagProp.SetValue(item, etag);
        }
    }
}
