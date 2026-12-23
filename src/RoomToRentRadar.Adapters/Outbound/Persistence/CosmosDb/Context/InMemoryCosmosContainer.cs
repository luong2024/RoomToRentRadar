using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using Microsoft.Azure.Cosmos;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;

public sealed class InMemoryCosmosContainer<T> : ICosmosContainer<T> where T : class
{
    private sealed record StoredEntry(string Json, string ETag, string? PartitionKey);

    private readonly ConcurrentDictionary<string, StoredEntry> _storage = new(StringComparer.Ordinal);
    private readonly object _syncRoot = new();

    /// <summary>
    /// Invoked after a document snapshot has been taken but before it is returned. This makes
    /// concurrency tests able to deterministically arrange two readers with the same ETag.
    /// </summary>
    public Func<string, Task>? OnReadAsync { get; set; }

    /// <summary>
    /// Invoked immediately before a transactional batch acquires the write lock.
    /// Useful in tests to deterministically simulate concurrent batches or mid-batch failures.
    /// </summary>
    public Func<IReadOnlyList<CosmosBatchOperation<T>>, Task>? OnBeforeBatchAsync { get; set; }

    public Task<T> CreateItemAsync(T item, string partitionKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        lock (_syncRoot)
        {
            var id = GetItemId(item);
            if (_storage.ContainsKey(id))
            {
                throw CreateConflictException($"Document with id '{id}' already exists.");
            }

            ValidateUniqueConstraints(item);

            var etag = Guid.NewGuid().ToString("N");
            SetItemETag(item, etag);

            var json = JsonConvert.SerializeObject(item);
            _storage[id] = new StoredEntry(json, etag, partitionKey);
            return Task.FromResult(Clone(item));
        }
    }

    public Task<T> UpsertItemAsync(T item, string partitionKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        lock (_syncRoot)
        {
            var id = GetItemId(item);
            ValidateUniqueConstraints(item, id);

            var etag = Guid.NewGuid().ToString("N");
            SetItemETag(item, etag);

            var json = JsonConvert.SerializeObject(item);
            _storage[id] = new StoredEntry(json, etag, partitionKey);
            return Task.FromResult(Clone(item));
        }
    }

    public Task<T> ReplaceItemAsync(
        T item,
        string id,
        string partitionKey,
        string? ifMatchEtag = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        lock (_syncRoot)
        {
            if (!_storage.TryGetValue(id, out var existing))
            {
                throw new CosmosException(
                    $"Document with id '{id}' was not found.",
                    HttpStatusCode.NotFound,
                    0,
                    Guid.NewGuid().ToString("N"),
                    1.0);
            }

            if (ifMatchEtag is not null && !string.Equals(existing.ETag, ifMatchEtag, StringComparison.Ordinal))
            {
                throw new CosmosException(
                    $"Precondition failed: ETag '{ifMatchEtag}' does not match current document ETag '{existing.ETag}'.",
                    HttpStatusCode.PreconditionFailed,
                    0,
                    Guid.NewGuid().ToString("N"),
                    1.0);
            }

            ValidateUniqueConstraints(item, id);

            var newEtag = Guid.NewGuid().ToString("N");
            SetItemETag(item, newEtag);

            var json = JsonConvert.SerializeObject(item);
            _storage[id] = new StoredEntry(json, newEtag, partitionKey);
            return Task.FromResult(Clone(item));
        }
    }

    public async Task<T?> ReadItemAsync(string id, string partitionKey, CancellationToken cancellationToken = default)
    {
        T? snapshot;
        lock (_syncRoot)
        {
            if (_storage.TryGetValue(id, out var entry) &&
                (entry.PartitionKey is null || string.Equals(entry.PartitionKey, partitionKey, StringComparison.Ordinal)))
            {
                snapshot = JsonConvert.DeserializeObject<T>(entry.Json)!;
                SetItemETag(snapshot, entry.ETag);
            }
            else
            {
                snapshot = null;
            }
        }

        if (OnReadAsync is not null)
        {
            await OnReadAsync(id);
        }

        return snapshot;
    }

