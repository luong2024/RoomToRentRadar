using System.Globalization;
using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosRentalCostEstimateRepository : IRentalCostEstimateRepository
{
    private const int MaxOptimisticConcurrencyRetries = 30;

    private readonly IRentalCostEstimatesContainerProvider _containerProvider;
    private readonly ILogger<CosmosRentalCostEstimateRepository> _logger;

    public CosmosRentalCostEstimateRepository(
        IRentalCostEstimatesContainerProvider containerProvider,
        ILogger<CosmosRentalCostEstimateRepository>? logger = null)
    {
        _containerProvider = containerProvider ?? throw new ArgumentNullException(nameof(containerProvider));
        _logger = logger ?? NullLogger<CosmosRentalCostEstimateRepository>.Instance;
    }

    public Task<RentalCostEstimate> CreateAsync(
        RentalCostEstimate estimate,
        CancellationToken cancellationToken = default) =>
        CreateInternalAsync(estimate, maxQuota: null, cancellationToken);

    public Task<RentalCostEstimate> CreateWithQuotaAsync(
        RentalCostEstimate estimate,
        int maxEstimatesPerTenant,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEstimatesPerTenant, 1);
        return CreateInternalAsync(estimate, maxQuota: maxEstimatesPerTenant, cancellationToken);
    }

    private async Task<RentalCostEstimate> CreateInternalAsync(
        RentalCostEstimate estimate,
        int? maxQuota,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(estimate);

        await _containerProvider.EnsureRentalCostEstimatesContainerAsync(cancellationToken);

        var partitionKey = estimate.TenantId.ToString("D");
        var quotaId = RentalCostEstimateDocument.BuildQuotaStateId(partitionKey);
        var document = RentalCostEstimateDocument.FromDomain(estimate);

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var quotaDoc = await _containerProvider.RentalCostEstimates.ReadItemAsync(
                quotaId,
                partitionKey,
                cancellationToken);

            var currentCount = await ResolveCurrentCountAsync(quotaDoc, partitionKey, cancellationToken);
            if (maxQuota is int limit && currentCount >= limit)
            {
                throw new RentalCostEstimateQuotaExceededException(limit);
            }

            var quotaWrite = BuildQuotaStateOperation(
                quotaDoc,
                quotaId,
                partitionKey,
                checked(currentCount + 1),
                estimate.UpdatedAt);

            try
            {
                await _containerProvider.RentalCostEstimates.ExecuteTransactionalBatchAsync(
                    partitionKey,
                    [quotaWrite, CosmosBatchOperation<RentalCostEstimateDocument>.Create(document.Id, document)],
                    cancellationToken);

                return document.ToDomain();
            }
            catch (CosmosException ex) when (IsRetryableQuotaConflict(ex, creatingQuotaDoc: quotaDoc is null))
            {
                if (attempt >= MaxOptimisticConcurrencyRetries)
                {
                    throw new ConcurrencyConflictException(
                        "Could not save rental cost estimate due to concurrent updates. Please retry.");
                }
            }
        }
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
        return await CountEstimateDocumentsAsync(tenantId.ToString("D"), cancellationToken);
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

        var query = BuildTenantOrderedQuery(tenantId.ToString("D"));
        var docs = await _containerProvider.RentalCostEstimates.QueryAsync(query, cancellationToken);
        return docs
            .Where(d => !d.IsQuotaState)
            .Select(d => d.ToDomain())
            .ToList();
    }

    public async Task<RentalCostEstimatePage> GetPageByTenantIdAsync(
        Guid tenantId,
        int pageSize,
        string? continuationToken = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
        {
            return new RentalCostEstimatePage([], 0, null, false);
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        await _containerProvider.EnsureRentalCostEstimatesContainerAsync(cancellationToken);

        var tenantIdText = tenantId.ToString("D");
        var query = BuildTenantOrderedQuery(tenantIdText);

        try
        {
            var page = await _containerProvider.RentalCostEstimates.QueryPageAsync(
                query,
                pageSize,
                continuationToken,
                cancellationToken);

            var items = page.Items
                .Where(d => !d.IsQuotaState)
                .Select(d => d.ToDomain())
                .ToList();

            var totalCount = await GetTotalCountForTenantAsync(tenantIdText, cancellationToken);

            return new RentalCostEstimatePage(
                Items: items,
                TotalCount: totalCount,
                ContinuationToken: page.ContinuationToken,
                HasMore: !string.IsNullOrEmpty(page.ContinuationToken));
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
        {
            if (!string.IsNullOrWhiteSpace(continuationToken) && IsContinuationTokenBadRequest(ex))
            {
                throw new RequestValidationException(
                    "continuationToken",
                    "continuationToken is invalid or malformed.");
            }

            _logger.LogError(
                ex,
                "Unexpected Cosmos DB BadRequest while querying rental cost estimates for tenant {TenantId} (hasContinuationToken={HasContinuationToken}, subStatusCode={SubStatusCode}).",
                tenantId,
                !string.IsNullOrWhiteSpace(continuationToken),
                ex.SubStatusCode);
            throw;
        }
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

        if (doc is null ||
            doc.IsQuotaState ||
            !string.Equals(doc.TenantId, partitionKey, StringComparison.OrdinalIgnoreCase))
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
        var quotaId = RentalCostEstimateDocument.BuildQuotaStateId(partitionKey);

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var quotaDoc = await _containerProvider.RentalCostEstimates.ReadItemAsync(
                quotaId,
                partitionKey,
                cancellationToken);

            var existing = await _containerProvider.RentalCostEstimates.ReadItemAsync(
                id,
                partitionKey,
                cancellationToken);

            if (existing is null ||
                existing.IsQuotaState ||
                !string.Equals(existing.TenantId, partitionKey, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var currentCount = await ResolveCurrentCountAsync(quotaDoc, partitionKey, cancellationToken);
            var nextCount = Math.Max(0, currentCount - 1);
            var quotaWrite = BuildQuotaStateOperation(
                quotaDoc,
                quotaId,
                partitionKey,
                nextCount,
                DateTimeOffset.UtcNow);

            try
            {
                await _containerProvider.RentalCostEstimates.ExecuteTransactionalBatchAsync(
                    partitionKey,
                    [quotaWrite, CosmosBatchOperation<RentalCostEstimateDocument>.Delete(id, existing.ETag)],
                    cancellationToken);

                return true;
            }
            catch (CosmosException ex) when (IsRetryableQuotaConflict(ex, creatingQuotaDoc: quotaDoc is null))
            {
                if (attempt >= MaxOptimisticConcurrencyRetries)
                {
                    throw new ConcurrencyConflictException(
                        "Could not delete rental cost estimate due to concurrent updates. Please retry.");
                }
            }
        }
    }

    private async Task<int> ResolveCurrentCountAsync(
        RentalCostEstimateDocument? quotaDoc,
        string partitionKey,
        CancellationToken cancellationToken)
    {
        if (quotaDoc is null)
        {
            return await CountEstimateDocumentsAsync(partitionKey, cancellationToken);
        }

        return quotaDoc.QuotaCount is int count && count >= 0 && !string.IsNullOrEmpty(quotaDoc.ETag)
            ? count
            : throw new InvalidOperationException(
                $"The rental cost estimate quota state for tenant '{partitionKey}' is invalid.");
    }

    private async Task<int> GetTotalCountForTenantAsync(
        string tenantIdText,
        CancellationToken cancellationToken)
    {
        var quotaDoc = await _containerProvider.RentalCostEstimates.ReadItemAsync(
            RentalCostEstimateDocument.BuildQuotaStateId(tenantIdText),
            tenantIdText,
            cancellationToken);

        if (quotaDoc is not null && quotaDoc.QuotaCount is int count && count >= 0)
        {
            return count;
        }

        return await CountEstimateDocumentsAsync(tenantIdText, cancellationToken);
    }

    private Task<int> CountEstimateDocumentsAsync(
        string tenantIdText,
        CancellationToken cancellationToken)
    {
        var queryDefinition = new QueryDefinition(
            "SELECT VALUE COUNT(1) FROM c WHERE c.tenantId = @tenantId AND (c.documentType = @estimateDocType OR NOT IS_DEFINED(c.documentType)) AND NOT IS_DEFINED(c.quotaCount)")
            .WithParameter("@tenantId", tenantIdText)
            .WithParameter("@estimateDocType", RentalCostEstimateDocument.EstimateDocumentType);

        var query = new CosmosReadQuery<RentalCostEstimateDocument>(
            queryDefinition,
            docs => docs
                .Where(d =>
                    IsEstimateJObject(d) &&
                    string.Equals(d.Value<string>("tenantId"), tenantIdText, StringComparison.OrdinalIgnoreCase))
                .ToList(),
            partitionKey: tenantIdText);

        return _containerProvider.RentalCostEstimates.CountAsync(query, cancellationToken);
    }

    private static CosmosReadQuery<RentalCostEstimateDocument> BuildTenantOrderedQuery(string tenantIdText)
    {
        var queryDefinition = new QueryDefinition(
            "SELECT * FROM c WHERE c.tenantId = @tenantId AND (c.documentType = @estimateDocType OR NOT IS_DEFINED(c.documentType)) AND NOT IS_DEFINED(c.quotaCount) ORDER BY c.createdAt DESC, c.id ASC")
            .WithParameter("@tenantId", tenantIdText)
            .WithParameter("@estimateDocType", RentalCostEstimateDocument.EstimateDocumentType);

        return new CosmosReadQuery<RentalCostEstimateDocument>(
            queryDefinition,
            docs => docs
                .Where(d =>
                    IsEstimateJObject(d) &&
                    string.Equals(d.Value<string>("tenantId"), tenantIdText, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(d => ReadDateTimeOffset(d, "createdAt") ?? DateTimeOffset.MinValue)
                .ThenBy(d => d.Value<string>("id"), StringComparer.Ordinal)
                .ToList(),
            partitionKey: tenantIdText);
    }

    private static CosmosBatchOperation<RentalCostEstimateDocument> BuildQuotaStateOperation(
        RentalCostEstimateDocument? existingQuotaDoc,
        string quotaId,
        string partitionKey,
        int count,
        DateTimeOffset updatedAt)
    {
        var quotaDocument = RentalCostEstimateDocument.CreateQuotaState(partitionKey, count, updatedAt);

        return existingQuotaDoc is null
            ? CosmosBatchOperation<RentalCostEstimateDocument>.Create(quotaId, quotaDocument)
            : CosmosBatchOperation<RentalCostEstimateDocument>.Replace(quotaId, quotaDocument, existingQuotaDoc.ETag);
    }

    private static bool IsRetryableQuotaConflict(CosmosException exception, bool creatingQuotaDoc) =>
        exception.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound ||
        (creatingQuotaDoc && exception.StatusCode == HttpStatusCode.Conflict);

    private static bool IsContinuationTokenBadRequest(CosmosException exception)
    {
        return ContainsContinuationIndicator(exception.ResponseBody) ||
               ContainsContinuationIndicator(exception.Message);
    }

    private static bool ContainsContinuationIndicator(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return text.Contains("continuation", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("SC2005", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("SC2007", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsEstimateJObject(JObject doc)
    {
        var quotaToken = doc["quotaCount"];
        if (quotaToken is not null && quotaToken.Type != JTokenType.Null)
        {
            return false;
        }

        var typeToken = doc["documentType"];
        if (typeToken is not null && typeToken.Type != JTokenType.Null)
        {
            return string.Equals(
                typeToken.Value<string>(),
                RentalCostEstimateDocument.EstimateDocumentType,
                StringComparison.Ordinal);
        }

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
