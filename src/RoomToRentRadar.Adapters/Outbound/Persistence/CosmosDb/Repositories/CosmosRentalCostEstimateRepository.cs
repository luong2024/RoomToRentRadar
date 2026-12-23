using System.Globalization;
using System.Net;
using Microsoft.Azure.Cosmos;
using Newtonsoft.Json.Linq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosRentalCostEstimateRepository : IRentalCostEstimateRepository
{
    private readonly IRentalCostEstimatesContainerProvider _containerProvider;

    public CosmosRentalCostEstimateRepository(IRentalCostEstimatesContainerProvider containerProvider)
    {
        _containerProvider = containerProvider ?? throw new ArgumentNullException(nameof(containerProvider));
    }

    public async Task<RentalCostEstimate> CreateAsync(
        RentalCostEstimate estimate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(estimate);

        await _containerProvider.EnsureRentalCostEstimatesContainerAsync(cancellationToken);

        var doc = RentalCostEstimateDocument.FromDomain(estimate);
        var created = await _containerProvider.RentalCostEstimates.CreateItemAsync(
            doc,
            doc.TenantId,
            cancellationToken);

        return created.ToDomain();
    }

    public async Task<int> CountByTenantIdAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
        {
            return 0;
        }

        await _containerProvider.EnsureRentalCostEstimatesContainerAsync(cancellationToken);

        var tenantIdText = tenantId.ToString("D");
        var queryDefinition = new QueryDefinition(
            "SELECT VALUE COUNT(1) FROM c WHERE c.tenantId = @tenantId")
            .WithParameter("@tenantId", tenantIdText);

        var query = new CosmosReadQuery<RentalCostEstimateDocument>(
            queryDefinition,
            docs => docs
                .Where(d => string.Equals(d.Value<string>("tenantId"), tenantIdText, StringComparison.OrdinalIgnoreCase))
                .ToList(),
            partitionKey: tenantIdText);

        return await _containerProvider.RentalCostEstimates.CountAsync(query, cancellationToken);
    }

    public async Task<IReadOnlyList<RentalCostEstimate>> GetByTenantIdAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
        {
            return [];
        }

        await _containerProvider.EnsureRentalCostEstimatesContainerAsync(cancellationToken);

        var query = BuildTenantOrderedQuery(tenantId);
        var docs = await _containerProvider.RentalCostEstimates.QueryAsync(query, cancellationToken);
        return docs.Select(d => d.ToDomain()).ToList();
    }

    public async Task<RentalCostEstimatePage> GetPageByTenantIdAsync(
        Guid tenantId,
        int pageSize,
        string? continuationToken = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
        {
            return new RentalCostEstimatePage([], null, false);
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        await _containerProvider.EnsureRentalCostEstimatesContainerAsync(cancellationToken);

        var query = BuildTenantOrderedQuery(tenantId);
        try
        {
            var page = await _containerProvider.RentalCostEstimates.QueryPageAsync(
                query,
                pageSize,
                continuationToken,
                cancellationToken);

            var items = page.Items.Select(d => d.ToDomain()).ToList();
            return new RentalCostEstimatePage(
                Items: items,
                ContinuationToken: page.ContinuationToken,
                HasMore: !string.IsNullOrEmpty(page.ContinuationToken));
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
        {
            throw new RequestValidationException(
                "continuationToken",
                "continuationToken is invalid or malformed.");
        }
    }

    private static CosmosReadQuery<RentalCostEstimateDocument> BuildTenantOrderedQuery(Guid tenantId)
    {
        var tenantIdText = tenantId.ToString("D");
        var queryDefinition = new QueryDefinition(
            "SELECT * FROM c WHERE c.tenantId = @tenantId ORDER BY c.createdAt DESC, c.id ASC")
            .WithParameter("@tenantId", tenantIdText);

        return new CosmosReadQuery<RentalCostEstimateDocument>(
            queryDefinition,
            docs => docs
                .Where(d => string.Equals(d.Value<string>("tenantId"), tenantIdText, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(d => ReadDateTimeOffset(d, "createdAt") ?? DateTimeOffset.MinValue)
                .ThenBy(d => d.Value<string>("id"), StringComparer.Ordinal)
                .ToList(),
            partitionKey: tenantIdText);
    }

    public async Task<RentalCostEstimate?> GetByIdAsync(
        Guid tenantId,
        Guid estimateId,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty || estimateId == Guid.Empty)
        {
            return null;
        }

        await _containerProvider.EnsureRentalCostEstimatesContainerAsync(cancellationToken);

        var partitionKey = tenantId.ToString("D");
        var doc = await _containerProvider.RentalCostEstimates.ReadItemAsync(
            estimateId.ToString("D"),
            partitionKey,
            cancellationToken);

        if (doc is null || !string.Equals(doc.TenantId, partitionKey, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return doc.ToDomain();
    }

    public async Task<bool> DeleteAsync(
        Guid tenantId,
        Guid estimateId,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty || estimateId == Guid.Empty)
        {
            return false;
        }

        await _containerProvider.EnsureRentalCostEstimatesContainerAsync(cancellationToken);

        var id = estimateId.ToString("D");
        var partitionKey = tenantId.ToString("D");

        // Verify ownership within the tenant partition before deleting (critical for InMemoryCosmosContainer parity).
        var existing = await _containerProvider.RentalCostEstimates.ReadItemAsync(id, partitionKey, cancellationToken);
        if (existing is null || !string.Equals(existing.TenantId, partitionKey, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        await _containerProvider.RentalCostEstimates.DeleteItemAsync(id, partitionKey, cancellationToken);
        return true;
    }

    private static DateTimeOffset? ReadDateTimeOffset(JObject doc, string propertyName)
    {
        var token = doc[propertyName];
        if (token is null || token.Type == JTokenType.Null)
        {
            return null;
        }

        if (token.Type == JTokenType.Date)
        {
            return token.ToObject<DateTimeOffset>();
        }

        return DateTimeOffset.TryParse(
            token.ToString(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed.ToUniversalTime()
            : null;
    }
}
