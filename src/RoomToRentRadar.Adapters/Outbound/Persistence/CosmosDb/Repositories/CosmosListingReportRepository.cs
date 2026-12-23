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

public sealed class CosmosListingReportRepository : IListingReportRepository
{
    private readonly ICosmosDbContext _dbContext;

    public CosmosListingReportRepository(ICosmosDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<ListingReport?> GetByIdAsync(
        string reportId,
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reportId) || string.IsNullOrWhiteSpace(roomId))
        {
            return null;
        }

        var doc = await _dbContext.ListingReports.ReadItemAsync(reportId.Trim(), roomId.Trim(), cancellationToken);
        if (doc is null || string.Equals(doc.DocumentType, ListingReportDocument.ActiveLockDocumentType, StringComparison.Ordinal))
        {
            return null;
        }

        return doc.ToDomain();
    }

    public async Task<bool> HasActiveReportByUserAsync(
        string roomId,
        Guid reporterUserId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId) || reporterUserId == Guid.Empty)
        {
            return false;
        }

        var normalizedRoomId = roomId.Trim();
        var pendingStatus = (int)ReportStatus.Pending;
        var inReviewStatus = (int)ReportStatus.InReview;

        var queryDefinition = new QueryDefinition(
            "SELECT * FROM c WHERE c.roomId = @roomId AND (c.documentType = @documentType OR NOT IS_DEFINED(c.documentType)) AND c.reporterUserId = @reporterUserId AND (c.status = @pendingStatus OR c.status = @inReviewStatus)")
            .WithParameter("@roomId", normalizedRoomId)
            .WithParameter("@documentType", ListingReportDocument.ReportDocumentType)
            .WithParameter("@reporterUserId", reporterUserId.ToString("D"))
            .WithParameter("@pendingStatus", pendingStatus)
            .WithParameter("@inReviewStatus", inReviewStatus);

        var query = new CosmosReadQuery<ListingReportDocument>(
            queryDefinition,
            docs => docs
                .Where(d =>
                    IsReportDocument(d) &&
                    string.Equals(d.Value<string>("roomId"), normalizedRoomId, StringComparison.Ordinal) &&
                    Guid.TryParse(d.Value<string>("reporterUserId"), out var parsedReporter) &&
                    parsedReporter == reporterUserId &&
                    (d.Value<int?>("status") == pendingStatus || d.Value<int?>("status") == inReviewStatus))
                .ToList(),
            partitionKey: normalizedRoomId);

        var matches = await _dbContext.ListingReports.QueryAsync(query, cancellationToken);
        return matches.Count > 0;
    }

    public async Task AddAsync(ListingReport report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        var doc = ListingReportDocument.FromDomain(report);
        var lockDoc = ListingReportDocument.CreateActiveLock(
            report.RoomId,
            report.ReporterUserId,
            report.Id,
            report.CreatedAtUtc);

        try
        {
            await _dbContext.ListingReports.ExecuteTransactionalBatchAsync(
                report.RoomId,
                [
                    CosmosBatchOperation<ListingReportDocument>.Create(doc.Id, doc),
                    CosmosBatchOperation<ListingReportDocument>.Create(lockDoc.Id, lockDoc)
                ],
                cancellationToken);

            var persisted = await _dbContext.ListingReports.ReadItemAsync(doc.Id, doc.RoomId, cancellationToken);
            report.UpdateETag(persisted?.ETag ?? doc.ETag);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            throw new DuplicateReportException(
                "You have already submitted an active report for this listing that is awaiting moderation.");
        }
    }

    public async Task UpdateAsync(ListingReport report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        var doc = ListingReportDocument.FromDomain(report);

        try
        {
            var operations = new List<CosmosBatchOperation<ListingReportDocument>>
            {
                CosmosBatchOperation<ListingReportDocument>.Replace(doc.Id, doc, report.ETag)
            };

            if (report.Status is ReportStatus.Resolved or ReportStatus.Dismissed)
            {
                var lockId = ListingReportDocument.BuildActiveLockId(report.RoomId, report.ReporterUserId);
                var existingLock = await _dbContext.ListingReports.ReadItemAsync(lockId, report.RoomId, cancellationToken);
                if (existingLock is not null)
                {
                    operations.Add(CosmosBatchOperation<ListingReportDocument>.Delete(lockId, existingLock.ETag));
                }
            }
            else if (report.Status is ReportStatus.Pending or ReportStatus.InReview)
            {
                var lockId = ListingReportDocument.BuildActiveLockId(report.RoomId, report.ReporterUserId);
                var existingLock = await _dbContext.ListingReports.ReadItemAsync(lockId, report.RoomId, cancellationToken);
                if (existingLock is null)
                {
                    var lockDoc = ListingReportDocument.CreateActiveLock(
                        report.RoomId,
                        report.ReporterUserId,
                        report.Id,
                        report.CreatedAtUtc);
                    operations.Add(CosmosBatchOperation<ListingReportDocument>.Create(lockDoc.Id, lockDoc));
                }
            }

            await _dbContext.ListingReports.ExecuteTransactionalBatchAsync(
                doc.RoomId,
                operations,
                cancellationToken);

            var persisted = await _dbContext.ListingReports.ReadItemAsync(doc.Id, doc.RoomId, cancellationToken);
            report.UpdateETag(persisted?.ETag ?? doc.ETag);
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            throw new NotFoundException($"Listing report '{report.Id}' was not found.");
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict)
        {
            throw new ConcurrencyConflictException(
                $"Listing report '{report.Id}' was modified concurrently. Please refresh and retry.");
        }
    }

    public async Task<(IReadOnlyList<ListingReport> Items, int TotalCount)> GetModerationQueueAsync(
        ReportStatus? status,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var safePage = page < 1 ? 1 : page;
        var safePageSize = pageSize < 1 ? 20 : pageSize;
        long offset = (long)(safePage - 1) * safePageSize;

        var totalCount = await _dbContext.ListingReports.CountAsync(
            CreateModerationCountQuery(status),
            cancellationToken);

        if (totalCount == 0 || offset >= totalCount)
        {
            return (Array.Empty<ListingReport>(), totalCount);
        }

        var docs = await _dbContext.ListingReports.QueryAsync(
            CreateModerationPageQuery(status, (int)offset, safePageSize),
            cancellationToken);

        var items = docs.Select(d => d.ToDomain()).ToList();
        return (items, totalCount);
    }

    public async Task<IReadOnlyList<ListingReport>> GetOpenReportsByRoomIdAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return Array.Empty<ListingReport>();
        }

        var normalizedRoomId = roomId.Trim();
        var pendingStatus = (int)ReportStatus.Pending;
        var inReviewStatus = (int)ReportStatus.InReview;

        var queryDefinition = new QueryDefinition(
            "SELECT * FROM c WHERE c.roomId = @roomId AND (c.documentType = @documentType OR NOT IS_DEFINED(c.documentType)) AND (c.status = @pendingStatus OR c.status = @inReviewStatus)")
            .WithParameter("@roomId", normalizedRoomId)
            .WithParameter("@documentType", ListingReportDocument.ReportDocumentType)
            .WithParameter("@pendingStatus", pendingStatus)
            .WithParameter("@inReviewStatus", inReviewStatus);

        var query = new CosmosReadQuery<ListingReportDocument>(
            queryDefinition,
            docs => docs
                .Where(d =>
                    IsReportDocument(d) &&
                    CosmosRawJson.EqualsString(d, "roomId", normalizedRoomId) &&
                    (d.Value<int?>("status") == pendingStatus || d.Value<int?>("status") == inReviewStatus))
                .ToList(),
            partitionKey: normalizedRoomId);

        var matches = await _dbContext.ListingReports.QueryAsync(query, cancellationToken);
        return matches.Select(d => d.ToDomain()).ToList();
    }

    public async Task<IReadOnlyList<string>> GetRoomIdsWithOpenReportsAsync(
        CancellationToken cancellationToken = default)
    {
        var pendingStatus = (int)ReportStatus.Pending;
        var inReviewStatus = (int)ReportStatus.InReview;

        var queryDefinition = new QueryDefinition(
            "SELECT c.roomId FROM c WHERE (c.documentType = @documentType OR NOT IS_DEFINED(c.documentType)) AND (c.status = @pendingStatus OR c.status = @inReviewStatus)")
            .WithParameter("@documentType", ListingReportDocument.ReportDocumentType)
            .WithParameter("@pendingStatus", pendingStatus)
            .WithParameter("@inReviewStatus", inReviewStatus);

        var query = new CosmosReadQuery<ListingReportDocument>(
            queryDefinition,
            docs => docs
                .Where(d =>
                    IsReportDocument(d) &&
                    (d.Value<int?>("status") == pendingStatus || d.Value<int?>("status") == inReviewStatus))
                .ToList());

        var matches = await _dbContext.ListingReports.QueryAsync(query, cancellationToken);
        return matches
            .Where(d => !string.IsNullOrWhiteSpace(d.RoomId))
            .Select(d => d.RoomId.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static CosmosReadQuery<ListingReportDocument> CreateModerationCountQuery(ReportStatus? status)
    {
        if (status.HasValue)
        {
            var statusInt = (int)status.Value;
            var definition = new QueryDefinition(
                "SELECT VALUE COUNT(1) FROM c WHERE (c.documentType = @documentType OR NOT IS_DEFINED(c.documentType)) AND c.status = @status")
                .WithParameter("@documentType", ListingReportDocument.ReportDocumentType)
                .WithParameter("@status", statusInt);

            return new CosmosReadQuery<ListingReportDocument>(
                definition,
                docs => docs
                    .Where(d => IsReportDocument(d) && d.Value<int?>("status") == statusInt)
                    .ToList());
        }

        var allDefinition = new QueryDefinition(
            "SELECT VALUE COUNT(1) FROM c WHERE (c.documentType = @documentType OR NOT IS_DEFINED(c.documentType))")
            .WithParameter("@documentType", ListingReportDocument.ReportDocumentType);

        return new CosmosReadQuery<ListingReportDocument>(
            allDefinition,
            docs => docs.Where(IsReportDocument).ToList());
    }

    private static CosmosReadQuery<ListingReportDocument> CreateModerationPageQuery(
        ReportStatus? status,
        int offset,
        int limit)
    {
        if (status.HasValue)
        {
            var statusInt = (int)status.Value;
            var definition = new QueryDefinition(
                "SELECT * FROM c WHERE (c.documentType = @documentType OR NOT IS_DEFINED(c.documentType)) AND c.status = @status ORDER BY c.createdAtUtc ASC, c.id ASC OFFSET @offset LIMIT @limit")
                .WithParameter("@documentType", ListingReportDocument.ReportDocumentType)
                .WithParameter("@status", statusInt)
                .WithParameter("@offset", offset)
                .WithParameter("@limit", limit);

            return new CosmosReadQuery<ListingReportDocument>(
                definition,
                docs => CosmosRawJson.ApplyOffsetLimit(
                    docs.Where(d => IsReportDocument(d) && d.Value<int?>("status") == statusInt)
                        .OrderBy(d => CosmosRawJson.GetDateTimeOffsetSortKey(d, "createdAtUtc").PresenceRank)
                        .ThenBy(d => CosmosRawJson.GetDateTimeOffsetSortKey(d, "createdAtUtc").Value)
                        .ThenBy(d => CosmosRawJson.GetStringSortKey(d, "id").PresenceRank)
                        .ThenBy(d => CosmosRawJson.GetStringSortKey(d, "id").Value, StringComparer.Ordinal),
                    offset,
                    limit));
        }

        var allDefinition = new QueryDefinition(
            "SELECT * FROM c WHERE (c.documentType = @documentType OR NOT IS_DEFINED(c.documentType)) ORDER BY c.createdAtUtc ASC, c.id ASC OFFSET @offset LIMIT @limit")
            .WithParameter("@documentType", ListingReportDocument.ReportDocumentType)
            .WithParameter("@offset", offset)
            .WithParameter("@limit", limit);

        return new CosmosReadQuery<ListingReportDocument>(
            allDefinition,
            docs => CosmosRawJson.ApplyOffsetLimit(
                docs.Where(IsReportDocument)
                    .OrderBy(d => CosmosRawJson.GetDateTimeOffsetSortKey(d, "createdAtUtc").PresenceRank)
                    .ThenBy(d => CosmosRawJson.GetDateTimeOffsetSortKey(d, "createdAtUtc").Value)
                    .ThenBy(d => CosmosRawJson.GetStringSortKey(d, "id").PresenceRank)
                    .ThenBy(d => CosmosRawJson.GetStringSortKey(d, "id").Value, StringComparer.Ordinal),
                offset,
                limit));
    }

    private static bool IsReportDocument(JObject doc)
    {
        var docType = doc.Value<string>("documentType");
        return string.IsNullOrWhiteSpace(docType)
            || string.Equals(docType, ListingReportDocument.ReportDocumentType, StringComparison.Ordinal);
    }
}
