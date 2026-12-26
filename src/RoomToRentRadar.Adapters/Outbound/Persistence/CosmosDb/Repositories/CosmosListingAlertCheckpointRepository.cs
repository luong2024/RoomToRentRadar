using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

/// <summary>
/// Durable Cosmos DB checkpoint repository for <see cref="IListingAlertCheckpointRepository"/>.
/// Stores a dedicated system checkpoint document in the notifications settings container so both
/// Azure Cosmos DB and In-Memory test contexts persist scan progress across restarts.
/// </summary>
public sealed class CosmosListingAlertCheckpointRepository : IListingAlertCheckpointRepository
{
    public const string CheckpointDocumentId = "__listing_alert_scan_checkpoint__";

    private readonly ICosmosDbContext _dbContext;

    public CosmosListingAlertCheckpointRepository(ICosmosDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<DateTimeOffset?> GetLastScanUtcAsync(CancellationToken cancellationToken = default)
    {
        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);

        var doc = await _dbContext.UserNotificationSettings.ReadItemAsync(
            CheckpointDocumentId,
            CheckpointDocumentId,
            cancellationToken);

        return doc?.UpdatedAtUtc;
    }

    public async Task SaveLastScanUtcAsync(DateTimeOffset lastScanUtc, CancellationToken cancellationToken = default)
    {
        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);

        var doc = new UserNotificationSettingsDocument
        {
            Id = CheckpointDocumentId,
            UserId = CheckpointDocumentId,
            PushEnabled = true,
            UpdatedAtUtc = lastScanUtc
        };

        await _dbContext.UserNotificationSettings.UpsertItemAsync(doc, CheckpointDocumentId, cancellationToken);
    }
}
