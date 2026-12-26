using System.Net;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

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

    public async Task<long> GetTokenOwnershipVersionAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return 0L;
        }

        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);
        var ownerDoc = await ReadTokenOwnerAsync(token, cancellationToken);
        return ownerDoc?.OwnershipVersion ?? 0L;
    }

    public Task<PushDeviceRegistration> ClaimAndUpsertAsync(
        PushDeviceRegistration registration,
        CancellationToken cancellationToken = default) =>
        ClaimAndUpsertAsync(registration, expectedOwnershipVersion: null, cancellationToken);

    public async Task<PushDeviceRegistration> ClaimAndUpsertAsync(
        PushDeviceRegistration registration,
        long? expectedOwnershipVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registration);
        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);

        var activeUserPartition = registration.UserId.ToString("D");
        var (previousOwnerUserId, claimedVersion, _) = await ClaimTokenOwnershipAtomicallyAsync(
            registration.Token,
            activeUserPartition,
            expectedOwnershipVersion,
            registration.UpdatedAtUtc,
            cancellationToken);

        // Best-effort deactivation of the previous owner's user-partition document,
        // fenced by claimedVersion + ETag so a stale request can never deactivate a newer owner's registration.
        if (!string.IsNullOrWhiteSpace(previousOwnerUserId) &&
            !string.Equals(previousOwnerUserId, activeUserPartition, StringComparison.Ordinal) &&
            Guid.TryParse(previousOwnerUserId, out var prevUserId) &&
            prevUserId != Guid.Empty)
        {
            await TryDeactivateUserDocumentIfVersionAsync(
                prevUserId,
                registration.Token,
                maxAllowedVersion: claimedVersion,
                strictLess: true,
                registration.UpdatedAtUtc,
                cancellationToken);
        }

        // Deactivate any other user registrations strictly older than claimedVersion (including legacy docs without a version).
        await DeactivateOtherUsersOlderThanVersionAsync(
            registration.Token,
            registration.UserId,
            claimedVersion,
            registration.UpdatedAtUtc,
            cancellationToken);

        // Before activating our own user document, confirm our account still owns the active lease.
        if (!await IsLeaseActiveForOwnerAsync(registration.Token, activeUserPartition, cancellationToken))
        {
            await TryDeactivateUserDocumentIfVersionAsync(
                registration.UserId,
                registration.Token,
                maxAllowedVersion: claimedVersion,
                strictLess: false,
                registration.UpdatedAtUtc,
                cancellationToken);

            var currentDoc = await GetByTokenAsync(registration.UserId, registration.Token, cancellationToken);
            if (currentDoc is not null)
            {
                return currentDoc;
            }

            registration.Deactivate(registration.UpdatedAtUtc);
            return registration;
        }

        // Persist the user's registration document guarded by claimedVersion + ETag.
        var (saved, applied) = await TryUpsertUserRegistrationWithVersionGuardAsync(
            registration,
            claimedVersion,
            cancellationToken);

        if (!applied)
        {
            return saved;
        }

        // Re-verify the lease after writing in case another account claimed ownership concurrently.
        if (!await IsLeaseActiveForOwnerAsync(registration.Token, activeUserPartition, cancellationToken))
        {
            await TryDeactivateUserDocumentIfVersionAsync(
                registration.UserId,
                registration.Token,
                maxAllowedVersion: claimedVersion,
                strictLess: false,
                registration.UpdatedAtUtc,
                cancellationToken);

            var currentDoc = await GetByTokenAsync(registration.UserId, registration.Token, cancellationToken);
            if (currentDoc is not null)
            {
                return currentDoc;
            }

            saved.Deactivate(registration.UpdatedAtUtc);
            return saved;
        }

        return saved;
    }

    public async Task<bool> DeactivateByTokenAsync(
        Guid userId,
        string token,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        var (releasedLease, observedVersion) = await ReleaseTokenOwnershipIfOwnedAsync(
            token,
            userId.ToString("D"),
            nowUtc,
            cancellationToken);

        var deactivatedUserDoc = await TryDeactivateUserDocumentIfVersionAsync(
            userId,
            token,
            maxAllowedVersion: observedVersion ?? long.MaxValue,
            strictLess: false,
            nowUtc,
            cancellationToken);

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

        var activeUserPartition = activeUserId.ToString("D");
        var ownerDoc = await ReadTokenOwnerAsync(token, cancellationToken);
        if (ownerDoc is not null)
        {
            if (!ownerDoc.IsActive ||
                !string.Equals(ownerDoc.OwnerUserId, activeUserPartition, StringComparison.Ordinal))
            {
                return 0;
            }

            return await DeactivateOtherUsersOlderThanVersionAsync(
                token,
                activeUserId,
                ownerDoc.OwnershipVersion ?? long.MaxValue,
                nowUtc,
                cancellationToken);
        }

        return await DeactivateOtherUsersOlderThanVersionAsync(
            token,
            activeUserId,
            claimedVersion: 1L,
            nowUtc,
            cancellationToken);
    }

    private async Task<int> DeactivateOtherUsersOlderThanVersionAsync(
        string token,
        Guid activeUserId,
        long claimedVersion,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || activeUserId == Guid.Empty)
        {
            return 0;
        }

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
            if (!string.IsNullOrEmpty(doc.OwnerUserId) ||
                (doc.OwnershipVersion ?? 0L) >= claimedVersion ||
                !Guid.TryParse(doc.UserId, out var otherUserId) ||
                otherUserId == Guid.Empty)
            {
                continue;
            }

            if (await TryDeactivateUserDocumentIfVersionAsync(
                    otherUserId,
                    trimmedToken,
                    maxAllowedVersion: claimedVersion,
                    strictLess: true,
                    nowUtc,
                    cancellationToken))
            {
                deactivatedCount++;
            }
        }

        return deactivatedCount;
    }

    private async Task<(string? PreviousOwnerUserId, long OwnershipVersion, string? ClaimedEtag)> ClaimTokenOwnershipAtomicallyAsync(
        string token,
        string newOwnerUserId,
        long? expectedOwnershipVersion,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (expectedOwnershipVersion is null or < 0)
        {
            throw new InvalidPushDeviceException("A non-negative ownership version is required to claim a push token.");
        }

        var (ownerId, ownerPartition) = BuildTokenOwnerKeys(token);

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var existing = await _dbContext.PushDevices.ReadItemAsync(ownerId, ownerPartition, cancellationToken);
            var currentVersion = existing?.OwnershipVersion ?? 0L;
            if (currentVersion != expectedOwnershipVersion.Value)
            {
                throw new ConcurrencyConflictException(
                    $"Push device token ownership version mismatch. Expected {expectedOwnershipVersion.Value}, actual {currentVersion}.");
            }

            var previousOwner = existing is { IsActive: true } ? existing.OwnerUserId : null;
            var nextVersion = checked(currentVersion + 1L);

            var nextDoc = new PushDeviceDocument
            {
                Id = ownerId,
                UserId = ownerPartition,
                OwnerUserId = newOwnerUserId,
                OwnershipVersion = nextVersion,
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

                return (previousOwner, nextVersion, persisted.ETag);
            }
            catch (CosmosException ex) when (CanRetryOwnershipConflict(ex, attempt))
            {
                // Competing registration or logout updated the single token-owner lease; retry with fresh ETag
                // (when expectedOwnershipVersion is set, the next iteration will re-check the version and fail with 409).
            }
        }
    }

    private async Task<(bool Released, long? ObservedLeaseVersion)> ReleaseTokenOwnershipIfOwnedAsync(
        string token,
        string ownerUserId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(ownerUserId))
        {
            return (false, null);
        }

        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);
        var (ownerId, ownerPartition) = BuildTokenOwnerKeys(token);

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var existing = await _dbContext.PushDevices.ReadItemAsync(ownerId, ownerPartition, cancellationToken);
            if (existing is null)
            {
                // No lease exists yet (e.g. an in-flight POST was paused before writing):
                // create an inactive tombstone lease at version 1 so stale POSTs carrying version 0 are rejected.
                var inactiveDoc = new PushDeviceDocument
                {
                    Id = ownerId,
                    UserId = ownerPartition,
                    OwnerUserId = ownerUserId,
                    OwnershipVersion = 1L,
                    Token = token.Trim(),
                    IsActive = false,
                    CreatedAtUtc = nowUtc,
                    UpdatedAtUtc = nowUtc
                };

                try
                {
                    await _dbContext.PushDevices.CreateItemAsync(inactiveDoc, ownerPartition, cancellationToken);
                    return (true, 1L);
                }
                catch (CosmosException ex) when (CanRetryOwnershipConflict(ex, attempt))
                {
                    // A concurrent POST created the lease first; re-read and release it on the next iteration.
                    continue;
                }
            }

            if (existing.IsActive && !string.Equals(existing.OwnerUserId, ownerUserId, StringComparison.Ordinal))
            {
                // Another account currently owns the active token; never release or mutate their lease.
                return (false, existing.OwnershipVersion);
            }

            var nextVersion = checked((existing.OwnershipVersion ?? 0L) + 1L);
            existing.OwnerUserId = ownerUserId;
            existing.IsActive = false;
            existing.OwnershipVersion = nextVersion;
            existing.UpdatedAtUtc = nowUtc;

            try
            {
                await _dbContext.PushDevices.ReplaceItemAsync(
                    existing,
                    ownerId,
                    ownerPartition,
                    ifMatchEtag: existing.ETag,
                    cancellationToken: cancellationToken);
                return (true, nextVersion);
            }
            catch (CosmosException ex) when (CanRetryOwnershipConflict(ex, attempt))
            {
                // Re-read lease before retrying release.
            }
        }
    }

    private async Task<(PushDeviceRegistration Registration, bool Applied)> TryUpsertUserRegistrationWithVersionGuardAsync(
        PushDeviceRegistration registration,
        long claimedVersion,
        CancellationToken cancellationToken)
    {
        var partitionKey = registration.UserId.ToString("D");

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var existingDoc = await _dbContext.PushDevices.ReadItemAsync(registration.Id, partitionKey, cancellationToken);
            if (existingDoc is not null && !string.IsNullOrEmpty(existingDoc.OwnerUserId))
            {
                existingDoc = null;
            }

            if (existingDoc is not null && (existingDoc.OwnershipVersion ?? 0L) > claimedVersion)
            {
                return (existingDoc.ToDomain(), Applied: false);
            }

            var nextDoc = PushDeviceDocument.FromDomain(registration);
            nextDoc.OwnershipVersion = claimedVersion;
            if (existingDoc is not null)
            {
                nextDoc.CreatedAtUtc = existingDoc.CreatedAtUtc;
            }

            try
            {
                var persisted = existingDoc is null
                    ? await _dbContext.PushDevices.CreateItemAsync(nextDoc, partitionKey, cancellationToken)
                    : await _dbContext.PushDevices.ReplaceItemAsync(
                        nextDoc,
                        registration.Id,
                        partitionKey,
                        ifMatchEtag: existingDoc.ETag,
                        cancellationToken: cancellationToken);

                return (persisted.ToDomain(), Applied: true);
            }
            catch (CosmosException ex) when (CanRetryOwnershipConflict(ex, attempt))
            {
                // Concurrent update to this user's registration document; re-read and re-evaluate fencing version.
            }
        }
    }

    private async Task<bool> TryDeactivateUserDocumentIfVersionAsync(
        Guid userId,
        string token,
        long maxAllowedVersion,
        bool strictLess,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);

        var id = PushDeviceRegistration.BuildId(userId, token);
        var partitionKey = userId.ToString("D");

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var existingDoc = await _dbContext.PushDevices.ReadItemAsync(id, partitionKey, cancellationToken);
            if (existingDoc is null || !string.IsNullOrEmpty(existingDoc.OwnerUserId))
            {
                return false;
            }

            var docVersion = existingDoc.OwnershipVersion ?? 0L;
            var canDeactivate = strictLess ? docVersion < maxAllowedVersion : docVersion <= maxAllowedVersion;
            if (!canDeactivate)
            {
                return false;
            }

            if (!existingDoc.IsActive)
            {
                return true;
            }

            existingDoc.IsActive = false;
            existingDoc.UpdatedAtUtc = nowUtc;
            if (!strictLess)
            {
                existingDoc.OwnershipVersion = Math.Max(docVersion, maxAllowedVersion);
            }

            try
            {
                await _dbContext.PushDevices.ReplaceItemAsync(
                    existingDoc,
                    id,
                    partitionKey,
                    ifMatchEtag: existingDoc.ETag,
                    cancellationToken: cancellationToken);
                return true;
            }
            catch (CosmosException ex) when (CanRetryOwnershipConflict(ex, attempt))
            {
                // Document was modified concurrently (e.g., winner upgraded its version); re-read and re-check guard.
            }
        }
    }

    private async Task<bool> IsLeaseActiveForOwnerAsync(
        string token,
        string expectedOwnerUserId,
        CancellationToken cancellationToken)
    {
        var latestOwner = await ReadTokenOwnerAsync(token, cancellationToken);
        return latestOwner is { IsActive: true } &&
               string.Equals(latestOwner.OwnerUserId, expectedOwnerUserId, StringComparison.Ordinal);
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