    public Task DeleteItemAsync(string id, string partitionKey, CancellationToken cancellationToken = default)
    {
        lock (_syncRoot)
        {
            _storage.TryRemove(id, out _);
            return Task.CompletedTask;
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

        if (OnBeforeBatchAsync is not null)
        {
            await OnBeforeBatchAsync(operations);
        }

        lock (_syncRoot)
        {
            // Stage all mutations against a copy so any failure leaves _storage completely untouched.
            var staged = new Dictionary<string, StoredEntry>(_storage, StringComparer.Ordinal);
            var stagedItemsToUpdateETag = new List<(T Item, string ETag)>();

            foreach (var op in operations)
            {
                switch (op.Type)
                {
                    case CosmosBatchOperationType.Create:
                    {
                        var item = op.Item ?? throw new ArgumentException($"Create operation for '{op.Id}' requires an item.");
                        var id = string.IsNullOrWhiteSpace(op.Id) ? GetItemId(item) : op.Id;
                        if (staged.ContainsKey(id))
                        {
                            throw CreateConflictException($"Document with id '{id}' already exists.");
                        }

                        var newEtag = Guid.NewGuid().ToString("N");
                        var clone = Clone(item);
                        SetItemETag(clone, newEtag);
                        staged[id] = new StoredEntry(JsonConvert.SerializeObject(clone), newEtag, partitionKey);
                        stagedItemsToUpdateETag.Add((item, newEtag));
                        break;
                    }
                    case CosmosBatchOperationType.Replace:
                    {
                        var item = op.Item ?? throw new ArgumentException($"Replace operation for '{op.Id}' requires an item.");
                        if (!staged.TryGetValue(op.Id, out var existing) ||
                            (existing.PartitionKey is not null && !string.Equals(existing.PartitionKey, partitionKey, StringComparison.Ordinal)))
                        {
                            throw new CosmosException(
                                $"Document with id '{op.Id}' was not found.",
                                HttpStatusCode.NotFound,
                                0,
                                Guid.NewGuid().ToString("N"),
                                1.0);
                        }

                        if (op.IfMatchEtag is not null && !string.Equals(existing.ETag, op.IfMatchEtag, StringComparison.Ordinal))
                        {
                            throw new CosmosException(
                                $"Precondition failed: ETag '{op.IfMatchEtag}' does not match current document ETag '{existing.ETag}'.",
                                HttpStatusCode.PreconditionFailed,
                                0,
                                Guid.NewGuid().ToString("N"),
                                1.0);
                        }

                        var newEtag = Guid.NewGuid().ToString("N");
                        var clone = Clone(item);
                        SetItemETag(clone, newEtag);
                        staged[op.Id] = new StoredEntry(JsonConvert.SerializeObject(clone), newEtag, partitionKey);
                        stagedItemsToUpdateETag.Add((item, newEtag));
                        break;
                    }
                    case CosmosBatchOperationType.Delete:
                    {
                        if (!staged.TryGetValue(op.Id, out var existing) ||
                            (existing.PartitionKey is not null && !string.Equals(existing.PartitionKey, partitionKey, StringComparison.Ordinal)))
                        {
                            throw new CosmosException(
                                $"Document with id '{op.Id}' was not found.",
                                HttpStatusCode.NotFound,
                                0,
                                Guid.NewGuid().ToString("N"),
                                1.0);
                        }

                        if (op.IfMatchEtag is not null && !string.Equals(existing.ETag, op.IfMatchEtag, StringComparison.Ordinal))
                        {
                            throw new CosmosException(
                                $"Precondition failed: ETag '{op.IfMatchEtag}' does not match current document ETag '{existing.ETag}'.",
                                HttpStatusCode.PreconditionFailed,
                                0,
                                Guid.NewGuid().ToString("N"),
                                1.0);
                        }

                        staged.Remove(op.Id);
                        break;
                    }
                    default:
                        throw new ArgumentOutOfRangeException(nameof(operations), op.Type, "Unsupported transactional batch operation.");
                }
            }

            // Commit atomically
            _storage.Clear();
            foreach (var kvp in staged)
            {
                _storage[kvp.Key] = kvp.Value;
            }

            foreach (var (item, etag) in stagedItemsToUpdateETag)
            {
                SetItemETag(item, etag);
            }
        }
    }

    public Task<IReadOnlyList<T>> QueryAsync(
        CosmosReadQuery<T> query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        List<(JObject Document, string ETag)> entries;
        lock (_syncRoot)
        {
            entries = _storage.Values
                .Where(entry =>
                    query.PartitionKey is null ||
                    entry.PartitionKey is null ||
                    string.Equals(entry.PartitionKey, query.PartitionKey, StringComparison.Ordinal))
                .Select(entry => (Document: JObject.Parse(entry.Json), entry.ETag))
                .ToList();
        }

        var rawDocuments = entries.Select(entry => entry.Document).ToList();
        var etagsByDocument = new Dictionary<JObject, string>(entries.Count, ReferenceEqualityComparer.Instance);
        foreach (var entry in entries)
        {
            etagsByDocument[entry.Document] = entry.ETag;
        }

        var matched = query.EvaluateInMemory(rawDocuments);
        var results = new List<T>(matched.Count);
        foreach (var raw in matched)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var doc = raw.ToObject<T>()
                ?? throw new InvalidOperationException($"Failed to deserialize query result into '{typeof(T).Name}'.");
            if (etagsByDocument.TryGetValue(raw, out var etag))
            {
                SetItemETag(doc, etag);
            }

            results.Add(doc);
        }

        return Task.FromResult<IReadOnlyList<T>>(results);
    }

