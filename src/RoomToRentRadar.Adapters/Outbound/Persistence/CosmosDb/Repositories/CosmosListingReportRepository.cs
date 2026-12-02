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
        return doc?.ToDomain();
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
            "SELECT * FROM c WHERE c.roomId = @roomId AND c.reporterUserId = @reporterUserId AND (c.status = @pendingStatus OR c.status = @inReviewStatus)")
            .WithParameter("@roomId", normalizedRoomId)
            .WithParameter("@reporterUserId", reporterUserId.ToString("D"))
            .WithParameter("@pendingStatus", pendingStatus)
            .WithParameter("@inReviewStatus", inReviewStatus);

        var query = new CosmosReadQuery<ListingReportDocument>(
            queryDefinition,
            docs => docs
                .Where(d =>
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
        var created = await _dbContext.ListingReports.CreateItemAsync(doc, report.RoomId, cancellationToken);
        report.UpdateETag(created.ETag);
    }

    public async Task UpdateAsync(ListingReport report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        var doc = ListingReportDocument.FromDomain(report);

        try
        {
            var updated = await _dbContext.ListingReports.ReplaceItemAsync(
                doc,
                doc.Id,
                doc.RoomId,
                report.ETag,
                cancellationToken);
            report.UpdateETag(updated.ETag);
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

        CosmosReadQuery<ListingReportDocument> query;
        if (status.HasValue)
        {
            var statusInt = (int)status.Value;
            var queryDefinition = new QueryDefinition("SELECT * FROM c WHERE c.status = @status")
                .WithParameter("@status", statusInt);
            query = new CosmosReadQuery<ListingReportDocument>(
                queryDefinition,
                docs => docs.Where(d => d.Value<int?>("status") == statusInt).ToList());
        }
        else
        {
            query = new CosmosReadQuery<ListingReportDocument>(
                new QueryDefinition("SELECT * FROM c"),
                docs => docs);
        }

        var docs = await _dbContext.ListingReports.QueryAsync(query, cancellationToken);

        // FIFO ordering: oldest pending reports appear first in moderation queue
        var ordered = docs
            .OrderBy(d => d.CreatedAtUtc)
            .ThenBy(d => d.Id, StringComparer.Ordinal)
            .ToList();

        var totalCount = ordered.Count;
        var pagedItems = ordered
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .Select(d => d.ToDomain())
            .ToList();

        return (pagedItems, totalCount);
    }
}
