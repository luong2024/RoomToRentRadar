using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

public sealed class CosmosUserNotificationSettingsRepository : IUserNotificationSettingsRepository
{
    private readonly ICosmosDbContext _dbContext;

    public CosmosUserNotificationSettingsRepository(ICosmosDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<UserNotificationSettings?> GetByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return null;
        }

        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);

        var id = userId.ToString("D");
        var doc = await _dbContext.UserNotificationSettings.ReadItemAsync(id, id, cancellationToken);
        return doc?.ToDomain();
    }

    public async Task<UserNotificationSettings> UpsertAsync(
        UserNotificationSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await _dbContext.EnsureNotificationsContainersAsync(cancellationToken);

        var doc = UserNotificationSettingsDocument.FromDomain(settings);
        var saved = await _dbContext.UserNotificationSettings.UpsertItemAsync(doc, doc.UserId, cancellationToken);
        return saved.ToDomain();
    }
}