    public Task<CosmosQueryPage<T>> QueryPageAsync(
        CosmosReadQuery<T> query,
        int pageSize,
        string? continuationToken = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        cancellationToken.ThrowIfCancellationRequested();

        var offset = ParseInMemoryContinuationToken(continuationToken);

        List<(JObject Document, string ETag)> entries;
        lock (_syncRoot)
        {
            entries = _storage.Values
                .Where(entry =>
                    query.PartitionKey is null ||
                    entry.PartitionKey is null ||
                    string.Equals(entry.PartitionKey, query.PartitionKey, StringComparison.Ordinal))
                .Select(entry => (Document: JObject.Parse(entry.Json), entry.ETag))
                .ToList();
        }

        var rawDocuments = entries.Select(entry => entry.Document).ToList();
        var etagsByDocument = new Dictionary<JObject, string>(entries.Count, ReferenceEqualityComparer.Instance);
        foreach (var entry in entries)
        {
            etagsByDocument[entry.Document] = entry.ETag;
        }

        var matched = query.EvaluateInMemory(rawDocuments);
        if (offset > matched.Count)
        {
            throw new CosmosException(
                "Invalid continuation token: offset is out of range.",
                HttpStatusCode.BadRequest,
                0,
                Guid.NewGuid().ToString("N"),
                1.0);
        }

        var pageRaw = matched.Skip(offset).Take(pageSize).ToList();
        var results = new List<T>(pageRaw.Count);
        foreach (var raw in pageRaw)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var doc = raw.ToObject<T>()
                ?? throw new InvalidOperationException($"Failed to deserialize query result into '{typeof(T).Name}'.");
            if (etagsByDocument.TryGetValue(raw, out var etag))
            {
                SetItemETag(doc, etag);
            }

            results.Add(doc);
        }

        var nextOffset = offset + results.Count;
        var nextToken = nextOffset < matched.Count
            ? EncodeInMemoryContinuationToken(nextOffset)
            : null;

