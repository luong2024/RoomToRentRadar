using System.Net;
using Microsoft.Azure.Cosmos;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosInspectionChecklistRepository : IInspectionChecklistRepository
{
    private readonly ICosmosDbContext _dbContext;

    public CosmosInspectionChecklistRepository(ICosmosDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<InspectionChecklist?> GetAsync(
        Guid tenantId,
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(roomId))
        {
            return null;
        }

        var normalizedRoomId = roomId.Trim();
        var partitionKey = tenantId.ToString("D");
        var document = await _dbContext.InspectionChecklists.ReadItemAsync(
            InspectionChecklist.BuildId(tenantId, normalizedRoomId),
            partitionKey,
            cancellationToken);

        return document?.ToDomain();
    }

    public async Task<InspectionChecklist> SaveAsync(
        InspectionChecklist checklist,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checklist);

        var document = InspectionChecklistDocument.FromDomain(checklist);
        var partitionKey = checklist.TenantId.ToString("D");
        var expectedETag = checklist.ETag;
        document.ETag = null;

        try
        {
            var saved = string.IsNullOrWhiteSpace(expectedETag)
                ? await _dbContext.InspectionChecklists.CreateItemAsync(
                    document,
                    partitionKey,
                    cancellationToken)
                : await _dbContext.InspectionChecklists.ReplaceItemAsync(
                    document,
                    checklist.Id,
                    partitionKey,
                    expectedETag,
                    cancellationToken);

            return saved.ToDomain();
        }
        catch (CosmosException ex)
            when (ex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
        {
            throw new ConcurrencyConflictException(
                $"Inspection checklist for room '{checklist.RoomId}' was modified concurrently. Reload and retry.",
                ex);
        }
    }
}
