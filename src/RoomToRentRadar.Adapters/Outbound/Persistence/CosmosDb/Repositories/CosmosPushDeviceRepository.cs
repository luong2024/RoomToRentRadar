using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosPushDeviceRepository : IPushDeviceRepository
{
    private readonly ICosmosDbContext _dbContext;

    public CosmosPushDeviceRepository(ICosmosDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<IReadOnlyList<PushDeviceRegistration>> GetByUserIdAsync(
        Guid userId,
        bool activeOnly = true,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return Array.Empty<PushDeviceRegistration>();
        }

        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);

        var partitionKey = userId.ToString("D");
        var sql = activeOnly
            ? "SELECT * FROM c WHERE c.userId = @userId AND c.isActive = true"
            : "SELECT * FROM c WHERE c.userId = @userId";

        var queryDefinition = new QueryDefinition(sql)
            .WithParameter("@userId", partitionKey);

        var query = new CosmosReadQuery<PushDeviceDocument>(
            queryDefinition,
            docs => docs
                .Where(doc => CosmosRawJson.EqualsString(doc, "userId", partitionKey) &&
                              (!activeOnly || CosmosRawJson.EqualsBoolean(doc, "isActive", true)))
                .ToList(),
            partitionKey);

        var docs = await _dbContext.PushDevices.QueryAsync(query, cancellationToken);
        return docs
            .Select(d => d.ToDomain())
            .OrderByDescending(d => d.UpdatedAtUtc)
            .ToList();
    }

    public async Task<PushDeviceRegistration?> GetByTokenAsync(
        Guid userId,
        string token,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);

        var id = PushDeviceRegistration.BuildId(userId, token);
        var partitionKey = userId.ToString("D");
        var doc = await _dbContext.PushDevices.ReadItemAsync(id, partitionKey, cancellationToken);
        return doc?.ToDomain();
    }

    public async Task<PushDeviceRegistration> UpsertAsync(
        PushDeviceRegistration registration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registration);
        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);

        var doc = PushDeviceDocument.FromDomain(registration);
        var saved = await _dbContext.PushDevices.UpsertItemAsync(doc, doc.UserId, cancellationToken);
        return saved.ToDomain();
    }

    public async Task<bool> DeactivateByTokenAsync(
        Guid userId,
        string token,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        var existing = await GetByTokenAsync(userId, token, cancellationToken);
        if (existing is null)
        {
            return false;
        }

        if (!existing.IsActive)
        {
            return true;
        }

        existing.Deactivate(nowUtc);
        await UpsertAsync(existing, cancellationToken);
        return true;
    }

    public async Task<int> DeactivateTokenForOtherUsersAsync(
        string token,
        Guid activeUserId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token) || activeUserId == Guid.Empty)
        {
            return 0;
        }

        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);

        var trimmedToken = token.Trim();
        var activeUserPartition = activeUserId.ToString("D");

        var queryDefinition = new QueryDefinition(
            "SELECT * FROM c WHERE c.token = @token AND c.userId != @activeUserId AND c.isActive = true")
            .WithParameter("@token", trimmedToken)
            .WithParameter("@activeUserId", activeUserPartition);

        var query = new CosmosReadQuery<PushDeviceDocument>(
            queryDefinition,
            docs => docs
                .Where(doc => CosmosRawJson.EqualsString(doc, "token", trimmedToken) &&
                              !CosmosRawJson.EqualsString(doc, "userId", activeUserPartition) &&
                              CosmosRawJson.EqualsBoolean(doc, "isActive", true))
                .ToList());

        var otherUserDocs = await _dbContext.PushDevices.QueryAsync(query, cancellationToken);
        var deactivatedCount = 0;

        foreach (var doc in otherUserDocs)
        {
            var domain = doc.ToDomain();
            domain.Deactivate(nowUtc);
            await UpsertAsync(domain, cancellationToken);
            deactivatedCount++;
        }

        return deactivatedCount;
    }
}