        return Task.FromResult(new CosmosQueryPage<T>(results, nextToken));
    }

    private static string EncodeInMemoryContinuationToken(int offset)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes($"offset:{offset}");
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static int ParseInMemoryContinuationToken(string? continuationToken)
    {
        if (string.IsNullOrWhiteSpace(continuationToken))
        {
            return 0;
        }

        try
        {
            var normalized = continuationToken.Trim().Replace('-', '+').Replace('_', '/');
            var padding = (4 - (normalized.Length % 4)) % 4;
            if (padding > 0)
            {
                normalized = normalized.PadRight(normalized.Length + padding, '=');
            }

            var decoded = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(normalized));
            if (decoded.StartsWith("offset:", StringComparison.Ordinal) &&
                int.TryParse(decoded["offset:".Length..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed) &&
                parsed >= 0)
            {
                return parsed;
            }
        }
        catch (FormatException)
        {
            // Fall through to throw BadRequest CosmosException below.
        }

        throw new CosmosException(
            "Invalid continuation token format.",
            HttpStatusCode.BadRequest,
            0,
            Guid.NewGuid().ToString("N"),
            1.0);
    }

    public Task<int> CountAsync(
        CosmosReadQuery<T> query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        List<JObject> entries;
        lock (_syncRoot)
        {
            entries = _storage.Values
                .Where(entry =>
                    query.PartitionKey is null ||
                    entry.PartitionKey is null ||
                    string.Equals(entry.PartitionKey, query.PartitionKey, StringComparison.Ordinal))
                .Select(entry => JObject.Parse(entry.Json))
                .ToList();
        }

        return Task.FromResult(query.EvaluateInMemory(entries).Count);
    }

    public Task<IReadOnlyList<T>> QueryAsync(
        QueryDefinition queryDefinition,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(queryDefinition);
        throw new NotSupportedException(
            $"Raw SQL QueryDefinition '{queryDefinition.QueryText}' is not supported by InMemoryCosmosContainer<{typeof(T).Name}> without an explicit in-memory evaluator.");
    }

    public Task<IReadOnlyList<T>> QueryAsync(
        Func<T, bool> predicate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_syncRoot)
        {
            var items = _storage.Values
                .Select(entry =>
                {
                    var doc = JsonConvert.DeserializeObject<T>(entry.Json)!;
                    SetItemETag(doc, entry.ETag);
                    return doc;
                })
                .Where(predicate)
                .ToList();

            return Task.FromResult<IReadOnlyList<T>>(items);
        }
    }

    public Task ExecuteBatchAsync(
        string partitionKey,
        IReadOnlyList<CosmosBatchOperation<T>> operations,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        ArgumentNullException.ThrowIfNull(operations);
        cancellationToken.ThrowIfCancellationRequested();

        if (operations.Count == 0)
        {
            return Task.CompletedTask;
        }

        lock (_syncRoot)
        {
            var staged = new Dictionary<string, StoredEntry>(_storage, StringComparer.Ordinal);
            var stagedItems = new List<(T Item, string Id, string NewEtag)>(operations.Count);

            foreach (var op in operations)
            {
                ArgumentNullException.ThrowIfNull(op.Item);
                var rawDocId = GetRawItemId(op.Item);

                if (!string.IsNullOrWhiteSpace(op.Id) &&
                    !string.IsNullOrWhiteSpace(rawDocId) &&
                    !string.Equals(op.Id, rawDocId, StringComparison.Ordinal))
                {
                    throw new ArgumentException(
                        $"Batch operation id '{op.Id}' does not match document id '{rawDocId}'.",
                        nameof(operations));
                }

                if (op.Type == CosmosBatchOperationType.Replace && string.IsNullOrWhiteSpace(op.Id))
                {
                    throw new ArgumentException("Item id is required for a replace batch operation.", nameof(operations));
                }

                var id = !string.IsNullOrWhiteSpace(op.Id)
                    ? op.Id
                    : !string.IsNullOrWhiteSpace(rawDocId)
                        ? rawDocId
                        : throw new ArgumentException($"Item id is required for a {op.Type.ToString().ToLowerInvariant()} batch operation.", nameof(operations));

                switch (op.Type)
                {
                    case CosmosBatchOperationType.Create:
                        if (staged.ContainsKey(id))
                        {
                            throw CreateConflictException($"Document with id '{id}' already exists.");
                        }

                        ValidateUniqueConstraints(op.Item);
                        break;

                    case CosmosBatchOperationType.Upsert:
                        ValidateUniqueConstraints(op.Item, id);
                        break;

                    case CosmosBatchOperationType.Replace:
                        if (!staged.TryGetValue(id, out var existing))
                        {
                            throw new CosmosException(
                                $"Document with id '{id}' was not found.",
                                HttpStatusCode.NotFound,
                                0,
                                Guid.NewGuid().ToString("N"),
                                1.0);
                        }

                        if (op.IfMatchEtag is not null &&
                            !string.Equals(existing.ETag, op.IfMatchEtag, StringComparison.Ordinal))
                        {
                            throw new CosmosException(
                                $"Precondition failed: ETag '{op.IfMatchEtag}' does not match current document ETag '{existing.ETag}'.",
                                HttpStatusCode.PreconditionFailed,
                                0,
                                Guid.NewGuid().ToString("N"),
                                1.0);
                        }

                        ValidateUniqueConstraints(op.Item, id);
                        break;

                    default:
                        throw new ArgumentOutOfRangeException(nameof(operations), op.Type, "Unsupported batch operation type.");
                }

                var newEtag = Guid.NewGuid().ToString("N");
                var clone = Clone(op.Item);
                SetItemETag(clone, newEtag);
                var json = JsonConvert.SerializeObject(clone);
                staged[id] = new StoredEntry(json, newEtag, partitionKey);
                stagedItems.Add((op.Item, id, newEtag));
            }

            foreach (var (item, id, newEtag) in stagedItems)
            {
                SetItemETag(item, newEtag);
                _storage[id] = staged[id];
            }

            return Task.CompletedTask;
        }
    }

    public void SeedRawJson(string id, string partitionKey, string rawJson, string? etag = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(rawJson);

        lock (_syncRoot)
        {
            _storage[id] = new StoredEntry(rawJson, etag ?? Guid.NewGuid().ToString("N"), partitionKey);
        }
    }

    public void Clear()
    {
        lock (_syncRoot)
        {
            _storage.Clear();
        }
    }

    private void ValidateUniqueConstraints(T item, string? currentId = null)
    {
        if (item is RefreshTokenDocument tokenDoc)
        {
            var allDocs = _storage.Values
                .Select(entry => JsonConvert.DeserializeObject<T>(entry.Json)!)
                .Where(d => currentId is null || GetItemId(d) != currentId)
                .Cast<RefreshTokenDocument>();

            if (allDocs.Any(t => string.Equals(t.TokenHash, tokenDoc.TokenHash, StringComparison.Ordinal)))
            {
                throw CreateConflictException($"Unique index violation: RefreshToken with hash '{tokenDoc.TokenHash}' already exists.");
            }
        }
        else if (item is FavouriteDocument favDoc)
        {
            var allDocs = _storage.Values
                .Select(entry => JsonConvert.DeserializeObject<T>(entry.Json)!)
                .Where(d => currentId is null || GetItemId(d) != currentId)
                .Cast<FavouriteDocument>();

            if (allDocs.Any(f =>
                string.Equals(f.UserId, favDoc.UserId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(f.RoomId, favDoc.RoomId, StringComparison.OrdinalIgnoreCase)))
            {
                throw CreateConflictException(
                    $"Unique index violation: Favourite for user '{favDoc.UserId}' and room '{favDoc.RoomId}' already exists.");
            }
        }
    }

    private static string? GetRawItemId(T item)
    {
        var idProp = typeof(T).GetProperty("Id", BindingFlags.Public | BindingFlags.Instance);
        var val = idProp?.GetValue(item)?.ToString();
        return string.IsNullOrWhiteSpace(val) ? null : val;
    }

    private static string GetItemId(T item)
    {
        return GetRawItemId(item) ?? Guid.NewGuid().ToString();
    }

    private static void SetItemETag(T item, string etag)
    {
        var etagProp = typeof(T).GetProperty("ETag", BindingFlags.Public | BindingFlags.Instance);
        if (etagProp?.CanWrite == true)
        {
            etagProp.SetValue(item, etag);
        }
    }

    private static CosmosException CreateConflictException(string message)
    {
        return new CosmosException(
            message,
            HttpStatusCode.Conflict,
            0,
            Guid.NewGuid().ToString("N"),
            1.0);
    }

    private static T Clone(T item)
    {
        var json = JsonConvert.SerializeObject(item);
        return JsonConvert.DeserializeObject<T>(json)!;
    }
}
