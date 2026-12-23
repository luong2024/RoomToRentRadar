using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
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
        var saved = await _dbContext.InspectionChecklists.UpsertItemAsync(
            document,
            checklist.TenantId.ToString("D"),
            cancellationToken);

        return saved.ToDomain();
    }
}
