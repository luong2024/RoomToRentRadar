using System.Globalization;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// SQLite read adapter for active, non-locked Admin notification recipients (BR-PAY-11, BR-PAY-14).
/// </summary>
public sealed class SqlitePaymentAdminRecipientRepository : IPaymentAdminRecipientRepository
{
    private readonly SqliteDbContext _dbContext;
    private readonly IClock _clock;

    public SqlitePaymentAdminRecipientRepository(SqliteDbContext dbContext, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(clock);
        _dbContext = dbContext;
        _clock = clock;
    }

    public async Task<IReadOnlyList<string>> ListActiveAdminUserIdsAsync(CancellationToken ct = default)
    {
        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT Id
            FROM Users
            WHERE Role = 'Admin'
              AND IsLockedByAdmin = 0
              AND (LockoutEndUtc IS NULL OR LockoutEndUtc <= @utcNow)
            ORDER BY Id ASC;
            """;
        cmd.Parameters.AddWithValue("@utcNow", _clock.UtcNow.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

        var userIds = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            userIds.Add(reader.GetString(0));
        }

        return userIds;
    }
}
