using System.Net;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosFavouriteRepository : IFavouriteRepository
{
    private const int MaxOptimisticConcurrencyRetries = 30;
    // A slash is invalid in a favourite room ID and reserves this value for the unique key.
    private const string QuotaCounterRoomId = "__quota/guard__";

    private readonly ICosmosDbContext _dbContext;

    public CosmosFavouriteRepository(ICosmosDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<FavouriteRoom?> GetByUserAndRoomIdAsync(
        Guid userId,
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || !FavouriteRoom.TryValidateRoomId(roomId, out var trimmedRoomId, out _))
        {
            return null;
        }

        await _dbContext.EnsureFavouritesContainerAsync(cancellationToken);

        var id = FavouriteRoom.BuildId(userId, trimmedRoomId);
        var partitionKey = userId.ToString("D");

        var doc = await _dbContext.Favourites.ReadItemAsync(id, partitionKey, cancellationToken);
        return doc?.ToDomain();
    }

    public async Task<IReadOnlyList<FavouriteRoom>> GetByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return Array.Empty<FavouriteRoom>();
        }

        await _dbContext.EnsureFavouritesContainerAsync(cancellationToken);

        var docs = await ReadFavouriteDocumentsAsync(userId.ToString("D"), cancellationToken);
        return docs
            .OrderByDescending(f => f.CreatedAtUtc)
            .ThenBy(f => f.RoomId, StringComparer.Ordinal)
            .Select(f => f.ToDomain())
            .ToList();
    }

    public async Task<int> CountByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var items = await GetByUserIdAsync(userId, cancellationToken);
        return items.Count;
    }

    public async Task<(FavouriteRoom Favourite, bool WasCreated)> AddIfNotExistsAsync(
        FavouriteRoom favourite,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(favourite);

        var (saved, status) = await AddAsync(favourite, maxQuota: null, cancellationToken);
        return (saved ?? throw new InvalidOperationException("An unrestricted insert must return a favourite."),
            status == FavouriteAddStatus.Created);
    }

    public async Task<(FavouriteRoom? Favourite, FavouriteAddStatus Status)> TryAddWithQuotaAsync(
        FavouriteRoom favourite,
        int maxQuota,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(favourite);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxQuota, 1);

        return await AddAsync(favourite, maxQuota, cancellationToken);
    }

    public async Task RemoveAsync(
        Guid userId,
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || !FavouriteRoom.TryValidateRoomId(roomId, out var trimmedRoomId, out _))
        {
            return;
        }

        await _dbContext.EnsureFavouritesContainerAsync(cancellationToken);

        var id = FavouriteRoom.BuildId(userId, trimmedRoomId);
        var partitionKey = userId.ToString("D");
        var counterId = BuildQuotaCounterId(partitionKey);

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var counter = await _dbContext.Favourites.ReadItemAsync(counterId, partitionKey, cancellationToken);
            var existing = await _dbContext.Favourites.ReadItemAsync(id, partitionKey, cancellationToken);
            if (existing is null)
            {
                return;
            }

            var count = await GetCurrentCountAsync(counter, partitionKey, cancellationToken);
            if (count == 0)
            {
                if (attempt < MaxOptimisticConcurrencyRetries)
                {
                    continue;
                }

                throw new InvalidOperationException("A favourite exists without a corresponding quota count.");
            }

            var counterWrite = ChangeCounter(counter, counterId, partitionKey, count - 1);
            try
            {
                await _dbContext.Favourites.ExecuteTransactionalBatchAsync(
                    partitionKey,
                    [counterWrite, CosmosBatchOperation<FavouriteDocument>.Delete(id, existing.ETag)],
                    cancellationToken);
                return;
            }
            catch (CosmosException ex) when (CanRetryConflict(ex, attempt))
            {
                // Re-read both versions before trying another batch.
            }
        }
    }

    private async Task<(FavouriteRoom? Favourite, FavouriteAddStatus Status)> AddAsync(
        FavouriteRoom favourite,
        int? maxQuota,
        CancellationToken cancellationToken)
    {
        await _dbContext.EnsureFavouritesContainerAsync(cancellationToken);

        var partitionKey = favourite.UserId.ToString("D");
        var counterId = BuildQuotaCounterId(partitionKey);

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var counter = await _dbContext.Favourites.ReadItemAsync(counterId, partitionKey, cancellationToken);
            var existing = await _dbContext.Favourites.ReadItemAsync(favourite.Id, partitionKey, cancellationToken);
            if (existing is not null)
            {
                return (existing.ToDomain(), FavouriteAddStatus.AlreadyExists);
            }

            var count = await GetCurrentCountAsync(counter, partitionKey, cancellationToken);
            var quotaReached = maxQuota is int limit && count >= limit;
            var counterWrite = ChangeCounter(counter, counterId, partitionKey, quotaReached ? count : checked(count + 1));

            // A conditional write also validates the observed count before reporting a full quota.
            IReadOnlyList<CosmosBatchOperation<FavouriteDocument>> operations = quotaReached
                ? [counterWrite]
                : [counterWrite, CosmosBatchOperation<FavouriteDocument>.Create(favourite.Id, FavouriteDocument.FromDomain(favourite))];

            try
            {
                await _dbContext.Favourites.ExecuteTransactionalBatchAsync(partitionKey, operations, cancellationToken);
                return quotaReached
                    ? (null, FavouriteAddStatus.QuotaExceeded)
                    : (favourite, FavouriteAddStatus.Created);
            }
            catch (CosmosException ex) when (CanRetryConflict(ex, attempt))
            {
                // A competing insert may have saved this room or consumed the last quota slot.
            }
        }
    }

    private async Task<int> GetCurrentCountAsync(
        FavouriteDocument? counter,
        string partitionKey,
        CancellationToken cancellationToken)
    {
        if (counter is null)
        {
            // Legacy favourites are counted on the first write after all older writers are retired.
            var existing = await ReadFavouriteDocumentsAsync(partitionKey, cancellationToken);
            return existing.Count;
        }

        return counter.QuotaCount is int count && count >= 0 && !string.IsNullOrEmpty(counter.ETag)
            ? count
            : throw new InvalidOperationException("The favourite quota counter is invalid.");
    }

    private async Task<IReadOnlyList<FavouriteDocument>> ReadFavouriteDocumentsAsync(
        string partitionKey,
        CancellationToken cancellationToken)
    {
        var query = CreateByUserIdQuery(partitionKey);
        var docs = await _dbContext.Favourites.QueryAsync(query, cancellationToken);
        var counterId = BuildQuotaCounterId(partitionKey);
        return docs.Where(doc => doc.Id != counterId).ToList();
    }

    private static CosmosReadQuery<FavouriteDocument> CreateByUserIdQuery(string partitionKey)
    {
        var definition = new QueryDefinition(
            "SELECT * FROM c WHERE c.userId = @userId ORDER BY c.createdAtUtc DESC, c.roomId ASC")
            .WithParameter("@userId", partitionKey);

        return new CosmosReadQuery<FavouriteDocument>(
            definition,
            docs => docs
                .Where(doc => CosmosRawJson.EqualsString(doc, "userId", partitionKey))
                .OrderByDescending(doc => CosmosRawJson.GetDateTimeOffsetSortKey(doc, "createdAtUtc").PresenceRank)
                .ThenByDescending(doc => CosmosRawJson.GetDateTimeOffsetSortKey(doc, "createdAtUtc").Value)
                .ThenBy(doc => CosmosRawJson.GetStringSortKey(doc, "roomId").PresenceRank)
                .ThenBy(doc => CosmosRawJson.GetStringSortKey(doc, "roomId").Value, StringComparer.Ordinal)
                .ToList(),
            partitionKey);
    }

    private static string BuildQuotaCounterId(string partitionKey) => $"favourite-count:{partitionKey}";

    private static CosmosBatchOperation<FavouriteDocument> ChangeCounter(
        FavouriteDocument? existing,
        string counterId,
        string partitionKey,
        int count)
    {
        var counter = new FavouriteDocument
        {
            Id = counterId,
            UserId = partitionKey,
            RoomId = QuotaCounterRoomId,
            CreatedAtUtc = DateTimeOffset.UnixEpoch,
            QuotaCount = count
        };

        return existing is null
            ? CosmosBatchOperation<FavouriteDocument>.Create(counterId, counter)
            : CosmosBatchOperation<FavouriteDocument>.Replace(counterId, counter, existing.ETag);
    }

    private static bool CanRetryConflict(CosmosException exception, int attempt) =>
        attempt < MaxOptimisticConcurrencyRetries &&
        exception.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict or HttpStatusCode.NotFound;
}
