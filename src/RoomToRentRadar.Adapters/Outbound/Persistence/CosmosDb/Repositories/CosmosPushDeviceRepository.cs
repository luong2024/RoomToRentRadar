using System.Net;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosPushDeviceRepository : IPushDeviceRepository
{
    private const int MaxOwnershipConcurrencyRetries = 30;
    private const string TokenOwnerPartitionPrefix = "__token_owner__:";
    private const string TokenOwnerIdPrefix = "token-owner:";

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
        var registrations = docs
            .Where(d => string.IsNullOrEmpty(d.OwnerUserId))
            .Select(d => d.ToDomain())
            .OrderByDescending(d => d.UpdatedAtUtc)
            .ToList();

        if (!activeOnly || registrations.Count == 0)
        {
            return registrations;
        }

        // Verify each active device against its authoritative single-owner lease document so
        // concurrent registrations across accounts can never cause cross-account push delivery (P1).
        var verified = new List<PushDeviceRegistration>(registrations.Count);
        foreach (var registration in registrations)
        {
            var ownerDoc = await ReadTokenOwnerAsync(registration.Token, cancellationToken);
            if (ownerDoc is null)
            {
                // Legacy registration created before token-owner leases existed.
                verified.Add(registration);
                continue;
            }

            if (ownerDoc.IsActive &&
                string.Equals(ownerDoc.OwnerUserId, partitionKey, StringComparison.Ordinal))
            {
                verified.Add(registration);
            }
        }

        return verified;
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
        return doc is null || !string.IsNullOrEmpty(doc.OwnerUserId) ? null : doc.ToDomain();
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

    public async Task<PushDeviceRegistration> ClaimAndUpsertAsync(
        PushDeviceRegistration registration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registration);
        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);

        var activeUserPartition = registration.UserId.ToString("D");
        var (previousOwnerUserId, claimedOwnerEtag) = await ClaimTokenOwnershipAtomicallyAsync(
            registration.Token,
            activeUserPartition,
            registration.UpdatedAtUtc,
            cancellationToken);

        // Best-effort deactivation of the previous owner's user-partition document.
        if (!string.IsNullOrWhiteSpace(previousOwnerUserId) &&
            !string.Equals(previousOwnerUserId, activeUserPartition, StringComparison.Ordinal) &&
            Guid.TryParse(previousOwnerUserId, out var prevUserId) &&
            prevUserId != Guid.Empty)
        {
            await DeactivateUserDocumentOnlyAsync(prevUserId, registration.Token, registration.UpdatedAtUtc, cancellationToken);
        }

        // Also deactivate any legacy active registrations for other users that predate token-owner leases.
        await DeactivateTokenForOtherUsersAsync(registration.Token, registration.UserId, registration.UpdatedAtUtc, cancellationToken);

        // Persist the winning user's registration document.
        var saved = await UpsertAsync(registration, cancellationToken);

        // Guard against a newer concurrent winner that claimed the lease while we were writing the user doc.
        var latestOwner = await ReadTokenOwnerAsync(registration.Token, cancellationToken);
        if (latestOwner is not null &&
            (!string.Equals(latestOwner.ETag, claimedOwnerEtag, StringComparison.Ordinal) &&
             (!latestOwner.IsActive || !string.Equals(latestOwner.OwnerUserId, activeUserPartition, StringComparison.Ordinal))))
        {
            await DeactivateUserDocumentOnlyAsync(registration.UserId, registration.Token, registration.UpdatedAtUtc, cancellationToken);
        }

        return saved;
    }

    public async Task<bool> DeactivateByTokenAsync(
        Guid userId,
        string token,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        var deactivatedUserDoc = await DeactivateUserDocumentOnlyAsync(userId, token, nowUtc, cancellationToken);
        var releasedLease = await ReleaseTokenOwnershipIfOwnedAsync(token, userId.ToString("D"), nowUtc, cancellationToken);
        return deactivatedUserDoc || releasedLease;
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
            "SELECT * FROM c WHERE c.token = @token AND c.userId != @activeUserId AND c.isActive = true AND NOT IS_DEFINED(c.ownerUserId)")
            .WithParameter("@token", trimmedToken)
            .WithParameter("@activeUserId", activeUserPartition);

        var query = new CosmosReadQuery<PushDeviceDocument>(
            queryDefinition,
            docs => docs
                .Where(doc => CosmosRawJson.EqualsString(doc, "token", trimmedToken) &&
                              !CosmosRawJson.EqualsString(doc, "userId", activeUserPartition) &&
                              CosmosRawJson.EqualsBoolean(doc, "isActive", true) &&
                              !CosmosRawJson.IsDefined(doc, "ownerUserId"))
                .ToList());

        var otherUserDocs = await _dbContext.PushDevices.QueryAsync(query, cancellationToken);
        var deactivatedCount = 0;

        foreach (var doc in otherUserDocs)
        {
            if (!string.IsNullOrEmpty(doc.OwnerUserId))
            {
                continue;
            }

            var domain = doc.ToDomain();
            domain.Deactivate(nowUtc);
            await UpsertAsync(domain, cancellationToken);
            deactivatedCount++;
        }

        return deactivatedCount;
    }

    private async Task<(string? PreviousOwnerUserId, string? ClaimedEtag)> ClaimTokenOwnershipAtomicallyAsync(
        string token,
        string newOwnerUserId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var (ownerId, ownerPartition) = BuildTokenOwnerKeys(token);

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var existing = await _dbContext.PushDevices.ReadItemAsync(ownerId, ownerPartition, cancellationToken);
            var previousOwner = existing is { IsActive: true } ? existing.OwnerUserId : null;

            var nextDoc = new PushDeviceDocument
            {
                Id = ownerId,
                UserId = ownerPartition,
                OwnerUserId = newOwnerUserId,
                Token = token.Trim(),
                IsActive = true,
                CreatedAtUtc = existing?.CreatedAtUtc ?? nowUtc,
                UpdatedAtUtc = nowUtc
            };

            try
            {
                var persisted = existing is null
                    ? await _dbContext.PushDevices.CreateItemAsync(nextDoc, ownerPartition, cancellationToken)
                    : await _dbContext.PushDevices.ReplaceItemAsync(
                        nextDoc,
                        ownerId,
                        ownerPartition,
                        ifMatchEtag: existing.ETag,
                        cancellationToken: cancellationToken);

                return (previousOwner, persisted.ETag);
            }
            catch (CosmosException ex) when (CanRetryOwnershipConflict(ex, attempt))
            {
                // Competing registration updated the single token-owner lease; retry with fresh ETag.
            }
        }
    }

    private async Task<bool> ReleaseTokenOwnershipIfOwnedAsync(
        string token,
        string ownerUserId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(ownerUserId))
        {
            return false;
        }

        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);
        var (ownerId, ownerPartition) = BuildTokenOwnerKeys(token);

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var existing = await _dbContext.PushDevices.ReadItemAsync(ownerId, ownerPartition, cancellationToken);
            if (existing is null || !string.Equals(existing.OwnerUserId, ownerUserId, StringComparison.Ordinal))
            {
                return false;
            }

            if (!existing.IsActive)
            {
                return true;
            }

            existing.IsActive = false;
            existing.UpdatedAtUtc = nowUtc;

            try
            {
                await _dbContext.PushDevices.ReplaceItemAsync(
                    existing,
                    ownerId,
                    ownerPartition,
                    ifMatchEtag: existing.ETag,
                    cancellationToken: cancellationToken);
                return true;
            }
            catch (CosmosException ex) when (CanRetryOwnershipConflict(ex, attempt))
            {
                // Re-read lease before retrying release.
            }
        }
    }

    private async Task<bool> DeactivateUserDocumentOnlyAsync(
        Guid userId,
        string token,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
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

    private async Task<PushDeviceDocument?> ReadTokenOwnerAsync(string token, CancellationToken cancellationToken)
    {
        var (ownerId, ownerPartition) = BuildTokenOwnerKeys(token);
        return await _dbContext.PushDevices.ReadItemAsync(ownerId, ownerPartition, cancellationToken);
    }

    private static (string Id, string PartitionKey) BuildTokenOwnerKeys(string token)
    {
        var hash = PushDeviceRegistration.ComputeTokenHash(token);
        return ($"{TokenOwnerIdPrefix}{hash}", $"{TokenOwnerPartitionPrefix}{hash}");
    }

    private static bool CanRetryOwnershipConflict(CosmosException ex, int attempt) =>
        attempt < MaxOwnershipConcurrencyRetries &&
        ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict or HttpStatusCode.NotFound;
}
