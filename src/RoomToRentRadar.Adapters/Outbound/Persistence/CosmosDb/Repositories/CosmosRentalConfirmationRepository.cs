using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Routing;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RentalConfirmations;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosRentalConfirmationRepository(
    ICosmosDbContext context, TimeProvider clock,
    IOptionsMonitor<RentalConfirmationRoutingOptions>? routingOptions = null)
    : IRentalConfirmationRepository, IRentalConfirmationCallQueue
{
    private const string RequestKind = "request";
    private const string ReservationKind = "reservation";
    private const string ReceiptKind = "receipt";
    private const string RetryableKind = "retryable";
    private const string ClosedKind = "closed";
    private const string CleanupKind = "cleanup";
    private const string CallWorkKind = "callWork";
    private const int ClaimCandidateLimit = 20;
    private static readonly TimeSpan CallLeaseDuration = TimeSpan.FromMinutes(2);
    private ICosmosContainer<RentalConfirmationDocument> Container => context.RentalConfirmations;

    public async Task<StoredRentalConfirmation?> FindAsync(Guid userId, Guid requestId, CancellationToken cancellationToken)
    {
        var document = await Container.ReadItemAsync(requestId.ToString("N"), userId.ToString("N"), cancellationToken);
        return document?.Request is { } request ? new(request, document.ETag) : null;
    }

    public async Task<IReadOnlyList<RentalConfirmationRequest>> ListAsync(
        Guid userId, long? beforeCreatedAt, string? beforeId, int limit, CancellationToken cancellationToken)
    {
        var before = beforeCreatedAt is { } ticks ? SortKey(ticks, beforeId!) : null;
        var condition = before is null ? "" : " AND c.sortKey < @before";
        var definition = new QueryDefinition($"SELECT TOP @limit * FROM c WHERE c.kind = @kind{condition} ORDER BY c.sortKey DESC")
            .WithParameter("@kind", RequestKind).WithParameter("@limit", limit);
        if (before is not null)
            definition.WithParameter("@before", before);
        var query = new CosmosReadQuery<RentalConfirmationDocument>(definition, documents => documents
            .Where(doc => (string?)doc["kind"] == RequestKind &&
                (before is null || string.CompareOrdinal((string?)doc["sortKey"], before) < 0))
            .OrderByDescending(doc => (string?)doc["sortKey"], StringComparer.Ordinal).Take(limit).ToArray(),
            userId.ToString("N"));
        var results = await Container.QueryAsync(query, cancellationToken);
        return results.Select(document => document.Request!).ToArray();
    }

    public async Task<RentalSubmission?> FindSubmissionAsync(Guid userId, string id, CancellationToken cancellationToken)
    {
        var partition = userId.ToString("N");
        var document = await Container.ReadItemAsync(id, partition, cancellationToken);
        if (document?.Kind == ReservationKind && document.DueAt <= clock.GetUtcNow().UtcTicks)
        {
            await RetireAsync(document, cancellationToken);
            document = await Container.ReadItemAsync(id, partition, cancellationToken);
        }

        return document is null ? null : MapSubmission(document);
    }

    public async Task<RentalSubmission> ReserveAsync(
        Guid userId, string id, string fingerprint, string? blobKey, DateTimeOffset expiresAt,
        CancellationToken cancellationToken)
    {
        var document = new RentalConfirmationDocument
        {
            Id = id, UserId = userId.ToString("N"), Kind = ReservationKind, Fingerprint = fingerprint,
            BlobKey = blobKey, DueAt = expiresAt.UtcTicks
        };
        try
        {
            var reserved = await Container.CreateItemAsync(document, document.UserId, cancellationToken);
            return MapSubmission(reserved);
        }
        catch (CosmosException exception) when (exception.StatusCode == HttpStatusCode.Conflict)
        {
            var existing = await FindSubmissionAsync(userId, id, cancellationToken);
            if (existing is { CanRetry: true } && existing.Fingerprint == fingerprint)
            {
                try
                {
                    var reserved = await Container.ReplaceItemAsync(
                        document, id, document.UserId, existing.ETag, cancellationToken);
                    return MapSubmission(reserved);
                }
                catch (CosmosException raced) when (raced.StatusCode == HttpStatusCode.PreconditionFailed)
                {
                    existing = await FindSubmissionAsync(userId, id, cancellationToken);
                }
            }

            if (existing?.Fingerprint.Length == 0)
                throw new RentalConfirmationException(409, "submission_closed");
            if (existing is not null && existing.Fingerprint != fingerprint)
                throw new RentalConfirmationException(409, "idempotency_key_reused");
            if (existing?.Result is not null)
                return existing;
            throw new RentalConfirmationException(409, "submission_in_progress");
        }
    }

    public async Task<RentalConfirmationRequest?> CloseSubmissionAsync(
        Guid userId, string id, CancellationToken cancellationToken)
    {
        var partition = userId.ToString("N");
        // A closed key must remain claimed so a delayed upload cannot create a new reservation.
        var closed = new RentalConfirmationDocument { Id = id, UserId = partition, Kind = ClosedKind, Fingerprint = "" };
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var existing = await FindSubmissionAsync(userId, id, cancellationToken);
            if (existing?.Result is { } result)
                return result;
            if (existing?.Fingerprint == closed.Fingerprint)
                return null;
            if (existing is { CanRetry: false })
                break;

            try
            {
                if (existing is null)
                    await Container.CreateItemAsync(closed, partition, cancellationToken);
                else
                    await Container.ReplaceItemAsync(closed, id, partition, existing.ETag, cancellationToken);
                return null;
            }
            catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
            {
                // Re-read the winner before reporting that the key was closed.
            }
        }
        throw new RentalConfirmationException(409, "submission_in_progress");
    }

    public Task<bool> CommitAsync(
        RentalSubmission submission, RentalConfirmationRequest request, StoredRentalConfirmation? previous,
        CancellationToken cancellationToken)
    {
        var partition = request.UserId.ToString("N");
        var id = request.RequestId.ToString("N");
        var document = new RentalConfirmationDocument
        {
            Id = id, UserId = partition, Kind = RequestKind, Request = request,
            SortKey = SortKey(request.CreatedAt.UtcTicks, id)
        };
        var receipt = new RentalConfirmationDocument
        {
            Id = submission.Id, UserId = partition, Kind = ReceiptKind,
            Fingerprint = submission.Fingerprint, Request = request
        };
        // Check the reservation first so a timed-out writer can never publish after it has been retired.
        var operations = new List<CosmosBatchOperation<RentalConfirmationDocument>>
        {
            CosmosBatchOperation<RentalConfirmationDocument>.Replace(submission.Id, receipt, submission.ETag),
            previous is null
                ? CosmosBatchOperation<RentalConfirmationDocument>.Create(id, document)
                : CosmosBatchOperation<RentalConfirmationDocument>.Replace(id, document, previous.ETag)
        };
        if (routingOptions?.CurrentValue.QueueNewSubmissions == true &&
            request.Status == RentalConfirmationRequest.PendingConfirmation)
        {
            var work = new RentalConfirmationDocument
            {
                Id = FormattableString.Invariant($"call:{id}:{request.SubmissionVersion}"),
                UserId = partition,
                Kind = CallWorkKind,
                DueAt = request.SubmittedAt.UtcTicks,
                CallWork = new(request.RequestId, request.SubmissionVersion)
            };
            operations.Add(CosmosBatchOperation<RentalConfirmationDocument>.Create(work.Id, work));
        }
        if (previous is not null && previous.Request.Contract.BlobKey != request.Contract.BlobKey)
        {
            var cleanup = CreateCleanup(partition, previous.Request.Contract.BlobKey, clock.GetUtcNow().AddHours(24).UtcTicks);
            operations.Add(CosmosBatchOperation<RentalConfirmationDocument>.Create(cleanup.Id, cleanup));
        }
        return TryBatchAsync(partition, operations, cancellationToken);
    }

    public async Task<RentalConfirmationCallLease?> ClaimNextAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = clock.GetUtcNow().UtcTicks;
        var definition = new QueryDefinition(
            "SELECT TOP @limit * FROM c WHERE c.kind = @kind AND c.dueAt <= @now ORDER BY c.dueAt")
            .WithParameter("@limit", ClaimCandidateLimit).WithParameter("@kind", CallWorkKind).WithParameter("@now", now);
        var query = new CosmosReadQuery<RentalConfirmationDocument>(definition, documents => documents
            .Where(doc => (string?)doc["kind"] == CallWorkKind && (long?)doc["dueAt"] <= now)
            .OrderBy(doc => (long?)doc["dueAt"]).Take(ClaimCandidateLimit).ToArray());
        var candidates = await Container.QueryAsync(query, cancellationToken);

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (candidate.CallWork is not { } work || string.IsNullOrEmpty(candidate.ETag) ||
                !Guid.TryParseExact(candidate.UserId, "N", out var userId))
                continue;

            var expiresAt = clock.GetUtcNow().Add(CallLeaseDuration);
            try
            {
                var claimed = await Container.ReplaceItemAsync(candidate with { DueAt = expiresAt.UtcTicks },
                    candidate.Id, candidate.UserId, candidate.ETag, cancellationToken);
                return new(claimed.Id, userId, work, expiresAt, claimed.ETag);
            }
            catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
            {
                // A competing worker already changed the item.
            }
        }

        return null;
    }

    public async Task AbandonAsync(Guid userId, RentalSubmission submission, CancellationToken cancellationToken)
    {
        var document = await Container.ReadItemAsync(submission.Id, userId.ToString("N"), cancellationToken);
        if (document?.Kind == ReservationKind && document.ETag == submission.ETag)
            await RetireAsync(document, cancellationToken);
    }

    internal async Task<int> ReconcileAsync(IRentalContractStorage storage, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcTicks;
        var definition = new QueryDefinition(
            "SELECT TOP 100 * FROM c WHERE (c.kind = 'reservation' OR c.kind = 'cleanup') AND c.dueAt <= @now ORDER BY c.dueAt")
            .WithParameter("@now", now);
        var due = await Container.QueryAsync(new CosmosReadQuery<RentalConfirmationDocument>(definition,
            documents => documents.Where(doc => (long?)doc["dueAt"] <= now &&
                    (string?)doc["kind"] is ReservationKind or CleanupKind)
                .OrderBy(doc => (long?)doc["dueAt"]).Take(100).ToArray()), cancellationToken);
        var deferred = 0;
        foreach (var document in due)
        {
            if (document.Kind == ReservationKind)
            {
                await RetireAsync(document, cancellationToken);
                continue;
            }

            try
            {
                await storage.DeleteAsync(document.BlobKey!, cancellationToken);
            }
            catch (RentalConfirmationException exception) when (exception.Code == "storage_unavailable")
            {
                var retry = document with { DueAt = clock.GetUtcNow().AddMinutes(15).UtcTicks };
                await TryBatchAsync(document.UserId,
                    [CosmosBatchOperation<RentalConfirmationDocument>.Replace(document.Id, retry, document.ETag)],
                    cancellationToken);
                deferred++;
                continue;
            }
            await Container.DeleteItemAsync(document.Id, document.UserId, cancellationToken);
        }
        return deferred;
    }

    private Task<bool> RetireAsync(RentalConfirmationDocument document, CancellationToken cancellationToken)
    {
        var retryable = document with { Kind = RetryableKind, DueAt = null, BlobKey = null };
        var operations = new List<CosmosBatchOperation<RentalConfirmationDocument>>
        {
            CosmosBatchOperation<RentalConfirmationDocument>.Replace(document.Id, retryable, document.ETag)
        };
        if (document.BlobKey is not null)
        {
            // Give any already-issued upload time to settle before deleting its unique object.
            var cleanup = CreateCleanup(document.UserId, document.BlobKey,
                new DateTimeOffset(document.DueAt!.Value, TimeSpan.Zero).AddHours(1).UtcTicks);
            operations.Add(CosmosBatchOperation<RentalConfirmationDocument>.Create(cleanup.Id, cleanup));
        }
        return TryBatchAsync(document.UserId, operations, cancellationToken);
    }

    private async Task<bool> TryBatchAsync(
        string partition, IReadOnlyList<CosmosBatchOperation<RentalConfirmationDocument>> operations,
        CancellationToken cancellationToken)
    {
        try
        {
            await Container.ExecuteTransactionalBatchAsync(partition, operations, cancellationToken);
            return true;
        }
        catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.Conflict
            or HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    private static RentalConfirmationDocument CreateCleanup(string userId, string blobKey, long dueAt) =>
        new() { Id = $"cleanup:{blobKey}", UserId = userId, Kind = CleanupKind, BlobKey = blobKey, DueAt = dueAt };

    private static RentalSubmission MapSubmission(RentalConfirmationDocument document)
    {
        if ((document.Kind is ReservationKind or RetryableKind) && string.IsNullOrEmpty(document.ETag))
            throw new RentalConfirmationException(503, "storage_unavailable");
        return new(document.Id, document.Fingerprint!, document.BlobKey, document.ETag, document.Request,
            document.Kind == RetryableKind);
    }

    private static string SortKey(long ticks, string id) => FormattableString.Invariant($"{ticks:D19}:{id}");
}
