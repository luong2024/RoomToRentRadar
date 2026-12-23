using System.Net;
using Microsoft.Azure.Cosmos;
using Newtonsoft.Json.Linq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed partial class CosmosRentalConfirmationRepository
{
    private const string NotificationKind = "notification";
    private const int WorkspacePageSize = 20;

    public async Task<StoredRentalConfirmation?> FindReviewAsync(
        Guid reviewer, Guid requestId, IReadOnlyList<string> rooms, CancellationToken token)
    {
        var rows = await Container.QueryAsync(WorkspaceQuery(RequestKind, reviewer, rooms, id: requestId.ToString("N")), token);
        return rows.SingleOrDefault() is { Request: { } request } document ? new(request, document.ETag) : null;
    }

    public async Task<RentalWorkspacePage<StoredRentalConfirmation>> ListReviewsAsync(
        Guid reviewer, IReadOnlyList<string> rooms, string? cursor, CancellationToken token)
    {
        var rows = await Container.QueryAsync(WorkspaceQuery(RequestKind, reviewer, rooms, cursor: cursor), token);
        return Page(rows, document => new StoredRentalConfirmation(document.Request!, document.ETag));
    }

    public Task<bool> SaveDecisionAsync(StoredRentalConfirmation previous, RentalConfirmationRequest decided, CancellationToken token)
    {
        var request = RequestDocument(decided);
        var notification = NotificationDocument(decided, decided.UserId, RentalInboxItem.DecisionRecorded, decided.DecisionAt!.Value);
        return TryBatchAsync(request.UserId,
            [CosmosBatchOperation<RentalConfirmationDocument>.Replace(request.Id, request, previous.ETag),
             CosmosBatchOperation<RentalConfirmationDocument>.Create(notification.Id, notification)], token);
    }

    public async Task<RentalWorkspacePage<StoredRentalConfirmation>> ListAssignmentCandidatesAsync(string? cursor, CancellationToken token)
    {
        var definition = new QueryDefinition(
            "SELECT TOP @limit * FROM c WHERE c.kind = @kind AND " +
            "(c.status IN (@pending, @waiting) OR (NOT IS_DEFINED(c.status) AND " +
            "(c.request.Status = @pending OR c.request.status = @pending)))" +
            (cursor is null ? "" : " AND c.sortKey < @cursor") + " ORDER BY c.sortKey DESC")
            .WithParameter("@limit", WorkspacePageSize + 1).WithParameter("@kind", RequestKind)
            .WithParameter("@pending", RentalConfirmationRequest.PendingConfirmation)
            .WithParameter("@waiting", RentalConfirmationRequest.AwaitingAssignment);
        if (cursor is not null)
            definition.WithParameter("@cursor", cursor);

        var query = new CosmosReadQuery<RentalConfirmationDocument>(definition, documents => documents
            .Where(doc => (string?)doc["kind"] == RequestKind &&
                ((string?)doc["status"] is RentalConfirmationRequest.PendingConfirmation or RentalConfirmationRequest.AwaitingAssignment ||
                    doc["status"] is null && doc["request"] is JObject request &&
                    (string?)(request["Status"] ?? request["status"]) == RentalConfirmationRequest.PendingConfirmation) &&
                (cursor is null || string.CompareOrdinal((string?)doc["sortKey"], cursor) < 0))
            .OrderByDescending(doc => (string?)doc["sortKey"], StringComparer.Ordinal)
            .Take(WorkspacePageSize + 1).ToArray());
        var rows = await Container.QueryAsync(query, token);
        return Page(rows, document => new StoredRentalConfirmation(document.Request!, document.ETag));
    }

    public async Task<bool> SaveAssignmentAsync(
        StoredRentalConfirmation previous, RentalConfirmationRequest reassigned, DateTimeOffset now, CancellationToken token)
    {
        var request = RequestDocument(reassigned);
        var operations = new List<CosmosBatchOperation<RentalConfirmationDocument>>
        {
            CosmosBatchOperation<RentalConfirmationDocument>.Replace(request.Id, request, previous.ETag)
        };
        if (previous.Request.ReviewerId != reassigned.ReviewerId)
        {
            var noticeId = NotificationId(reassigned, RentalInboxItem.ReviewRequested);
            var existing = await Container.ReadItemAsync(noticeId, request.UserId, token);
            if (reassigned.ReviewerId is { } reviewer)
            {
                var notice = NotificationDocument(reassigned, reviewer, RentalInboxItem.ReviewRequested, now);
                operations.Add(existing is null
                    ? CosmosBatchOperation<RentalConfirmationDocument>.Create(noticeId, notice)
                    : CosmosBatchOperation<RentalConfirmationDocument>.Replace(noticeId, notice));
            }
            else if (existing is not null)
                operations.Add(CosmosBatchOperation<RentalConfirmationDocument>.Delete(noticeId));
        }

        return await TryBatchAsync(request.UserId, operations, token);
    }

    public async Task<RentalWorkspacePage<RentalInboxItem>> ListInboxAsync(
        Guid recipient, IReadOnlyList<string>? rooms, string? cursor, CancellationToken token)
    {
        var rows = await Container.QueryAsync(WorkspaceQuery(NotificationKind, recipient, rooms, cursor: cursor), token);
        return Page(rows, document => document.Notification! with { ReadAt = document.ReadAt });
    }

    public Task<int> CountUnreadAsync(Guid recipient, IReadOnlyList<string>? rooms, CancellationToken token) =>
        Container.CountAsync(WorkspaceQuery(NotificationKind, recipient, rooms, unreadCount: true), token);

    public async Task<bool> MarkReadAsync(Guid recipient, IReadOnlyList<string>? rooms, string id, DateTimeOffset now, CancellationToken token)
    {
        var query = WorkspaceQuery(NotificationKind, recipient, rooms, id: id);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var document = (await Container.QueryAsync(query, token)).SingleOrDefault();
            if (document is null)
                return false;
            if (document.ReadAt is not null)
                return true;
            try
            {
                await Container.ReplaceItemAsync(document with { ReadAt = now }, document.Id, document.UserId, document.ETag, token);
                return true;
            }
            catch (CosmosException exception) when (exception.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
            {
                // Re-read after another device marks the item or a resubmission deletes it.
            }
        }
        return false;
    }

    private static CosmosReadQuery<RentalConfirmationDocument> WorkspaceQuery(
        string kind, Guid recipient, IReadOnlyList<string>? rooms, string? id = null, string? cursor = null, bool unreadCount = false)
    {
        var partition = recipient.ToString("N");
        var paged = id is null && !unreadCount;
        var select = unreadCount ? "SELECT VALUE COUNT(1)" : paged ? "SELECT TOP @limit *" : "SELECT *";
        var sql = select + " FROM c WHERE c.kind = @kind AND c.recipientId = @recipient";
        if (rooms is not null)
            sql += " AND ARRAY_CONTAINS(@rooms, c.roomId)";
        if (unreadCount)
            sql += " AND NOT IS_DEFINED(c.readAt)";
        if (id is not null)
            sql += " AND c.id = @id";
        if (paged && kind == RequestKind)
            sql += " AND c.status = @pending";
        if (cursor is not null)
            sql += " AND c.sortKey < @cursor";
        if (paged)
            sql += " ORDER BY c.sortKey DESC";

        var query = new QueryDefinition(sql).WithParameter("@kind", kind).WithParameter("@recipient", partition);
        if (rooms is not null)
            query.WithParameter("@rooms", rooms);
        if (id is not null)
            query.WithParameter("@id", id);
        if (paged && kind == RequestKind)
            query.WithParameter("@pending", RentalConfirmationRequest.PendingConfirmation);
        if (cursor is not null)
            query.WithParameter("@cursor", cursor);
        if (paged)
            query.WithParameter("@limit", WorkspacePageSize + 1);

        IReadOnlyList<JObject> Evaluate(IReadOnlyList<JObject> documents)
        {
            var matches = documents.Where(doc => (string?)doc["kind"] == kind &&
                (string?)doc["recipientId"] == partition &&
                (rooms is null || rooms.Contains((string?)doc["roomId"] ?? "")) &&
                (!unreadCount || doc["readAt"] is null) &&
                (id is null || (string?)doc["id"] == id) &&
                (!paged || kind != RequestKind || (string?)doc["status"] == RentalConfirmationRequest.PendingConfirmation) &&
                (cursor is null || string.CompareOrdinal((string?)doc["sortKey"], cursor) < 0));
            return paged
                ? matches.OrderByDescending(doc => (string?)doc["sortKey"], StringComparer.Ordinal).Take(WorkspacePageSize + 1).ToArray()
                : matches.ToArray();
        }

        // Tenant notifications are already in their owner's partition. Reviewer inboxes span the tenants they serve.
        return new(query, Evaluate, rooms is null ? partition : null);
    }

    private static RentalWorkspacePage<T> Page<T>(IReadOnlyList<RentalConfirmationDocument> rows, Func<RentalConfirmationDocument, T> map) =>
        new(rows.Take(WorkspacePageSize).Select(map).ToArray(),
            rows.Count > WorkspacePageSize ? rows[WorkspacePageSize - 1].SortKey : null);

    private static RentalConfirmationDocument RequestDocument(RentalConfirmationRequest request)
    {
        var id = request.RequestId.ToString("N");
        return new()
        {
            Id = id, UserId = request.UserId.ToString("N"), Kind = RequestKind, Request = request,
            SortKey = SortKey(request.CreatedAt.UtcTicks, id), RecipientId = request.ReviewerId?.ToString("N"),
            RoomId = request.Room.RoomId, Status = request.Status
        };
    }

    private static string NotificationId(RentalConfirmationRequest request, string kind) =>
        FormattableString.Invariant($"{kind}:{request.RequestId:N}:{request.SubmissionVersion}");

    private static RentalConfirmationDocument NotificationDocument(
        RentalConfirmationRequest request, Guid recipient, string kind, DateTimeOffset now)
    {
        var id = NotificationId(request, kind);
        return new()
        {
            Id = id, UserId = request.UserId.ToString("N"), Kind = NotificationKind, RecipientId = recipient.ToString("N"),
            RoomId = request.Room.RoomId, SortKey = SortKey(now.UtcTicks, id),
            Notification = new(id, kind, request.RequestId, request.SubmissionVersion, now, null)
        };
    }
}
